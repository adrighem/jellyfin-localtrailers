# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html). Jellyfin plugin versions are always four-part `Major.Minor.Patch.Build`: the dashboard builds the plugin image URL from the assembly version while the server resolves it against the manifest version, so a short version like `0.9` 404s the plugin card image.

## [Unreleased]

### Added

- **Run-start library logging (issue #5)**: `TrailerPipeline.ProcessAllAsync` now logs the effective library scope (resolved library names for explicitly enabled libraries, or "all libraries" when none are selected) and the eligible item count per library, to both the Jellyfin log (info/debug) and the plugin debug log (`DebugMode`). A new `IMediaLibraryAdapter.GetLibraryName` resolves library display names for the log lines.

### Changed

- **Library selection hint (issue #5)**: the settings page now states both semantics explicitly — only checked libraries are processed, and with nothing checked every movie and TV library is processed. Library selection itself was verified correct end-to-end (checked boxes → `EnabledLibraries` → `TopParentIds` filter; empty selection means "all libraries", matching Jellyfin's default query behavior).

## [0.9.1.0] - 2026-12-27

### Fixed

- **Plugin card image 404 in the Jellyfin dashboard (issue #1)**: v0.9 shipped meta.json version `0.9` while the assembly version is always four parts (`0.9.0.0`); Jellyfin builds the dashboard image URL from the assembly version but resolves it against the manifest version, so `/Plugins/{id}/0.9.0.0/Image` returned 404. Releases now always ship four-part versions: the release workflow normalizes the tag/dispatch input to `Major.Minor.Patch.Build`, `generate-manifest.py` pads short versions, and the CI e2e asserts the version reported by `/Plugins` equals the meta.json version before fetching the plugin image.

## [0.9] - 2026-12-27

Initial release for **Jellyfin 12.x** (`targetAbi: 12.0.0.0`, `.NET 10`).

### Added

- **TMDB trailer discovery (`TrailerDiscoveryService`)**: Fetches YouTube trailers and teasers for movies, series, and seasons (using episode 1 videos), ranked by configured preferred languages, English fallback, and first available, preferring `Trailer` over `Teaser`.
- **Downloader (`TrailerDownloadService` + `ProcessRunner`)**: Downloads best available quality with `yt-dlp` (`bv*+ba/b` merged to `.mkv`) into a temporary buffer folder, with optional cookies file support (`--cookies`) and bounded output capture.
- **Converter (`TrailerConvertService` + `TrailerPathHelper`)**: Converts trailers with `ffmpeg` using `HevcEac3` (default), `HevcAc3`, or `Copy` profiles, copies compatible audio streams (`eac3`/`ac3`) when probed via `ffprobe`, supports `NVENC`, `QSV`, and `VAAPI` hardware acceleration with automatic fallback to CPU (`libx265`) and `AC3`, and places files atomically into `<mediafolder>/trailers/trailer.mkv` (and `trailer2.mkv`, `trailer3.mkv`, …).
- **Orchestration & state (`TrailerPipeline` + `TrailerStateStore`)**: End-to-end pipeline with rename-safe JSON state (`trailer-state.json` keyed by library ID, media kind, TMDB ID, and season), `MaxConcurrency` limiting, per-item deduplication, automatic retry (up to 3 attempts), and optional library item refresh (`AutoRefreshLibrary`).
- **Triggers & REST API**: Library post-scan task (`TrailerLibraryPostScanTask`), daily scheduled task (`TrailerScheduledTask`), and admin REST endpoints (`POST /LocalTrailers/Process/{itemId}`, `POST /LocalTrailers/ProcessLibrary/{libraryId}`, `GET /LocalTrailers/Errors`).
- **Dashboard UI & diagnostics**: Settings page (`configPage.html`) with library selection, validation, recent error reporting with per-item retry, and optional `DebugMode` writing daily UTC debug logs (`DataFolderPath/logs/debug-<date>.log`) while retaining failed conversion buffers.
- **Plugin logo**: Gold ticket stub logo (`assets/logo.svg`, exported to `assets/logo.png`) published as release asset `logo.png` and referenced by the repository manifest `imageUrl`, so Jellyfin shows it in the plugin catalog and on the installed plugin card. The release zip bundles `logo.png` and a generated `meta.json` (`imagePath`), so manual installs show it too.

### Security

- Uses `ProcessStartInfo.ArgumentList` without shell interpolation to prevent command injection when invoking `yt-dlp`, `ffmpeg`, and `ffprobe`.
- Redacts TMDB API keys (`api_key=...` and literal key values) and sanitizes control/newline characters in logs and exceptions.
- Restricts REST API endpoints to elevated administrators (`Policies.RequiresElevation`).

### Verification

- Enforces `TreatWarningsAsErrors`, `AnalysisMode=AllEnabledByDefault`, StyleCop, SerilogAnalyzer, and `VerifyPluginGuid` at build time.
- Verified with the `Jellyfin.Plugin.LocalTrailers.Tests` xUnit suite covering configuration serialization, TMDB discovery and retry handling, process execution, download/conversion services, atomic placement, state store, debug log writer, pipeline orchestration, scheduled/post-scan tasks, REST controller, and a live `ffmpeg` lavfi smoke test.
