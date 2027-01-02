# Track Plan

## Phase 1: Restore run-start library scope logging and selection hint

- [x] Task: Restore `IMediaLibraryAdapter.GetLibraryName` + `JellyfinMediaLibraryAdapter` implementation and `TrailerPipeline.LogRunStartAsync`/`ResolveLibraryLabel` run-start logging (Information scope + item count, Debug per-library counts, debug-log mirror) [checkpoint: 1652f0a]
- [x] Task: Restore the clarified library-selection hint in `configPage.html` [checkpoint: 1652f0a]
- [x] Task: Add regression tests for run-start scope logging (named-library scope + all-libraries scope) [checkpoint: 1652f0a]
- [x] Task: Conductor - User Manual Verification 'Run-start library scope logging in Jellyfin log' (Protocol in workflow.md) - verified by user 2027-01-02 [checkpoint: 1652f0a]
