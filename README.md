# Local Trailers

<p align="center"><img src="assets/logo.png" alt="Local Trailers logo" width="480"></p>

Jellyfin 12.x plugin that discovers, downloads, and converts trailers for movies, series, and seasons via TMDB, `yt-dlp`, and `ffmpeg`, storing them as Jellyfin local trailers in a `trailers/` folder next to your media.

## Features

- **Movies, series, and seasons**: Discovers YouTube trailers via TMDB (`/movie/{id}/videos`, `/tv/{id}/videos`, and `/tv/{id}/season/{n}/episode/1/videos` for seasons).
- **Language and type ranking**: Ranks candidates by your preferred languages (defaults to `nl, en` when empty), falling back to English (`en`) and then the first available language, preferring `Trailer` over `Teaser`.
- **Flexible transcoding**: Supports `HevcEac3` (default), `HevcAc3`, and `Copy` profiles, copies compatible `eac3`/`ac3` audio streams via `ffprobe`, and supports `NVENC`, `QSV`, and `VAAPI` hardware acceleration with automatic fallback to software (`libx265`) and `AC3`.
- **Atomic placement**: Downloads to a temporary buffer and atomically places outputs at `<mediafolder>/trailers/trailer.mkv` (and `trailer2.mkv`, `trailer3.mkv`, … when `MaxTrailersPerItem > 1`).
- **Multiple triggers**: Runs automatically on library post-scan, on a daily scheduled task (`03:00`), or on demand via the admin REST API.
- **Rename-safe state tracking**: Tracks `Done`, `Failed`, and `SkippedNoTrailer` states in `DataFolderPath/trailer-state.json` keyed by library ID, media kind, TMDB ID, and season number, with automatic retry up to 3 attempts.
- **Quiet logging & diagnostics**: Concise normal logging, optional `DebugMode` (daily UTC logs in `DataFolderPath/logs/` with API key redaction and failed buffer retention), and a **Recent Errors** panel in the dashboard with per-item retry.

## Requirements

- **Jellyfin 12.x** (`targetAbi: 12.0.0.0`, `.NET 10`)
- **`yt-dlp`** and **`ffmpeg`** (plus **`ffprobe`** for audio stream probing) on the Jellyfin host `PATH` or configured in plugin settings
- **TMDB v3 API key**

## Installation

### Plugin Repository (Recommended)

1. In Jellyfin, open **Dashboard -> Plugins -> Repositories** and add a new repository:
   ```text
   https://github.com/adrighem/jellyfin-localtrailers/releases/latest/download/manifest.json
   ```
2. Open **Dashboard -> Plugins -> Catalog**, find **Local Trailers**, and click **Install**.
3. Restart Jellyfin.

### Manual Installation

1. Download the release `.zip` from [GitHub Releases](https://github.com/adrighem/jellyfin-localtrailers/releases).
2. Extract all files (`Jellyfin.Plugin.LocalTrailers.dll`, `meta.json`, `logo.png`) into `<jellyfin-config>/plugins/LocalTrailers/`.
3. Restart Jellyfin.

## Configuration & REST API

Configure the plugin under **Dashboard -> Plugins -> Local Trailers**:

- **TMDB API Key**: Your TMDB v3 API key.
- **Preferred Languages**: Comma-separated ISO 639-1 codes (leave empty for built-in `nl, en` default).
- **Max Trailers Per Item**: Maximum number of local trailers per movie, series, or season (default `1`).
- **Transcode Profile**: `HevcEac3`, `HevcAc3`, or `Copy`.
- **Hardware Acceleration**: `None` (CPU `libx265`), `Nvenc`, `Qsv`, or `Vaapi`.
- **Enabled Libraries**: Select specific movie/series libraries (leave empty to process all).
- **Tool Paths & Cookies**: Optional custom paths for `yt-dlp` and `ffmpeg`, plus an optional `yt-dlp` cookies file for age- or geo-restricted trailers.
- **Auto-Refresh Library & Debug Mode**: Toggle post-download item refresh and verbose debug logging.

### Admin REST API

All endpoints require Jellyfin administrator elevation:

- `POST /LocalTrailers/Process/{itemId}?force=true` (`force` optional, default `false`): Process a single movie, series, or season.
- `POST /LocalTrailers/ProcessLibrary/{libraryId}?force=true` (`force` optional, default `false`): Process all eligible items in a library.
- `GET /LocalTrailers/Errors?limit=20` (`limit` optional, default `20`, clamped `1..100`): Retrieve recent failed items for diagnostics or retry.

## Consumption

- **Native Trailer button**: Once Jellyfin indexes files in `trailers/`, official clients (Web, Android TV, Swiftfin) display the native **Trailer** button on the item detail page.
- **Cinema Mode (optional)**: Third-party Cinema Mode pre-roll plugins can also use local trailers stored in `trailers/`.

## Build & Test

Requires the **.NET 10 SDK**:

```bash
dotnet build -c Release
dotnet test -c Release
```

The build enforces `TreatWarningsAsErrors`, `AnalysisMode=AllEnabledByDefault`, StyleCop/analyzers, and the `VerifyPluginGuid` target (ensuring `build.yaml`, `Plugin.cs`, and `configPage.html` share the same plugin GUID).

### Plugin logo

`assets/logo.svg` is the source, `assets/logo.png` (1920x1080, 16:9 like the official Jellyfin plugin images) is what ships. The release workflow uploads it as `logo.png` and `build.yaml` `imageUrl` points the repository manifest at it, so Jellyfin shows it in the catalog and on the installed plugin card. The release zip also carries `logo.png` plus a generated `meta.json` (`imagePath`), so manual installs show the logo too.

Re-export after editing the SVG:

```bash
inkscape assets/logo.svg -o assets/logo.png -w 1920 -h 1080 \
  --export-png-color-mode=RGB_8 --export-png-use-dithering=false
optipng -o2 assets/logo.png
```

Jellyfin keeps an already downloaded image with the same file name, so a redesigned logo needs a new file name in `imageUrl` (the bundled image and `meta.json` `imagePath` take the same name).

## Troubleshooting

- **`yt-dlp` or `ffmpeg` not found**: Ensure both binaries are installed on the Jellyfin host `PATH` or set explicit paths in plugin settings.
- **Age- or geo-restricted YouTube downloads**: Provide a Netscape-format cookies file in **yt-dlp Cookies File** and keep `yt-dlp` up to date.
- **EAC3 or hardware acceleration errors**: The plugin automatically falls back from `HevcEac3` to `HevcAc3` and from hardware encoders to CPU `libx265` with a warning log.
- **Inspecting failures**: Enable **Debug Mode** to write daily logs to `DataFolderPath/logs/debug-<date>.log` and check the **Recent Errors** section in the plugin settings page.

## Uninstall

Uninstalling **Local Trailers** removes only the plugin and its configuration/state. Downloaded trailer files inside `trailers/` remain untouched in your media folders.

## Disclaimer

This plugin is intended for personal, non-commercial use in accordance with applicable local laws and third-party terms of service. Do not redistribute downloaded content.

## License

GPL-3.0 (see [LICENSE](LICENSE)).
