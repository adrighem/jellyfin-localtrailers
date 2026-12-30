# Track Specification

## Overview
- Verify the library selection checkbox behavior end-to-end and add run-start observability (issue #5).

## Background
- Checking/unchecking libraries in the configuration appeared to behave unexpectedly; the selection seemed to work backwards.
- Actual semantics: an empty selection means all movie and TV libraries are processed (matching Jellyfin's default query behavior where an empty top-parent filter means no filtering). Unchecking everything therefore still processes everything — intended, but easy to misread.
- With debug logging enabled, nothing was logged about which libraries were included or excluded during a run.

## Functional Requirements
- Verify the end-to-end checkbox behavior: save → `EnabledLibraries` → Jellyfin `TopParentIds` query filter; fix if broken.
- Log the effective library scope and the eligible item count per library at debug level when a run starts (Jellyfin log + plugin debug log when Debug Mode is on).
- Make the "all vs none" semantics clearer in the UI hint.

## Non-Functional Requirements
- Logging must be concise at normal level; detailed scope logging only when `DebugMode` is enabled.
- No change to the processing semantics (empty selection = all libraries).

## Acceptance Criteria
- Verified: checked libraries flow through save → `EnabledLibraries` → `TopParentIds` filter; not inverted.
- Every run logs the resolved library names (or "all libraries (none explicitly enabled)") plus eligible item counts per library.
- UI hint reads: "Only the checked libraries are processed. If no library is checked, every movie and TV library is processed."

## Out of Scope
- Changing the empty-selection-means-all semantics.
- Library selection UI redesign beyond the hint text.

## Dependencies
- `TrailerPipeline` run-start logging, `JellyfinMediaLibraryAdapter` library resolution, `configPage.html` hint text.

## Resolution
- Verified end-to-end (not inverted); observability and clarity fixed on main in commit `29528ea`. Issue closed as completed 2026-12-28.