# Project Plan — Local Trailers (Jellyfin trailer plugin)

**Project:** Jellyfin plugin that automatically finds, downloads and converts trailers for movies, series and seasons.
**Date:** 2026-12-18
**Status:** v0.9 released (tag `v0.9`, 2026-12-27); CI green; local live E2E on Jellyfin 12.4 passed 2026-12-27.
**Language:** all code, comments, UI strings, commits and repo documentation in **English**.

---

## 1. Locked decisions

| # | Topic | Decision |
|---|---|---|
| 1 | Target | **Jellyfin 12.x minimum** (current stable: 12.4, .NET 10, targetAbi `12.0.0.0`, TFM `net10.0`) |
| 2 | File notation | **`trailers/` folder**, filenames `trailer.mkv`, `trailer2.mkv`, `trailer3.mkv`, … — Jellyfin detects anything in `trailers/` as Local Trailer (directory rule), and the names also satisfy Jellyfin's filename rule (exact `trailer` after trimming trailing digits). Renamed 2026-12-27 from `Trailer.mkv`/`Trailer (n).mkv`; pre-rename, so no migration needed — installs with old-named files keep them indexed (directory rule), but the pipeline re-downloads to the new names; delete stale `Trailer*.mkv` files or re-run with `force=true` |
| 3 | End goal | **Local files** in `trailers/` → Jellyfin indexes as Local Trailer → native **Trailer button** on item detail page (web/Android TV/Swiftfin) + optional Cinema Mode plugin pre-roll |
| 4 | Season trailers | **Per season: trailer of episode 1** of that season (TMDB: `/tv/{id}/season/{n}/episode/1/videos`) |
| 5 | Language fallback | Order: preferred language → **English** → first available |
| 6 | Downloader | **yt-dlp only** (no YoutubeExplode fallback); yt-dlp + ffmpeg are host requirements |
| 7 | Download quality | **Best available** (yt-dlp `bv*+ba/b`, merge to mkv) |
| 8 | Transcode | **Presets**: `HEVC+EAC3` (default, `-strict experimental`), `HEVC+AC3` (safe), `Copy/Remux` (stream copy). Audio copy when source is already compatible |
| 9 | HW transcode | **Configurable, default software** (libx265); options NVENC/QSV/VAAPI |
| 10 | On-demand | **Scheduled task** (manual run + "all missing") + **REST API** (per item / per library, force flag) |
| 11 | License | **GPL-3.0** |
| 12 | Library scope | **Selectable** (list in config), default all movie/series libraries |
| 13 | Trailers per item | **Default 1 per item, configurable** (max per movie/series/season; multiple = `trailer.mkv`, `trailer2.mkv`, …; native button plays first, rest via Next) |
| 14 | Type fallback | **Trailer → Teaser** (no Clips/Featurettes) |
| 15 | Auto-refresh | **Configurable** (default on): plugin triggers library/item refresh after download |
| 16 | TMDB API key | User **already has one**; goes in plugin config field |
| 17 | Name | **Local Trailers** (repo `adrighem/jellyfin-localtrailers`, assembly `Jellyfin.Plugin.LocalTrailers`, generate unique GUID). Renamed 2026-12-19 from "JellyTrailer": collision with existing `fl4pj4ck/JellyTrailers` (same niche, near-identical name); "Local Trailers" matches Jellyfin's own terminology and the official "Local Intros" plugin pattern |
| 18 | Test environment | **No local Docker / no local Jellyfin server** (dev host = nspawn container `henk`). Server-side tests run in **GitHub Actions CI**: Jellyfin 12.x container on runner + fixture library + stubbed downloader. Live yt-dlp/TMDB checks from dev machine (residential IP). TV-client notation check later on real server. Toolchain (dev): .NET 10/11 SDK via brew/Microsoft; `yt-dlp` via Debian `apt` (standalone `/usr/local/bin/yt-dlp` deferred) |

---

## 2. Goal & scope

A Jellyfin 12.x plugin that:

1. Finds the matching trailer for every movie, series and season via TMDB (TMDB ID from Jellyfin metadata).
2. Downloads it with yt-dlp (best quality) and stores it as `<mediafolder>/trailers/trailer.mkv` (`trailer2.mkv`, … when more than one).
3. Converts it to a chosen profile (default HEVC+EAC3) via ffmpeg.
4. Triggers on: new content / library scan (`ILibraryPostScanTask`), scheduled task, and on-demand (REST API).
5. Avoids duplicate downloads (target-exists check + state store).
6. Logs quietly; debug mode for troubleshooting.

**Consumption:** Jellyfin indexes `trailers/` files as Local Trailer; official clients (web, Android TV, Swiftfin) show a native Trailer button on the item detail page — no plugin needed. Cinema Mode pre-roll = separate community plugin (CherryFloors); Local Trailers stays file-placement only.

**Out of scope for v1:**
- Metadata scrapers other than TMDB (design for extensibility, but TMDB first).
- Pushing trailers as Jellyfin "extras" via API (file detection suffices).
- UI buttons on item pages (plugins cannot change client UI; dashboard only). The native Trailer button on the item detail page already exists; hover trailer previews on list cards are separate community plugins (HoverTrailer, Media Preview) — out of scope.
- Video types other than Trailer/Teaser.

---

## 3. Architecture

```
Jellyfin.Plugin.LocalTrailers/
├── Plugin.cs                    # BasePlugin<PluginConfiguration>, unique GUID
├── Configuration/               # template convention; embedded-resource name must match GetPages()
│   ├── PluginConfiguration.cs   # all settings (see Phase 2)
│   └── configPage.html          # dashboard config UI (IHasWebPages)
├── Services/
│   ├── TrailerDiscoveryService  # TMDB: fetch videos, filter, sort (language + type)
│   ├── TrailerDownloadService  # yt-dlp process runner → temp/buffer folder
│   ├── TrailerConvertService   # ffmpeg process runner → profile/presets
│   └── TrailerPipeline         # orchestration: discover→download→convert→place→mark
├── Tasks/
│   ├── TrailerLibraryPostScan  # ILibraryPostScanTask (new content + scans)
│   └── TrailerScheduledTask   # IScheduledTask (daily + manual "run all missing")
├── Api/
│   └── TrailerApiController    # REST: POST process/{itemId}, process-library/{libraryId}, force
└── State/
    └── TrailerStateStore       # status JSON in DataFolderPath: done/failed/skipped/attempts
```

**External dependencies (host):** `yt-dlp`, `ffmpeg` (in PATH or configured path). TMDB v3 API key (config).

**Data flow per item:**
```
Item (movie/series/season)
  → read ProviderIds["Tmdb"] (missing? → skip + log)
  → TMDB videos: movie /movie/{id}/videos · series /tv/{id}/videos · season /tv/{id}/season/{n}/episode/1/videos
  → filter type (Trailer→Teaser) + language order (preferred → en → first)
  → YouTube ID → yt-dlp download (best quality, temp/buffer)
  → ffmpeg convert per profile (temp output)
  → atomically move to <mediafolder>/trailers/trailer.mkv (trailer2.mkv, …)
  → update state store
  → (configurable) trigger library refresh
```

---

## 4. Phases

### Phase 0 — Preparation (environment)
- Dev host = nspawn container on `henk`: **no Docker, no local Jellyfin server**. All server-side testing runs in GitHub Actions CI (GitHub-hosted runners are VMs with Docker available).
- [ ] `.NET 10 SDK` on dev machine (build + unit tests only) — install as root via Microsoft `dotnet-install.sh` (no apt package on Debian sid) to `/usr/share/dotnet` + symlink `/usr/local/bin/dotnet`.
  - Note (2026-12-19): brew dotnet SDK 11.0.101 on dev host builds net10.0 fine (targeting packs restored via NuGet). No .NET 10 runtime present: running net10.0 binaries locally needs RollForward or the 10.0 runtime; CI Jellyfin 12.x container ships .NET 10, so runtime install only needed for local run-tests.
- [x] `yt-dlp` on dev machine for manual live download checks (residential IP; ffmpeg already present) — done 2026-12-19 via apt (Debian unstable `yt-dlp 2026.12.12-1`, upgraded from 2026.10.26-1). Standalone-binary route (`/usr/local/bin/yt-dlp`, self-update via `yt-dlp -U`) deferred: apt package lags upstream, upgrade via apt when YouTube breaks.
- [x] EAC3 encoder check on the **deployment target** Jellyfin host — done 2026-12-27 on host `dekstop` (`ffmpeg -encoders` shows `eac3` + `libx265`), and proven in the live E2E run (HevcEac3 profile produced valid EAC3 output on this host).
- [x] TMDB v3 API key ready (user already has one) — configured on local Jellyfin 12.4 host 2026-12-27; live `/movie/{id}/videos` response shape verified against the parser fields (`results[].key/site/type/iso_639_1/official/published_at`).
- [x] Generate unique plugin GUID (`guid -v` / online generator), **never reuse** — generated 2026-12-19: `e7823ea9-08bc-42ef-9eb4-558469c66827` (kernel: `/proc/sys/kernel/random/uuid`). Use this exact GUID in `Plugin.cs` and `manifest.json`.
- [x] Trailer notation verified via CI E2E job (Phase 9, 2026-12-25): green run on Jellyfin 12.4.0 (`jellyfin/jellyfin:12`) with 2 movies + 2 seasons — `trailers/Trailer.mkv` indexed, local trailers exposed via API (`/Items/{id}/LocalTrailers` for movies and seasons; the legacy `/Users/{userId}/Items/{itemId}/LocalTrailers` route delegates to the same handler, item-type agnostic), `Season X/trailers/` detection confirmed (`Season 1 local trailers count: 1`). Root cause of earlier E2E failures: fixture names "Sample …" hit Jellyfin 12.4 `MovieResolver.IsIgnoredRegex` (`\bsample\b` → `IsInMixedFolder=true`, extras indexing disabled); fixtures renamed "Showcase …". Native Trailer button on a real TV client + Cinema Mode (CherryFloors) behavior: still to verify on the user's real server (not testable headless in CI).
- **Acceptance:** SDK builds a hello-world plugin; TMDB key works (`curl` TMDB videos endpoint); GUID generated.

### Phase 1 — Plugin scaffold
- [x] Clone `jellyfin/jellyfin-plugin-template`; project `Jellyfin.Plugin.LocalTrailers` (done 2026-12-19; template is net9.0/10.11.5 — retargeted directly to net10.0 + Jellyfin 12.0.0).
- [x] csproj: `net10.0`, Jellyfin NuGet references pinned to stable **12.0.0** (Jellyfin.Controller/Jellyfin.Model; no rc pins); `build.yaml` (targetAbi `12.0.0.0`, category General, owner `adrighem`); `manifest.json` not kept in repo — generated by jvb from `build.yaml` at publish (Phase 9).
- [x] `Plugin.cs` (BasePlugin, GUID `e7823ea9-08bc-42ef-9eb4-558469c66827`, Name "Local Trailers"), `PluginConfiguration.cs` (empty, fields in Phase 2), empty configPage under `Configuration/` (template convention).
- [x] Verify 12.x plugin interfaces against Jellyfin **12.0.0 packages** via reflection (2026-12-19): `IHasWebPages` + `PluginPageInfo` (MediaBrowser.Model.Plugins), `IScheduledTask` (MediaBrowser.Model.Tasks, `ExecuteAsync(IProgress<double>, CancellationToken)` + `GetDefaultTriggers()`), `ILibraryPostScanTask` (MediaBrowser.Controller.Library, `Run(IProgress<double>, CancellationToken)`), `BasePlugin.DataFolderPath` (Jellyfin.Common, transitive via Jellyfin.Controller).
- [x] Name collision check done (2026-12-19): `fl4pj4ck/JellyTrailers` exists (same niche, near-identical name) → renamed to **Local Trailers**; no collision found for that name (Jellyfin org search: 0 results; official "Local Intros" plugin sets the naming pattern).
- [x] Build locally: Release, 0 warnings/errors, strict analyzers (StyleCop + AllEnabledByDefault + TreatWarningsAsErrors). Build SDK: brew dotnet 11.0.101 targeting net10.0 (targeting packs restored via NuGet).
- [x] Load into CI test Jellyfin container (harness from Phase 9): verified in CI E2E (Jellyfin 12.4.0, green run 51996093510) — plugin loads, pipeline runs end-to-end, no errors in log.
- **Acceptance:** plugin loads, appears in Dashboard → Plugins, no errors in log — verified in Phase 9 CI.

### Phase 2 — Configuration & dashboard UI
- [x] `PluginConfiguration` fields:
  - `TmdbApiKey` (string)
  - `PreferredLanguages` (ordered list; **empty list = built-in default `nl, en`, applied at consumption time** — do NOT pre-fill defaults in the initializer: XmlSerializer appends deserialized items to pre-populated lists, duplicating entries on every load. Same empty-list semantics as `EnabledLibraries`.)
  - `MaxTrailersPerItem` (int, default 1)
  - `TranscodeProfile` (enum: `HevcEac3` default, `HevcAc3`, `Copy`)
  - `HardwareAcceleration` (enum: `None` default, `Nvenc`, `Qsv`, `Vaapi`)
  - `AutoRefreshLibrary` (bool, default true)
  - `EnabledLibraries` (list of library GUIDs; empty = all)
  - `YtDlpPath`, `FfmpegPath` (default: PATH)
  - `YtDlpCookiesFile` (optional → `--cookies`; age/geo-restricted trailers)
  - `DebugMode` (bool, default false)
  - `MaxConcurrency` (int, default 1)
- [x] `configPage.html`: form with validation (language codes, paths, profile choices), TMDB key warning; save = refetch → mutate → POST (preserves unknown fields); scoped CSS inside page div, `pageshow` wiring. Architect review 2026-12-19 (verdict: ship-with-fixes, all applied): library-load failure no longer wipes `EnabledLibraries` on save; unknown enum values round-trip as disabled option instead of silent reset; a11y (`role="alert"` errors, `role="group"` libraries); `VALIDATORS` dedup; redundant `return false` removed.
- [x] Phase 2 hardening & unit tests (2026-12-20): load generation guard + disabled Save until load/during submit (prevents partial-load overwrite), `hideLoadingMsg()` on save error, zero-library detection preserves existing `EnabledLibraries` selection, stale unknown enum option cleanup, `aria-invalid`/`aria-describedby`/`role="status"`/`<h2>` headings/`:focus-visible` a11y fixes; server-side `Normalize()` + `UpdateConfiguration` override + clamping/null-safe setters on `PluginConfiguration`; hardened `VerifyPluginGuid` (file existence + strict UUID regex); xUnit test suite (`Jellyfin.Plugin.LocalTrailers.Tests`) covering XML/JSON round-trip, `xsi:nil` lists, clamping, normalization, and `Plugin.GetPages()`/`UpdateConfiguration()`.
- [x] Live server config save/load verified 2026-12-27 on local Jellyfin 12.4 host: dashboard save persisted (TMDB key, defaults `HevcEac3`/HW None/AutoRefresh on/EnabledLibraries empty/MaxConcurrency 1) and was picked up by the plugin on the next run. Note: manual plugin install requires dll + `manifest.json` in the plugin folder (missing manifest only causes a cosmetic dashboard error; save itself still works).
- **Acceptance:** all settings persist; changes take effect immediately in pipeline — verified in Phase 9 CI.
- **Known edge (pre-existing; address in Phase 3+):** library scan finding zero movie/TV views leaves the picker empty; saving then writes `EnabledLibraries = []`, which under "empty = all" silently widens any prior specific selection to all libraries. When Phase 3 consumes the list, distinguish "no libraries found" from "all".

### Phase 3 — Trailer discovery (TMDB)
- [x] `TrailerDiscoveryService` (2026-12-20):
  - Movies: `GET /movie/{tmdbId}/videos`; Series: `GET /tv/{tmdbId}/videos`; Seasons: `GET /tv/{seriesId}/season/{n}/episode/1/videos` (TMDB id lookup from `item.ProviderIds` wired in Phase 6 pipeline).
  - Filter: YouTube only, valid key, `Trailer` / `Teaser` only (no Clip/Featurette).
  - Rank: language tier (`PreferredLanguages` -> `"en"` -> other available), then `Trailer` -> `Teaser`, then official/published date.
  - Output: `TrailerCandidate` (YouTube `key`, `name`, `language`, `type`, `site`, `official`, `publishedAt`).
  - Season ep-1 videos empty (`404` / empty results): returns empty list cleanly; no series fallback (keeps decision 4 semantics).
- [x] Rate-limit & network resilience: `429`/`503` Retry-After + exponential backoff (`1s`, `2s`, `4s`), transport error retries, sanitized logs/exceptions (never leak `api_key`).
- [x] Unit tests (`PluginConfigurationSnapshotTests`, `TrailerDiscoveryServiceTests`): language/type ranking, endpoints, missing key/invalid IDs, 404, 401/403, 429/503 retries, sanitized network exception, DI registration.
- **Acceptance:** correct YouTube ID delivered for known movie/series/season per language preference; no trailer → clean skip.

### Phase 4 — Download (yt-dlp)
- [x] `ProcessRunner` + `TrailerDownloadService` (2026-12-20): `ProcessStartInfo.ArgumentList` (no shell injection), bounded concurrent stdout/stderr pipe drain (`MaxCapturedOutputChars`, linked token cancellation prevents descendant-pipe hangs), `yt-dlp --no-playlist --newline [--quiet] -f bv*+ba/b --merge-output-format mkv [--cookies ...] -o <temp>/<prefix>.%(ext)s -- <url>`, 10m timeout + CancellationToken.
- [x] Download to caller-provided **temp/buffer folder** using unique per-attempt prefix; container-extension allowlist ignores `.part`/`.ytdl`/`.info.json`.
- [x] yt-dlp missing -> `ExternalToolException` (`IsMissingExecutable = true`), partial/empty outputs cleaned up.
- [x] Live YouTube download test from dev machine (residential IP) — done 2026-12-27: real download produced av1+opus merged to mkv; first attempt hit a transient YouTube 403 bot-check, retry succeeded **without** `--js-runtimes` (yt-dlp 2026.12.12 enables deno only by default; node is present on host but not passed). Live E2E on local Jellyfin 12.4 (2026-12-27) additionally downloaded 2 real trailers end-to-end with no JS-runtime issues. Open question (non-blocking): auto-add `--js-runtimes node` when node is on PATH as future-proofing for YouTube's EJS deprecation — candidate for 1.0.1. CI uses stubbed/fixture downloads (datacenter IPs get blocked/rate-limited by Google).
- **Acceptance:** trailer as mkv in buffer; missing binary gives usable error message.

### Phase 5 — Conversion (ffmpeg)
- [x] `TrailerConvertService` (2026-12-20) with profiles:
  - `HevcEac3` (default): `-c:v libx265 -preset medium -crf 20 -pix_fmt yuv420p -c:a eac3 -b:a 640k -strict experimental`
  - `HevcAc3` (safe): `-c:v libx265 -preset medium -crf 20 -pix_fmt yuv420p -c:a ac3 -b:a 640k`
  - `Copy`: `-map 0 -c copy` (remux to mkv; no quality loss, no re-encode)
  - Audio-copy sub-option: probes first audio stream via `ffprobe`; copies `eac3`/`ac3` directly when compatible (`ffprobe` failures ignored safely).
  - HW: `HardwareAcceleration` -> `hevc_nvenc`/`hevc_qsv`/`hevc_vaapi`; EAC3 encoder errors downgrade to `HevcAc3` preserving HW, and HW failures fall back to CPU (`libx265`) with warning log.
- [x] `TrailerPathHelper.AtomicPlaceFileAsync`: direct move in same directory or async stream to hidden sibling `.tmp` inside target directory + atomic overwrite `File.Move`, leaving zero `.tmp` leftovers.
- [x] Unit tests (`ProcessRunnerTests`, `TrailerDownloadServiceTests`, `TrailerConvertServiceTests`) + real `/usr/bin/ffmpeg` lavfi smoke test (`hevc` + `eac3` verified via `ffprobe`).
- [x] Buffer retention on error when `DebugMode=true` — implemented via Phase 7 `DebugLogWriter` retention on conversion failure (see Phase 7).
- **Acceptance:** output = valid MKV with HEVC video + EAC3 audio; playable in Jellyfin; Copy profile preserves source quality.

### Phase 6 — Orchestration, triggers & skip logic
- [x] `TrailerPipeline` (2026-12-20): discover -> download -> convert -> place -> state. Skips items with all target slots present (`!force`), caches `SkippedNoTrailer` keyed by language order, retries failed items up to 3 attempts, clamps `MaxConcurrency` and `MaxTrailersPerItem` (`>= 1`).
- [x] `TrailerStateStore`: versioned JSON (`schemaVersion: 1`) in `DataFolderPath/trailer-state.json`, atomic temp-write/move, `.corrupt` recovery, keyed by normalized `libraryId + mediaKind + tmdbId [+ season]` (survives path renames).
- [x] **Trigger 1:** `TrailerLibraryPostScanTask` (`ILibraryPostScanTask`) filters on `EnabledLibraries` and processes missing items.
- [x] **Trigger 2:** `TrailerScheduledTask` (`IScheduledTask`, daily 03:00 trigger) processes missing items with progress + summary.
- [x] **Trigger 3:** `TrailerApiController` (`[Authorize(Policy = Policies.RequiresElevation)]`):
  - `POST /LocalTrailers/Process/{itemId}` (`?force=true` optional)
  - `POST /LocalTrailers/ProcessLibrary/{libraryId}` (`?force=true` optional)
  - `GET /LocalTrailers/Errors` (`?limit=20`, clamped `[1, 100]`)
- [x] Shared global concurrency semaphore (`MaxConcurrency`) across concurrent pipeline invocations + per-item `_activeItems` deduplication + `ProcessAllAsync` re-entrancy guard.
- [x] Auto-refresh (`AutoRefreshLibrary`, default on): queues low-priority `IProviderManager.QueueRefresh` per item AFTER persisting `Done` state.
- [x] Season logic: `<series>/Season X/trailers/trailer.mkv` (fallback series folder when season path missing): verified in Phase 9 CI E2E on Jellyfin 12.4.0 — `Season 1/trailers/` indexed and exposed via API (`Season 1 local trailers count: 1`); mechanism confirmed in 12.4 source (`Season : Folder`, `BaseItem.ContainingFolderPath`, `FindExtras` picks up `Season X/trailers/`).
- **Acceptance:** unit tests verified (`TrailerPipelineTests`, `TrailerStateStoreTests`, `TasksAndApiTests`); live Jellyfin indexing verified in Phase 9 CI.

### Phase 7 — Logging & debug
- [x] Central structured `ILogger` per component (`Jellyfin.Plugin.LocalTrailers.*`).
- [x] **Normal (`DebugMode=false`):** concise Info summaries + Warning/Error diagnostics; no per-item scan spam.
- [x] **DebugMode=true:** `DebugLogWriter` writes daily UTC `DataFolderPath/logs/debug-<date>.log` with log-injection sanitization and secret redaction (`api_key=...` and literal TMDB key), plus debug buffer retention on conversion failure.
- [x] Recent errors section in `configPage.html` (`GET /LocalTrailers/Errors` + per-item Retry button calling `POST /LocalTrailers/Process/{itemId}?force=true`).
- [x] Failed items retried automatically on next run up to 3 attempts.
- **Acceptance:** unit tests verified (`DebugLogWriterTests`, `TrailerPipelineTests`, `configPage.html`).

### Phase 8 — Robustness & edge cases
- [x] Missing TMDB ID -> clean skip + log.
- [x] No trailer/teaser in configured languages -> cached `SkippedNoTrailer` (re-evaluated if preferred languages change).
- [x] User-placed `trailers/trailer.mkv` preserved unless `force=true`.
- [x] State key uses `libraryId + mediaKind + tmdbId [+ season]` (survives folder renames/moves).
- [x] CancellationToken propagated across discovery, download, convert, atomic move, and pipeline batch.
- [x] Multi-season series processed per season (ep-1 trailer per season).
- [x] Invalid TMDB key (`401`/`403`) -> aborts batch cleanly on first failure without per-item error spam, and fails scheduled/post-scan tasks (`TmdbAuthenticationException`).

### Phase 9 — Tests, packaging & publication
- [x] xUnit tests (124+ tests covering config round-trip, snapshot, TMDB discovery, process runner, yt-dlp download, ffmpeg convert + atomic move + real lavfi smoke test, state store, debug log writer, pipeline orchestration, tasks, and REST controller).
- [x] CI test job (every push/PR): unit tests on GitHub-hosted runner.
- [x] CI integration/E2E job: Jellyfin **12.4.0** container on runner (`JELLYFIN_IMAGE: jellyfin/jellyfin:12`) + fixture library (2 movies + 1 series with 2 seasons, each with `trailers/Trailer.mkv`) + plugin installed; downloader stubbed with local fixture videos (no live YouTube in CI); hard assertions with retry loop + second-refresh pass for trailer placement + API indexing (`/Items/{id}/LocalTrailers`) for movies and both seasons; failure dumps include layout-independent `library.db` lookup. Green on Jellyfin 12.4.0 including the hardened assertions (run 51999409590, commit `20b5d51`). E2E exercises `HevcEac3` profile; profile matrix covered by unit tests (`TrailerConvertServiceTests`).
- [x] **Live E2E on local Jellyfin 12.4 host** (2026-12-27, manual scheduled-task run, real TMDB + yt-dlp + ffmpeg): 6 movies processed → **2 downloaded** (HEVC+EAC3 mkv placed per-movie `trailers/Trailer.mkv`, indexed by Jellyfin as `Trailer` items, "Trailer will be refreshed" logged), **1 skipped** (trailer already present), **1 skipped** (`SkippedNoTrailer`: no qualifying TMDB candidate), **2 failed** (YouTube "blocked due to the claimed content by Mediatoon" — external content claim, not a plugin defect; plugin retried, logged, continued). Dutch TMDB titles resolved correctly (e.g. "Asterix en de Helden" = TMDB 9385 = *The Twelve Tasks of Asterix*). Note: library layout is per-movie folders; a flat loose-file library would collide on one shared `trailers/Trailer.mkv` (out of scope — Jellyfin docs recommend per-movie folders; CI fixtures use per-movie folders).
- [ ] **1.0.1 candidate (non-blocking):** permanent yt-dlp errors ("Video unavailable", claimed/blocked content) are retried up to 3× like transient errors — mark non-retryable to avoid wasted retries; optional `--js-runtimes node` auto-detection (see Phase 4 note).
- [ ] Optional nightly live smoke test (real TMDB + yt-dlp) via repo secrets — best-effort only (datacenter IP blocking).
- [x] GitHub Actions CI (adapt jellyfin/jellyfin-meta-plugins workflow: build + zip + release on tag; not blind copy, as it targets meta-plugins shared workflows; version stamped from release tag): `manifest.json` generated by jvb from `build.yaml` at publish (own catalog URL, GPLv3).
- [x] README.md (English): features, installation (repository URL + manual), dependencies, configuration, consumption (native Trailer button + optional Cinema Mode plugin), troubleshooting, FAQ, license, uninstall note (downloaded files stay in library).
- [x] CHANGELOG.md + release title naming the server line (e.g. "Local Trailers 0.9 - for Jellyfin 12.x"); also fill `build.yaml` `changelog:` placeholder (currently literal `changelog`).
- [ ] Optional later: submit to official Jellyfin plugin catalog (repo.jellyfin.org).
- **Acceptance:** fresh machine → add repository → install → configure → trailers appear; CI produces releases.

---

## 5. Priorities (v1 vs. later)

| Item | v1 | Later |
|---|---|---|
| TMDB discovery movie + series + season (ep1) | ✅ | |
| Language preference + EN fallback | ✅ | |
| `trailers/trailer.mkv` notation | ✅ | |
| Presets HEVC+EAC3 / HEVC+AC3 / Copy + HW options | ✅ | more codecs |
| Triggers: post-scan + scheduled task + REST API | ✅ | |
| Debug mode + error report | ✅ | |
| Skip existing + state store + retry | ✅ | |
| Auto-refresh (configurable) | ✅ | |
| GPL-3.0 + own repo/manifest | ✅ | official catalog |
| Clip/Featurette types, more providers (Fanart/TVDB) | | ✅ |
| Trailer as Jellyfin extra via API | | ✅ |
| Multiple languages per item simultaneously | | ✅ |

---

## 6. Open points (small, resolve during build)

1. **Season trailer detection:** Jellyfin docs list `Season X/trailers/` as supported extras location → season notation documented. Still verify (Phase 0) whether the Cinema Mode plugin plays season/episode trailers (its docs are movie-focused); fallback: series-level `trailers/`.
2. **EAC3 experimental:** check ffmpeg build on target host; if unavailable → default profile automatically falls back to HEVC+AC3 with warning.
3. **State store format:** JSON v1 (simple); SQLite only if needed.
4. **Repo owner:** resolved — `adrighem/jellyfin-localtrailers` (renamed from `JellyTrailer` on 2026-12-19; collaborator `bolderbast` with push access).
5. **CRF quality defaults:** proposal 20 (x265) / 23 (x264); deferred to Phase 5 (`TrailerConvertService`) rather than Phase 2 config.

---

## 7. Risks

| Risk | Impact | Mitigation |
|---|---|---|
| yt-dlp fails (geo-blocked, age-restricted, removed, YouTube changes) | no trailer | error state + retry on next run; optional cookies config; keep yt-dlp up to date; clear error log |
| Cinema Mode pre-roll = third-party plugin (CherryFloors) | pre-roll breaks if plugin drops 12.x | Local Trailers = file placement only; native Trailer button independent; README documents optional dependency |
| EAC3 encoder experimental/missing | conversion fails | profile fallback HEVC+AC3 + warning in log/UI |
| HEVC transcode slow on weak hardware | long runs | MaxConcurrency, Copy profile, HW options, scheduled task at night |
| TMDB rate limits | discovery fails | backoff + minimal delays + cache |
| Half files in library | messy display | temp + atomic rename |
| Jellyfin season trailer detection uncertain | season trailers not visible | verify in CI E2E (Phase 9); fallback series-level |
| Legal: downloading trailers | depends on jurisdiction | personal use; no redistribution; README disclaimer |

---

## 8. Next concrete step

1. **Done (2026-12-27):** live E2E on local Jellyfin 12.4 passed (see Phase 9). Green CI on `20b5d51`.
2. **Done (2026-12-27):** tagged `v0.9` + pushed GitHub Release (zip + `manifest.json` + `logo.png`). Optional next: submit to official Jellyfin catalog (`repo.jellyfin.org`); nightly live smoke test via repo secrets.
3. Final TV-client / Cinema Mode check on target server (native Trailer button on web/Android TV/Swiftfin) — verify trailer playback in a real client.
4. Optional 1.0.1: non-retryable permanent yt-dlp errors + `--js-runtimes node` auto-detection (Phase 9 note).
