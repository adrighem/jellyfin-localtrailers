# Track Plan

## Phase 1: Diagnose and fix the missing dashboard image
- [x] Task: Reproduce and identify root cause (two-part manifest version `0.9` vs four-part assembly version) [checkpoint: ad2506b]
- [x] Task: Add plugin logo asset for catalog and manual installs (`assets/logo.png`, `assets/logo.svg`) [checkpoint: e69e698]
- [x] Task: Enforce four-part versions in manifest generation (`scripts/generate-manifest.py`) [checkpoint: ad2506b]
- [x] Task: Ship `logo.png` as a release asset and set `imageUrl` accordingly [checkpoint: ad2506b]
- [x] Task: Conductor - User Manual Verification 'Diagnose and fix the missing dashboard image' (Protocol in workflow.md) — verified in v0.9.1.0; image resolves in dashboard

## Phase 2: Release and confirm
- [x] Task: Release v0.9.1.0 with the fix [checkpoint: ad2506b]
- [x] Task: Conductor - User Manual Verification 'Release and confirm' (Protocol in workflow.md) — issue #1 closed as completed 2026-12-27

## Phase 3: Re-implement plugin image support for 1.0.0.0 (issue #1 reopened 2026-12-30)
- [x] Task: Add unit tests for manifest generation (four-part version normalization, meta.json `imagePath`, manifest `imageUrl`) [9a17002]
- [x] Task: Restore `imageUrl` (and four-part version note) in `build.yaml` [612d653]
- [x] Task: Restore `normalize_version`, `build_meta` (`--meta-output`), and manifest `imageUrl` in `scripts/generate-manifest.py` [9a17002]
- [x] Task: Release workflow: bundle `meta.json` + `logo.png` into the zip, upload `logo.png` as release asset, normalize 1-4 part versions to four parts [b370bba]
- [x] Task: CI: stamp the assembly version from `build.yaml` and restore e2e image assertions (`HasImage`, `/Plugins` version == meta.json version, image endpoint returns `logo.png`) [4ab45d2]
- [x] Task: Restore logo docs in README/CHANGELOG [f1ff2bf]
- [ ] Task: Conductor - User Manual Verification 'Re-implement plugin image support for 1.0.0.0' (Protocol in workflow.md)