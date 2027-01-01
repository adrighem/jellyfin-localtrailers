# Track Plan

## Phase 1: Surface DebugMode per-step detail at Information level

- [ ] Task: Write failing tests asserting DebugMode-gated TMDB endpoint, yt-dlp command line, and ffmpeg command line are logged at Information level (and absent when DebugMode is off) using a level-recording logger [checkpoint: 3a454d8]
- [ ] Task: Raise the DebugMode-gated detail lines in `TrailerDiscoveryService` and `TrailerDownloadService` from Debug to Information; add a DebugMode-gated ffmpeg command-line Information line in `TrailerConvertService` [checkpoint: 3a454d8]
- [x] Task: Conductor - User Manual Verification 'DebugMode per-step detail in Jellyfin log' (Protocol in workflow.md) - verified by user 2027-01-01 [checkpoint: 3a454d8]