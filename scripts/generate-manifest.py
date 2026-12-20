#!/usr/bin/env python3
"""Generate a Jellyfin plugin repository manifest.json from build.yaml."""

from __future__ import annotations

import argparse
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import re
from typing import Any


_KEY_LINE_RE = re.compile(r"^([A-Za-z0-9_]+)\s*:\s*(.*)$")


def parse_build_yaml(path: Path) -> dict[str, str]:
    """Parse scalar and folded block fields from build.yaml using stdlib only."""
    lines = path.read_text(encoding="utf-8").splitlines()
    fields: dict[str, str] = {}
    i = 0

    while i < len(lines):
        raw = lines[i]
        stripped = raw.strip()
        if not stripped or stripped.startswith("#") or raw.startswith((" ", "\t", "-")):
            i += 1
            continue

        match = _KEY_LINE_RE.match(raw)
        if not match:
            i += 1
            continue

        key = match.group(1)
        rest = match.group(2).strip()

        if rest in (">", ">-", "|", "|-"):
            is_folded = rest.startswith(">")
            block_lines: list[str] = []
            i += 1
            while i < len(lines):
                nxt = lines[i]
                if nxt.strip() == "":
                    block_lines.append("")
                    i += 1
                    continue
                if nxt.startswith((" ", "\t")):
                    block_lines.append(nxt.strip() if is_folded else nxt.lstrip())
                    i += 1
                    continue
                break
            if is_folded:
                fields[key] = _fold_block_lines(block_lines)
            else:
                fields[key] = "\n".join(block_lines).strip()
            continue

        if rest == "":
            i += 1
            continue

        fields[key] = _unquote(rest)
        i += 1

    return fields


def _fold_block_lines(block_lines: list[str]) -> str:
    paragraphs: list[str] = []
    current: list[str] = []
    for line in block_lines:
        if line == "":
            if current:
                paragraphs.append(" ".join(current))
                current = []
        else:
            current.append(line)
    if current:
        paragraphs.append(" ".join(current))
    return "\n\n".join(paragraphs).strip()


def _unquote(value: str) -> str:
    if len(value) >= 2 and (
        (value[0] == '"' and value[-1] == '"')
        or (value[0] == "'" and value[-1] == "'")
    ):
        return value[1:-1]
    return value


def compute_md5(path: Path) -> str:
    """Compute lowercase hexadecimal MD5 digest of a file."""
    digest = hashlib.md5()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(65536), b""):
            digest.update(chunk)
    return digest.hexdigest().lower()


def load_existing_versions(
    manifest_path: Path | None,
    guid: str,
) -> list[dict[str, Any]]:
    """Load existing versions for the matching plugin GUID from an existing manifest."""
    if manifest_path is None or not manifest_path.is_file():
        return []

    data = json.loads(manifest_path.read_text(encoding="utf-8"))
    if not isinstance(data, list):
        raise ValueError(f"Expected JSON array in {manifest_path}")

    normalized_guid = guid.lower().replace("-", "")
    for entry in data:
        if not isinstance(entry, dict):
            continue
        entry_guid = str(entry.get("guid", "")).lower().replace("-", "")
        if entry_guid == normalized_guid:
            versions = entry.get("versions", [])
            if isinstance(versions, list):
                return [v for v in versions if isinstance(v, dict)]
    return []


def build_manifest(
    build_fields: dict[str, str],
    version: str,
    checksum: str,
    source_url: str,
    existing_versions: list[dict[str, Any]],
) -> list[dict[str, Any]]:
    """Build the Jellyfin repository manifest array."""
    required = ("guid", "name", "description", "overview", "owner", "category", "targetAbi")
    missing = [key for key in required if not build_fields.get(key)]
    if missing:
        raise ValueError(f"Missing required build.yaml fields: {', '.join(missing)}")

    timestamp = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    new_version_entry: dict[str, Any] = {
        "version": version,
        "changelog": build_fields.get("changelog", ""),
        "targetAbi": build_fields["targetAbi"],
        "sourceUrl": source_url,
        "checksum": checksum,
        "timestamp": timestamp,
    }

    deduped_existing = [
        item for item in existing_versions if str(item.get("version", "")) != version
    ]

    plugin_entry: dict[str, Any] = {
        "guid": build_fields["guid"].replace("-", "").lower(),
        "name": build_fields["name"],
        "description": build_fields["description"],
        "overview": build_fields["overview"],
        "owner": build_fields["owner"],
        "category": build_fields["category"],
        "versions": [new_version_entry, *deduped_existing],
    }
    return [plugin_entry]


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    """Parse command-line arguments."""
    parser = argparse.ArgumentParser(
        description="Generate Jellyfin plugin repository manifest.json."
    )
    parser.add_argument("--build-yaml", type=Path, required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--zip-path", type=Path, required=True)
    parser.add_argument("--source-url", required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--existing-manifest", type=Path, default=None)
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    """Entry point for manifest generation."""
    args = parse_args(argv)
    if not args.build_yaml.is_file():
        raise FileNotFoundError(f"build.yaml not found: {args.build_yaml}")
    if not args.zip_path.is_file():
        raise FileNotFoundError(f"Plugin zip not found: {args.zip_path}")

    fields = parse_build_yaml(args.build_yaml)
    checksum = compute_md5(args.zip_path)
    existing = load_existing_versions(args.existing_manifest, fields["guid"])
    manifest = build_manifest(
        build_fields=fields,
        version=args.version,
        checksum=checksum,
        source_url=args.source_url,
        existing_versions=existing,
    )

    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(
        json.dumps(manifest, indent=2) + "\n",
        encoding="utf-8",
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
