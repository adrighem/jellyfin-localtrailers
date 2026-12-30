# Track Specification

## Overview
- Add a clickable link to the TMDB API key settings page in the plugin configuration (issue #2).

## Background
- The TMDB API key field only has a hint text ("v3 key from themoviedb.org"). Users must leave the Jellyfin dashboard to find where to create a key.

## Functional Requirements
- Add a clickable link to `https://www.themoviedb.org/settings/api` next to the TMDB API key field in `Configuration/configPage.html`.
- The link must open in a new tab (`target="_blank"` with appropriate `rel` attributes).

## Non-Functional Requirements
- No change to configuration storage or validation.
- Keep the existing hint text; the link complements it.

## Acceptance Criteria
- The settings page shows a clickable "TMDB API key" (or equivalent) link next to the key field.
- Clicking the link opens `https://www.themoviedb.org/settings/api` in a new browser tab.
- Link is keyboard reachable and has an accessible name.

## Out of Scope
- Any change to how the TMDB key is stored, validated, or masked (see track `mask_tmdb_key_20261230`).

## Dependencies
- `Jellyfin.Plugin.LocalTrailers/Configuration/configPage.html` only.