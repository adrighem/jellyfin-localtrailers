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