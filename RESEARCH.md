# Research notes

## Trailers4Jellyfin (robadieNZ) — key lessons
- Goal: store trailers so Jellyfin's **Cinema Mode** can play them as pre-roll.
- Detection: Jellyfin recognizes trailers in a **`trailers/` subfolder** next to the movie automatically ("Local Trailer"). This is the recommended notation in that project.
- Two download options: built-in YoutubeExplode (max 720p, no dependencies) or yt-dlp (1080p+, requires yt-dlp + ffmpeg).
- **Movies only** (no series/seasons). Daily scheduled task + manual run.
- Settings: TMDB API key, download folder, max trailers per movie, quality, skip existing, yt-dlp path.
- Target Jellyfin: **10.11+**. License: MIT. 6 open issues, 2 PRs (small but active project).
- Note: after task completes, trigger a Library Scan so Jellyfin indexes new trailer files.

## Jellyfin plugin technical (from docs)
- Plugin = .NET class library; `BasePlugin<PluginConfiguration>` + unique GUID.
- `IHasWebPages` → dashboard config page (HTML/JS). Dashboard-only; plugins cannot change client UI.
- `IScheduledTask` → task in Dashboard → Scheduled Tasks (manual + periodic).
- `ILibraryPostScanTask` → runs after every (re)scan of a library.
- Plugin repository: JSON manifest + GitHub releases; can be own catalog or official (repo.jellyfin.org).
- Plugin data folder available via `DataFolderPath` (for state file/temp).
- Jellyfin 12.0 (2026-09): .NET 10, plugins must be retargeted/rebuilt; targetAbi is a *minimum* server version.
- 10.11: EF Core migration done; 12.x: several plugin interfaces changed. Pin stable 12.0.0 NuGet (rc-built binaries still load; AssemblyVersion is 12.0.0 for both).

## Trailer consumption (verified 2026-12)
- Jellyfin indexes `trailers/` files as Local Trailer items (`ExtraType=Trailer`, `LocalTrailerCount`, API `/Items/{id}/LocalTrailers`).
- Native **Trailer button** on the item detail page in official clients (web, Android TV, Swiftfin). No plugin needed.
- Multiple local trailers: button plays the first, rest via "Next" (open Jellyfin feature request, Dec 2024). Local trailers are NOT shown in the "Special Features" section.
- Cinema Mode: core has a per-user Playback toggle only; playback logic lives in a community plugin (CherryFloors jellyfin-plugin-cinemamode, MIT). Intros plugin archived Nov 2025. Pre-roll libraries must be Movies-type.
- Hover trailer previews on list cards = community plugins (HoverTrailer, Jellyfin Media Preview), web clients only. Out of scope for us.

## Impact on our plan
1. **Notation choice revised:** only `trailers/Trailer.mkv` is auto-detected by Jellyfin → decided: that notation only.
2. **Consumption:** native Trailer button (primary, no plugin) + optional Cinema Mode plugin pre-roll → file location + indexing matter.
3. **Series/seasons:** Trailers4Jellyfin doesn't do this; TMDB has videos per episode → decided: episode-1 trailer per season.
4. **Language preference:** Trailers4Jellyfin lacks this → our differentiator.
5. **Transcode profile:** Trailers4Jellyfin only downloads; we convert (HEVC+EAC3) → extra value, but ffmpeg complexity + EAC3 experimental.
