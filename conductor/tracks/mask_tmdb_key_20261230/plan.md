# Track Plan

## Phase 1: Mask the TMDB API key in the settings UI
- [ ] Task: Implement masked display with show/hide toggle for the TMDB API key field
  - [ ] Sub-task: Render the key masked by default (e.g., `type="password"` or a masked text overlay) in `configPage.html`
  - [ ] Sub-task: Add a show/hide toggle button/checkbox with accessible name and keyboard support
  - [ ] Sub-task: Ensure form save still submits the real key value while masked
- [ ] Task: Verify masking does not break config save round-trip (manual check on dev dashboard or CI page-load check)
- [ ] Task: Conductor - User Manual Verification 'Mask the TMDB API key in the settings UI' (Protocol in workflow.md)