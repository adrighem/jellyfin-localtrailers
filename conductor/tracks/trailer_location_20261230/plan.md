# Track Plan

## Phase 1: Resolve open design questions
- [ ] Task: Verify against Jellyfin 12 whether flat `trailer.mkv` / `<name>-trailer.mkv` next to the media file are indexed as local trailers (live check or source inspection of the resolver rules)
- [ ] Task: Decide multiple-trailer naming for the flat layout(s)
- [ ] Task: Decide migration behavior when switching layouts (migrate vs leave existing files)
- [ ] Task: Record decisions in this spec before any code change
- [ ] Task: Conductor - User Manual Verification 'Resolve open design questions' (Protocol in workflow.md)

## Phase 2: Configuration and path/naming logic
- [ ] Task: Add the save-location setting with migration-safe defaults
  - [ ] Sub-task: Write tests for the new setting, defaults, and validation (Red)
  - [ ] Sub-task: Implement setting + server-side validation (Green)
- [ ] Task: Implement layout-aware path and naming in `TrailerPathHelper`/pipeline
  - [ ] Sub-task: Write tests for each layout incl. multiple trailers and item-name sanitization (Red)
  - [ ] Sub-task: Implement placement logic with atomic write preserved (Green)
- [ ] Task: Conductor - User Manual Verification 'Configuration and path/naming logic' (Protocol in workflow.md)

## Phase 3: Dashboard UI
- [ ] Task: Add the save-location dropdown to `configPage.html` with a hint documenting which layouts Jellyfin indexes natively
  - [ ] Sub-task: Keyboard reachability and accessible labels
- [ ] Task: Conductor - User Manual Verification 'Dashboard UI' (Protocol in workflow.md)

## Phase 4: End-to-end verification
- [ ] Task: Extend CI E2E to verify the selected layout produces indexed local trailers (or document why a layout is not indexable)
- [ ] Task: Conductor - User Manual Verification 'End-to-end verification' (Protocol in workflow.md)