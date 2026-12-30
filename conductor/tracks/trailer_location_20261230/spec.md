# Track Specification

## Overview
- Make the trailer save location configurable (issue #6).

## Background
- Trailers are always stored in `<media folder>/trailers/trailer.mkv` (plus `trailer2.mkv`, … for additional trailers). There is no setting for the save location.

## Functional Requirements
- Add a setting for the trailer save location with at least these options:
  - `./trailer.mkv` (default) — next to the movie/series file
  - `./<movie name>-trailer.mkv` — next to the media file, named after the item
  - `./trailers/Trailer.mkv` — inside the `trailers` subfolder (current behavior; current files use lowercase `trailer.mkv`)
- Multiple trailers per item must get deterministic names in each layout (e.g., `trailer2.mkv`, or `<name>-trailer2.mkv` in the flat named layout — resolve in open questions).
- Migrate or preserve existing files when switching layout (resolve in open questions).

## Open Questions (resolve before implementation)
- Jellyfin only auto-detects files in the `trailers/` subfolder (directory rule, plus the `trailer` filename rule inside it). Verify whether a flat `trailer.mkv` or `<name>-trailer.mkv` next to the media file is indexed as a local trailer — if not, those options would produce files Jellyfin ignores, and the UI/docs must say so (or the options must be dropped).
- Naming for multiple trailers in the flat layout (`<name>-trailer2.mkv`?).
- Migrate existing `trailers/trailer.mkv` files when switching layout, or leave them?

## Non-Functional Requirements
- Atomic placement must be preserved for all layouts (temp buffer → final location).
- State tracking (`trailer-state.json`) must remain rename-safe across layout changes.

## Acceptance Criteria
- The selected layout is honored for new downloads and verified by tests (path/naming logic) and, where feasible, E2E indexing checks.
- Switching layouts does not corrupt state or lose existing trailers.
- UI documents which layouts Jellyfin indexes natively.

## Out of Scope
- Changing the Jellyfin indexing rules themselves.
- Supporting arbitrary user-defined paths beyond the enumerated layouts (unless the open-questions resolution decides otherwise).

## Dependencies
- `PluginConfiguration` (new setting + migration), `TrailerPathHelper`, `TrailerPipeline` placement logic, `configPage.html`, unit tests, CI E2E.