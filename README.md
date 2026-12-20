# Local Trailers

Jellyfin plugin that finds, downloads and converts trailers (movies, series, seasons) via TMDB + yt-dlp, and stores them as Jellyfin local trailers (`trailers/` folder next to the media).

Trailers become Jellyfin "Local Trailers": playable via the native Trailer button on the item page, and usable as pre-roll by Cinema Mode plugins.

**Status:** Phase 2 complete (plugin scaffold, configuration model, dashboard settings page, and configuration unit tests). Phase 3 (TMDB trailer discovery) is next. See [PLAN.md](PLAN.md) and [RESEARCH.md](RESEARCH.md).

## Prerequisites

- **Jellyfin 12.x** (`targetAbi: 12.0.0.0`, `.NET 10`)
- **.NET 10 SDK** (for building from source)
- **`yt-dlp`** and **`ffmpeg`** on the Jellyfin host (configured via `PATH` or plugin settings)
- **TMDB v3 API key**

## Build & Test

```bash
dotnet build -c Release
dotnet test -c Release
```

The build enforces `TreatWarningsAsErrors`, StyleCop/analyzers, and the `VerifyPluginGuid` target (verifying `build.yaml`, `Plugin.cs`, and `configPage.html` share the same plugin GUID).

License: GPL-3.0 (see [LICENSE](LICENSE)).
