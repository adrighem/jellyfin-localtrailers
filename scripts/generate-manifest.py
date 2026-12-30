#!/usr/bin/env python3
"""Generate Jellyfin plugin metadata from build.yaml.

Two outputs, each optional:
- repository manifest.json (--output): what a Jellyfin plugin repository serves.
- plugin meta.json (--meta-output): shipped inside the plugin zip, so manual
  installs get name, version, and logo without a repository.
"""

from __future__ import annotations

import argparse
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import re
from typing import Any
from urllib.parse import urlsplit


_KEY_LINE_RE = re.compile(r"^([A-Za-z0-9_]+)\s*:\s*(.*)$")

_VERSION_RE = re.compile(r"^(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:\.(\d+))?$")


def normalize_version(version: str) -> str:
    """Pad a version to four numeric parts (Major.Minor.Patch.Build).

    Jellyfin reports the plugin assembly version (always four parts) through
    the /Plugins API and the dashboard builds the plugin image and
    enable/disable URLs from it, while the server resolves those URLs against
    the manifest version. A manifest version like "0.9" therefore 404s the
    plugin card image (jellyfin-localtrailers issue #1), so every released
    version must be four parts.
    """
    match = _VERSION_RE.match(version.strip())
    if match is None:
        raise ValueError(
            f"version must be one to four dot-separated numbers, got {version!r}"
        )
    return ".".join(part if part is not None else "0" for part in match.groups())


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


_REQUIRED_FIELDS = (
    "guid",
    "name",
    "description",
    "overview",
    "owner",
    "category",
    "targetAbi",
)


def require_fields(build_fields: dict[str, str]) -> None:
    """Fail loudly when build.yaml lacks a field both outputs need."""
    missing = [key for key in _REQUIRED_FIELDS if not build_fields.get(key)]
    if missing:
        raise ValueError(f"Missing required build.yaml fields: {', '.join(missing)}")


def utc_timestamp() -> str:
    """Return the current UTC time in the format Jellyfin manifests use."""
    return datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def image_file_name(build_fields: dict[str, str]) -> str:
    """Return the file name of build.yaml imageUrl, or an empty string.

    Jellyfin stores a repository image under the last URL segment, so using the
    same name for the bundled image keeps repository and manual installs alike.
    """
    image_url = build_fields.get("imageUrl", "")
    if not image_url:
        return ""
    name = urlsplit(image_url).path.rsplit("/", 1)[-1]
    if not name:
        raise ValueError(f"build.yaml imageUrl has no file name: {image_url}")
    return name


def build_meta(build_fields: dict[str, str], version: str) -> dict[str, Any]:
    """Build the plugin-folder meta.json (Jellyfin PluginManifest)."""
    require_fields(build_fields)
    meta: dict[str, Any] = {
        "category": build_fields["category"],
        "changelog": build_fields.get("changelog", ""),
        "description": build_fields["description"],
        "guid": build_fields["guid"].lower(),
        "name": build_fields["name"],
        "overview": build_fields["overview"],
        "owner": build_fields["owner"],
        "targetAbi": build_fields["targetAbi"],
        "timestamp": utc_timestamp(),
        "version": version,
        "status": "Active",
        "autoUpdate": True,
        "assemblies": [],
    }
    # Relative to the plugin folder; Jellyfin refuses paths outside it.
    image_name = image_file_name(build_fields)
    if image_name:
        meta["imagePath"] = image_name
    return meta


def build_manifest(
    build_fields: dict[str, str],
    version: str,
    checksum: str,
    source_url: str,
    existing_versions: list[dict[str, Any]],
) -> list[dict[str, Any]]:
    """Build the Jellyfin repository manifest array."""
    require_fields(build_fields)

    timestamp = utc_timestamp()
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
    }
    # Optional: Jellyfin shows it in the catalog and copies it next to the
    # plugin on install (meta.json imagePath).
    if build_fields.get("imageUrl"):
        plugin_entry["imageUrl"] = build_fields["imageUrl"]
    plugin_entry["versions"] = [new_version_entry, *deduped_existing]
    return [plugin_entry]


def parse_args(argv: list[str] | None = None) -> argparse.Namespace:
    """Parse command-line arguments."""
    parser = argparse.ArgumentParser(
        description="Generate Jellyfin plugin repository manifest.json and/or meta.json."
    )
    parser.add_argument("--build-yaml", type=Path, required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument(
        "--meta-output",
        type=Path,
        default=None,
        help="Write the plugin-folder meta.json here.",
    )
    parser.add_argument(
        "--output",
        type=Path,
        default=None,
        help="Write the repository manifest.json here (needs --zip-path, --source-url).",
    )
    parser.add_argument("--zip-path", type=Path, default=None)
    parser.add_argument("--source-url", default=None)
    parser.add_argument("--existing-manifest", type=Path, default=None)
    args = parser.parse_args(argv)
    if args.output is None and args.meta_output is None:
        parser.error("nothing to do: give --output and/or --meta-output")
    if args.output is not None and (args.zip_path is None or not args.source_url):
        parser.error("--output requires --zip-path and --source-url")
    return args


def write_json(path: Path, data: Any) -> None:
    """Write data as indented JSON, creating parent folders."""
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")


def main(argv: list[str] | None = None) -> int:
    """Entry point for manifest generation."""
    args = parse_args(argv)
    if not args.build_yaml.is_file():
        raise FileNotFoundError(f"build.yaml not found: {args.build_yaml}")

    fields = parse_build_yaml(args.build_yaml)
    version = normalize_version(args.version)
    if args.meta_output is not None:
        write_json(args.meta_output, build_meta(fields, version))
    if args.output is None:
        return 0

    if not args.zip_path.is_file():
        raise FileNotFoundError(f"Plugin zip not found: {args.zip_path}")
    checksum = compute_md5(args.zip_path)
    existing = load_existing_versions(args.existing_manifest, fields["guid"])
    manifest = build_manifest(
        build_fields=fields,
        version=version,
        checksum=checksum,
        source_url=args.source_url,
        existing_versions=existing,
    )

    write_json(args.output, manifest)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
