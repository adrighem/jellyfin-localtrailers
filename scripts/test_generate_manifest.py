#!/usr/bin/env python3
"""Unit tests for generate-manifest.py (issue #1: plugin image support).

Run with: python3 -m unittest discover -s scripts -p "test_*.py" -v
"""

from __future__ import annotations

import importlib.util
from pathlib import Path
import unittest

_MODULE_PATH = Path(__file__).parent / "generate-manifest.py"
_spec = importlib.util.spec_from_file_location("generate_manifest", _MODULE_PATH)
assert _spec is not None and _spec.loader is not None
generate_manifest = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(generate_manifest)

_BASE_FIELDS = {
    "guid": "E7823EA9-08BC-42EF-9EB4-558469C66827",
    "name": "Local Trailers",
    "description": "desc",
    "overview": "overview",
    "owner": "adrighem",
    "category": "General",
    "targetAbi": "12.0.0.0",
    "changelog": "changelog",
}


class NormalizeVersionTests(unittest.TestCase):
    def test_pads_short_versions_to_four_parts(self):
        self.assertEqual(generate_manifest.normalize_version("0.9"), "0.9.0.0")
        self.assertEqual(generate_manifest.normalize_version("1"), "1.0.0.0")
        self.assertEqual(generate_manifest.normalize_version("1.0"), "1.0.0.0")
        self.assertEqual(generate_manifest.normalize_version("1.0.0"), "1.0.0.0")

    def test_keeps_four_part_version(self):
        self.assertEqual(generate_manifest.normalize_version("1.0.0.0"), "1.0.0.0")

    def test_rejects_non_numeric_and_overlong_versions(self):
        for bad in ("abc", "1.x.0.0", "1.0.0.0.0", ""):
            with self.assertRaises(ValueError, msg=bad):
                generate_manifest.normalize_version(bad)


class ImageFileNameTests(unittest.TestCase):
    def test_extracts_file_name_from_image_url(self):
        fields = {"imageUrl": "https://github.com/adrighem/jellyfin-localtrailers/releases/latest/download/logo.png"}
        self.assertEqual(generate_manifest.image_file_name(fields), "logo.png")

    def test_empty_image_url_yields_empty_name(self):
        self.assertEqual(generate_manifest.image_file_name({}), "")

    def test_image_url_without_file_name_raises(self):
        with self.assertRaises(ValueError):
            generate_manifest.image_file_name({"imageUrl": "https://example.com/"})


class BuildMetaTests(unittest.TestCase):
    def test_meta_has_required_keys_and_image_path(self):
        fields = dict(_BASE_FIELDS, imageUrl="https://example.com/logo.png")
        meta = generate_manifest.build_meta(fields, "1.0.0.0")
        self.assertEqual(meta["guid"], _BASE_FIELDS["guid"].lower())
        self.assertEqual(meta["version"], "1.0.0.0")
        self.assertEqual(meta["imagePath"], "logo.png")
        self.assertEqual(meta["status"], "Active")
        self.assertTrue(meta["autoUpdate"])

    def test_meta_without_image_url_has_no_image_path(self):
        meta = generate_manifest.build_meta(dict(_BASE_FIELDS), "1.0.0.0")
        self.assertNotIn("imagePath", meta)

    def test_meta_requires_fields(self):
        with self.assertRaises(ValueError):
            generate_manifest.build_meta({"guid": "x"}, "1.0.0.0")


class BuildManifestTests(unittest.TestCase):
    def test_manifest_includes_image_url(self):
        fields = dict(_BASE_FIELDS, imageUrl="https://example.com/logo.png")
        manifest = generate_manifest.build_manifest(fields, "1.0.0.0", "abc123", "https://example.com/x.zip", [])
        self.assertEqual(manifest[0]["imageUrl"], "https://example.com/logo.png")
        self.assertEqual(manifest[0]["versions"][0]["version"], "1.0.0.0")

    def test_manifest_without_image_url_omits_it(self):
        manifest = generate_manifest.build_manifest(dict(_BASE_FIELDS), "1.0.0.0", "abc123", "https://example.com/x.zip", [])
        self.assertNotIn("imageUrl", manifest[0])

    def test_manifest_dedupes_existing_versions(self):
        existing = [{"version": "1.0.0.0", "checksum": "old"}]
        manifest = generate_manifest.build_manifest(
            dict(_BASE_FIELDS), "1.0.0.0", "new", "https://example.com/x.zip", existing
        )
        versions = manifest[0]["versions"]
        self.assertEqual(len(versions), 1)
        self.assertEqual(versions[0]["checksum"], "new")


if __name__ == "__main__":
    unittest.main()
