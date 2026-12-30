# Tech Stack

## Languages
- C# (primary; `net10.0`, nullable enabled, `TreatWarningsAsErrors`, all analyzers enabled)
- HTML/JavaScript (dashboard configuration page `Configuration/configPage.html`, embedded resource)
- Python 3 (release manifest generation, `scripts/generate-manifest.py`)
- Bash (CI/E2E harness, `scripts/ci-jellyfin-e2e.sh`)

## Frameworks and Libraries
- Backend: Jellyfin 12.x plugin API — `Jellyfin.Controller` and `Jellyfin.Model` NuGet packages pinned to stable **12.0.0** (`ExcludeAssets=runtime`; host provides the assemblies)
- External tools (not bundled, invoked as processes): `yt-dlp` (download), `ffmpeg`/`ffprobe` (transcode/probe)
- Analyzers: StyleCop.Analyzers, SerilogAnalyzer, SmartAnalyzers.MultithreadingAnalyzer

## Data Stores
- Jellyfin plugin configuration XML (settings persistence via `IPluginConfiguration`)
- `DataFolderPath/trailer-state.json` (per-item run state, rename-safe keys)
- `DataFolderPath/logs/` (daily UTC debug logs with API key redaction)

## Tooling
- Build: `dotnet build Jellyfin.Plugin.LocalTrailers/Jellyfin.Plugin.LocalTrailers.csproj -c Release`
- Tests: xUnit (`Jellyfin.Plugin.LocalTrailers.Tests`), `dotnet test ... -c Release`
- CI: GitHub Actions (`.github/workflows/ci.yml`) — build + unit tests + E2E against `jellyfin/jellyfin:12` container; release workflow builds manifest + zip with 4-part versions
- GUID consistency enforced by the `VerifyPluginGuid` MSBuild target (build.yaml / Plugin.cs / configPage.html must match)

## Constraints and Decisions
- Jellyfin 12.x minimum; `targetAbi: 12.0.0.0`; no support for older ABIs.
- Plugin GUID `e7823ea9-08bc-42ef-9eb4-558469c66827` is the catalog identity; build.yaml is the source of truth.
- GPL-3.0 license.
- Manifest/plugin versions must be four-part (`0.9.0.0` style) so the dashboard plugin image URL resolves.
- No Docker/Jellyfin on the dev host; server-level verification runs in GitHub Actions E2E only.
- TMDB v3 API key supplied by the user at configure time (no key shipped in the repo).