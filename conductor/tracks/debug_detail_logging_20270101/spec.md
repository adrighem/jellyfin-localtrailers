# Spec: Debug option enabled shows no detailed info in the log (issue #7)

## Problem

With the plugin's **Debug Mode** enabled, the user expects per-step detail in the Jellyfin
server log:

- Query TMDB (which endpoint/parameters)
- Download the trailer (which yt-dlp command line)
- Convert using ffmpeg (which ffmpeg command line)

Current behavior: the DebugMode-gated detail lines in `TrailerDiscoveryService` and
`TrailerDownloadService` are logged at **Debug** level, which Jellyfin drops at its default
Information log level — so nothing appears in the server log. The ffmpeg command line is not
logged at all.

## Root cause

`TrailerDiscoveryService.DiscoverAsync` and `TrailerDownloadService.DownloadAsync` gate detail
lines on `config.DebugMode` but call `ILogger.LogDebug`. Jellyfin's default minimum log level is
Information, so these lines never surface. `TrailerConvertService.RunSingleFfmpegAttemptAsync`
builds the ffmpeg argument list but never logs it.

## Design

Keep the existing `config.DebugMode` gate; raise the detail lines to **Information** so they
appear in the stock Jellyfin log:

1. `TrailerDiscoveryService`: the two DebugMode-gated lines (TMDB endpoint discovery; returned/
   selected counts) → `LogInformation`.
2. `TrailerDownloadService`: the two DebugMode-gated lines (yt-dlp executable + arguments;
   completion summary with stdout/stderr tails) → `LogInformation`.
3. `TrailerConvertService`: add a DebugMode-gated `LogInformation` line in
   `RunSingleFfmpegAttemptAsync` logging the ffmpeg executable + argument list (mirrors the
   yt-dlp line).

Secret safety: TMDB lines only reference `endpointPath` (the API key stays in the outbound URI,
per the existing comment in `DiscoverAsync`); yt-dlp/ffmpeg argument lists contain no secrets
(YouTube URLs, local paths, codec flags).

Out of scope: the plugin debug log file (`DebugLogWriter`) and the ungated per-item Debug lines
in `TrailerPipeline` (skip reasons) stay as they are.

## Acceptance criteria

- With `DebugMode = true`, running the pipeline logs at Information level: the TMDB endpoint
  being queried, the yt-dlp command line, and the ffmpeg command line.
- With `DebugMode = false`, none of these lines are logged (no new noise).
- Existing tests stay green; full suite passes; Release build has 0 warnings.