# Track Plan

## Phase 1: Resolve open design questions
- [ ] Task: Decide whether `Copy (no transcoding)` stays (and how it is represented) or is dropped
- [ ] Task: Decide the valid container/codec combination matrix (e.g., EAC3 in MP4) and whether the UI blocks or warns on invalid combinations
- [ ] Task: Record decisions in this spec and in `plan.md` before any code change
- [ ] Task: Conductor - User Manual Verification 'Resolve open design questions' (Protocol in workflow.md)

## Phase 2: Configuration model and migration
- [ ] Task: Replace `TranscodeProfile` with `Container`, `VideoCodec`, `AudioCodec` settings
  - [ ] Sub-task: Write tests for new config fields, defaults, and validation of the combination matrix (Red)
  - [ ] Sub-task: Implement fields + server-side validation on save (Green)
  - [ ] Sub-task: Write and implement migration from old `TranscodeProfile` values (`HevcEac3`, `HevcAc3`, `Copy`) in config loading
- [ ] Task: Conductor - User Manual Verification 'Configuration model and migration' (Protocol in workflow.md)

## Phase 3: Transcode pipeline mapping
- [ ] Task: Map container/video/audio selections to ffmpeg arguments and output extension
  - [ ] Sub-task: Write tests for argument mapping incl. hardware acceleration fallback paths (Red)
  - [ ] Sub-task: Implement mapping in the convert service (Green)
- [ ] Task: Conductor - User Manual Verification 'Transcode pipeline mapping' (Protocol in workflow.md)

## Phase 4: Dashboard UI
- [ ] Task: Replace the profile dropdown with three dropdowns in `configPage.html`
  - [ ] Sub-task: Implement defaults, dependency wiring, and invalid-combination blocking/warning per Phase 1 decisions
  - [ ] Sub-task: Verify keyboard reachability and accessible labels
- [ ] Task: Conductor - User Manual Verification 'Dashboard UI' (Protocol in workflow.md)

## Phase 5: End-to-end verification
- [ ] Task: Extend CI E2E (or manual check) to confirm a converted trailer uses the selected container/codecs
- [ ] Task: Conductor - User Manual Verification 'End-to-end verification' (Protocol in workflow.md)