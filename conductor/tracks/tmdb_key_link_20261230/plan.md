# Track Plan

## Phase 1: Add TMDB API key page link to the configuration page
- [ ] Task: Add clickable link to `https://www.themoviedb.org/settings/api` next to the TMDB API key field
  - [ ] Sub-task: Add anchor with `target="_blank"` and `rel="noopener noreferrer"` in `configPage.html`, styled consistently with existing hint text
  - [ ] Sub-task: Verify keyboard focus and accessible name
- [ ] Task: Build and verify the dashboard page renders the link (manual check in dev Jellyfin or CI E2E page load)
- [ ] Task: Conductor - User Manual Verification 'Add TMDB API key page link to the configuration page' (Protocol in workflow.md)