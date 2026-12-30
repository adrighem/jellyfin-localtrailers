# Track Specification

## Overview
- Fix the missing plugin image in the Jellyfin dashboard after install and restart (issue #1).

## Background
- After installing the plugin and restarting Jellyfin, the plugin image was missing in the dashboard.
- The release manifest pointed `imageUrl` at `releases/latest/download/logo.png`, which only resolves once a release with the `logo.png` asset exists (v0.9 and later).
- Root cause found during investigation: v0.9 shipped a two-part manifest version (`0.9`) while the plugin assembly version is always four parts (`0.9.0.0`). Jellyfin builds the dashboard plugin-image URL from the version reported by the manifest, producing a URL that does not resolve.

## Functional Requirements
- The dashboard plugin image must resolve for installs from the catalog repository.
- Manifest and assembly versions must stay four-part so the image URL Jellyfin constructs always matches a released asset.
- A plugin logo asset must exist in releases (`logo.png`) and in the repo (`assets/logo.png`, `assets/logo.svg`).

## Non-Functional Requirements
- No runtime behavior change; packaging/manifest correctness only.

## Acceptance Criteria
- After installing v0.9.1.0 (or later) from the catalog repository and restarting Jellyfin, the plugin image appears in Dashboard → Plugins.
- `scripts/generate-manifest.py` enforces four-part versions.
- Release workflow ships `logo.png` as a downloadable release asset.

## Out of Scope
- Changes to the plugin's runtime behavior or configuration.

## Dependencies
- GitHub Releases assets (`logo.png`), release workflow (`scripts/generate-manifest.py`, `.github/workflows/release.yml`).

## Resolution
- Fixed in v0.9.1.0: commits `e69e698` (add plugin logo for catalog and manual installs) and `ad2506b` (enforce 4-part versions so the dashboard plugin image resolves). Issue closed 2026-12-27.
- Reopened 2026-12-30: the 1.0.0.0 release-prep commit `483b48e` removed the image machinery (logo assets, `imageUrl`, `meta.json` bundling, e2e image assertions), so the dashboard image is missing again. Phase 3 re-implements the fix on the current pipeline.