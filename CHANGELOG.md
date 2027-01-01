# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html) (using Jellyfin's 4-part `Major.Minor.Patch.Build` plugin version).

## [Unreleased]

### Added

- **Run-start library logging (issue #5, reopened)**: `TrailerPipeline.ProcessAllAsync` logs the effective library scope (resolved library names for explicitly enabled libraries, or "all libraries (none explicitly enabled)" when none are selected) and the eligible item count, to both the Jellyfin log (Information) and the plugin debug log (`DebugMode`), plus per-library eligible item counts at Debug level. This restores the observability added in `29528ea`, which was inadvertently dropped by the 1.0.0.0 release prep (`483b48e`), so zero-eligible-item runs are diagnosable from the server log.

### Changed

- **Library selection hint (issue #5, reopened)**: the settings page again states both semantics explicitly — only checked libraries are processed, and with nothing checked every movie and TV library is processed.

## [1.0.0.0] - 2026-12-20

Initial release for **Jellyfin 12.x** (`targetAbi: 12.0.0.0`, `.NET 10`).

### Added

- **TMDB trailer discovery (`TrailerDiscoveryService`)**: Fetches YouTube trailers and teasers for movies, series, and seasons (using episode 1 videos), ranked by configured preferred languages, English fallback, and first available, preferring `Trailer` over `Teaser`.
- **Downloader (`TrailerDownloadService` + `ProcessRunner`)**: Downloads best available quality with `yt-dlp` (`bv*+ba/b` merged to `.mkv`) into a temporary buffer folder, with optional cookies file support (`--cookies`) and bounded output capture.
- **Converter (`TrailerConvertService` + `TrailerPathHelper`)**: Converts trailers with `ffmpeg` using `HevcEac3` (default), `HevcAc3`, or `Copy` profiles, copies compatible audio streams (`eac3`/`ac3`) when probed via `ffprobe`, supports `NVENC`, `QSV`, and `VAAPI` hardware acceleration with automatic fallback to CPU (`libx265`) and `AC3`, and places files atomically into `<mediafolder>/trailers/Trailer.mkv` (and `Trailer (N).mkv`).
- **Orchestration & state (`TrailerPipeline` + `TrailerStateStore`)**: End-to-end pipeline with rename-safe JSON state (`trailer-state.json` keyed by library ID, media kind, TMDB ID, and season), `MaxConcurrency` limiting, per-item deduplication, automatic retry (up to 3 attempts), and optional library item refresh (`AutoRefreshLibrary`).
- **Triggers & REST API**: Library post-scan task (`TrailerLibraryPostScanTask`), daily scheduled task (`TrailerScheduledTask`), and admin REST endpoints (`POST /LocalTrailers/Process/{itemId}`, `POST /LocalTrailers/ProcessLibrary/{libraryId}`, `GET /LocalTrailers/Errors`).
- **Dashboard UI & diagnostics**: Settings page (`configPage.html`) with library selection, validation, recent error reporting with per-item retry, and optional `DebugMode` writing daily UTC debug logs (`DataFolderPath/logs/debug-<date>.log`) while retaining failed conversion buffers.
- **Plugin image (issue #1)**: `assets/logo.png` ships as a release asset and is referenced by `build.yaml` `imageUrl` for the repository manifest; the release zip carries `logo.png` plus a generated `meta.json` (`imagePath`) so both catalog and manual installs show the logo. Release and CI enforce four-part `Major.Minor.Patch.Build` versions everywhere (manifest, assembly, release tag) because a short version 404s the dashboard plugin image; e2e asserts `HasImage` and that the image endpoint returns `logo.png`.

### Security

- Uses `ProcessStartInfo.ArgumentList` without shell interpolation to prevent command injection when invoking `yt-dlp`, `ffmpeg`, and `ffprobe`.
- Redacts TMDB API keys (`api_key=...` and literal key values) and sanitizes control/newline characters in logs and exceptions.
- Restricts REST API endpoints to elevated administrators (`Policies.RequiresElevation`).

### Verification

- Enforces `TreatWarningsAsErrors`, `AnalysisMode=AllEnabledByDefault`, StyleCop, SerilogAnalyzer, and `VerifyPluginGuid` at build time.
- Verified with the `Jellyfin.Plugin.LocalTrailers.Tests` xUnit suite covering configuration serialization, TMDB discovery and retry handling, process execution, download/conversion services, atomic placement, state store, debug log writer, pipeline orchestration, scheduled/post-scan tasks, REST controller, and a live `ffmpeg` lavfi smoke test.
