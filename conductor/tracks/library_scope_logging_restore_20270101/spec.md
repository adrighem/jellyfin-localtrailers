# Spec: Restore run-start library scope logging and library-selection hint (issue #5 reopened)

## Background

Issue #5 ("Library selection behaves unexpectedly") was fixed by `29528ea` (run-start library scope logging + clearer UI hint) and closed 2026-12-28. The 1.0.0.0 release prep `483b48e` ("drop plugin image bundling, run-start logging, conductor artifacts") reverted both changes as collateral damage. Issue #5 is now REOPENED with bolderbast's repro on 0.9.1: 2 libraries selected in the UI, yet the scheduled task reports `Processed=0, Skipped=0` in 88 ms — meaning zero eligible items were found, with no log evidence of which libraries were in scope.

## Problem

- Without run-start logging, a zero-eligible-items run (stale library GUIDs, wrong collection type, query mismatch) is undiagnosable from the server log.
- The settings page hint regressed to the ambiguous "Leave all unchecked to process all movie and TV libraries." wording that made the all-vs-none semantics easy to misread (the original complaint of issue #5).

## Goals

1. Restore run-start logging in `TrailerPipeline.ProcessAllAsync`: effective library scope (resolved library names, or "all libraries (none explicitly enabled)") plus eligible item count at Information level; per-library eligible counts at Debug level and in the DebugMode debug log file.
2. Restore `IMediaLibraryAdapter.GetLibraryName` and its `JellyfinMediaLibraryAdapter` implementation.
3. Restore the clearer UI hint: "Only the checked libraries are processed. If no library is checked, every movie and TV library is processed."
4. Regression tests for the restored logging (named-library scope; all-libraries scope).
5. CHANGELOG `[Unreleased]` entry.

## Non-goals

- No changes to the library filtering logic itself. It was verified correct end-to-end (checked boxes → `EnabledLibraries` → `TopParentIds` filter; empty selection = all libraries, matching Jellyfin's default query behavior), and the 0.9.1 adapter code is identical to current.
- Root cause of bolderbast's zero-eligible-items run stays open until the logging ships in a build the reporter can run; the restored logging is the diagnostic path.

## Acceptance

- A scheduled/full run logs `Trailer run started. Library scope: <scope>. Eligible items: <count>.` at Information level, with resolved library names when IDs parse and libraries exist.
- With an empty `EnabledLibraries`, the scope reads "all libraries (none explicitly enabled)".
- Settings page shows the clarified hint.
- Test suite green; build 0 warnings.
