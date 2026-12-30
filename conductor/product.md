# Initial Concept

Local Trailers is a Jellyfin 12.x plugin that automatically discovers, downloads, and converts YouTube trailers for movies, series, and seasons, storing them as native Jellyfin local trailers next to the media. It removes the manual work of finding trailer files, converting them to Jellyfin-friendly codecs, and placing them where Jellyfin indexes them.

# Product Overview

## Target Users
- Jellyfin server administrators who want local trailers for their movie/TV libraries without manual downloading and conversion.
- Self-hosted media enthusiasts in regions with limited trailer availability (default preferred languages `nl, en`).

## Goals
- Discover trailers via TMDB for movies (`/movie/{id}/videos`), series (`/tv/{id}/videos`), and seasons (`/tv/{id}/season/{n}/episode/1/videos`).
- Download via `yt-dlp` and convert via `ffmpeg` with flexible transcoding profiles (`HevcEac3`, `HevcAc3`, `Copy`) and hardware acceleration (`None`/`NVENC`/`QSV`/`VAAPI`) with software fallback.
- Place outputs atomically in `<mediafolder>/trailers/` so Jellyfin indexes them as local trailers.
- Run automatically (post-scan, daily scheduled task) or on demand via admin REST API.
- Track per-item state (`Done`, `Failed`, `SkippedNoTrailer`) with retry, and surface failures via a dashboard Recent Errors panel.

## Key Features
- TMDB-based trailer discovery with language and type ranking (`Trailer` over `Teaser`).
- Transcode profiles with `ffprobe` stream copying for compatible `eac3`/`ac3` audio.
- Hardware acceleration with automatic fallback to software (`libx265`, `AC3`).
- Atomic placement of trailer files (`trailer.mkv`, `trailer2.mkv`, …).
- Rename-safe state store (`DataFolderPath/trailer-state.json`) keyed by library ID, media kind, TMDB ID, season number.
- Dashboard configuration page, debug logging with API key redaction, Recent Errors panel with per-item retry.
- Admin REST API: process single item, process library, list recent errors.

## Non-Goals
- Streaming or serving trailers from external services (no runtime streaming; files are local).
- Subtitle or extra content beyond trailers.
- Supporting Jellyfin versions below 12.x.
- Bundling `yt-dlp`/`ffmpeg` binaries (they must be present on the host or configured in settings).

## Success Metrics
- Trailers appear in the Jellyfin UI under an item's local trailers after a run (verified by E2E CI against a real Jellyfin 12 container).
- Runs complete without manual intervention; failures are visible in the Recent Errors panel and retryable.
- Plugin installs cleanly from the official catalog repository URL and the dashboard plugin image resolves.