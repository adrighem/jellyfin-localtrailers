# Project Plan — Local Trailers (Jellyfin trailer plugin)

**Project:** Jellyfin plugin that automatically finds, downloads and converts trailers for movies, series and seasons.
**Date:** 2026-12-18
**Status:** Phases 3-5 complete (`ProcessRunner`, TMDB discovery, `yt-dlp` download, `ffmpeg` convert); ready for Phase 6 (pipeline, state store, triggers, REST API).
**Language:** all code, comments, UI strings, commits and repo documentation in **English**.

---

## 1. Locked decisions

| # | Topic | Decision |
|---|---|---|
| 1 | Target | **Jellyfin 12.x minimum** (current stable: 12.4, .NET 10, targetAbi `12.0.0.0`, TFM `net10.0`) |
| 2 | File notation | **`trailers/` folder**, any filename (first = `Trailer.mkv`, then `Trailer (2).mkv`, …) — Jellyfin detects anything in `trailers/` as Local Trailer |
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
| 13 | Trailers per item | **Default 1 per item, configurable** (max per movie/series/season; multiple = `Trailer.mkv`, `Trailer (2).mkv`, …; native button plays first, rest via Next) |
| 14 | Type fallback | **Trailer → Teaser** (no Clips/Featurettes) |
| 15 | Auto-refresh | **Configurable** (default on): plugin triggers library/item refresh after download |
| 16 | TMDB API key | User **already has one**; goes in plugin config field |
| 17 | Name | **Local Trailers** (repo `adrighem/jellyfin-localtrailers`, assembly `Jellyfin.Plugin.LocalTrailers`, generate unique GUID). Renamed 2026-12-19 from "JellyTrailer": collision with existing `fl4pj4ck/JellyTrailers` (same niche, near-identical name); "Local Trailers" matches Jellyfin's own terminology and the official "Local Intros" plugin pattern |
| 18 | Test environment | **No local Docker / no local Jellyfin server** (dev host = nspawn container `henk`). Server-side tests run in **GitHub Actions CI**: Jellyfin 12.x container on runner + fixture library + stubbed downloader. Live yt-dlp/TMDB checks from dev machine (residential IP). TV-client notation check later on real server. Toolchain (dev): .NET 10/11 SDK via brew/Microsoft; `yt-dlp` via Debian `apt` (standalone `/usr/local/bin/yt-dlp` deferred) |

---

## 2. Goal & scope

A Jellyfin 12.x plugin that:

1. Finds the matching trailer for every movie, series and season via TMDB (TMDB ID from Jellyfin metadata).
2. Downloads it with yt-dlp (best quality) and stores it as `<mediafolder>/trailers/Trailer.mkv`.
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
  → atomically move to <mediafolder>/trailers/Trailer.mkv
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
- [ ] EAC3 encoder check on the **deployment target** Jellyfin host (`ffmpeg -encoders | grep eac3`, experimental?) — not on the dev machine.
- [ ] TMDB v3 API key ready (user already has one).
- [x] Generate unique plugin GUID (`guid -v` / online generator), **never reuse** — generated 2026-12-19: `e7823ea9-08bc-42ef-9eb4-558469c66827` (kernel: `/proc/sys/kernel/random/uuid`). Use this exact GUID in `Plugin.cs` and `manifest.json`.
- [ ] Trailer notation verified via CI E2E job (Phase 9): `trailers/Trailer.mkv` indexed → item exposes local trailer via API; `Season X/trailers/` detection. Native Trailer button on a real TV client + Cinema Mode (CherryFloors) behavior: verify once later on the user's real server (not testable headless in CI).
- **Acceptance:** SDK builds a hello-world plugin; TMDB key works (`curl` TMDB videos endpoint); GUID generated.

### Phase 1 — Plugin scaffold
- [x] Clone `jellyfin/jellyfin-plugin-template`; project `Jellyfin.Plugin.LocalTrailers` (done 2026-12-19; template is net9.0/10.11.5 — retargeted directly to net10.0 + Jellyfin 12.0.0).
- [x] csproj: `net10.0`, Jellyfin NuGet references pinned to stable **12.0.0** (Jellyfin.Controller/Jellyfin.Model; no rc pins); `build.yaml` (targetAbi `12.0.0.0`, category General, owner `adrighem`); `manifest.json` not kept in repo — generated by jvb from `build.yaml` at publish (Phase 9).
- [x] `Plugin.cs` (BasePlugin, GUID `e7823ea9-08bc-42ef-9eb4-558469c66827`, Name "Local Trailers"), `PluginConfiguration.cs` (empty, fields in Phase 2), empty configPage under `Configuration/` (template convention).
- [x] Verify 12.x plugin interfaces against Jellyfin **12.0.0 packages** via reflection (2026-12-19): `IHasWebPages` + `PluginPageInfo` (MediaBrowser.Model.Plugins), `IScheduledTask` (MediaBrowser.Model.Tasks, `ExecuteAsync(IProgress<double>, CancellationToken)` + `GetDefaultTriggers()`), `ILibraryPostScanTask` (MediaBrowser.Controller.Library, `Run(IProgress<double>, CancellationToken)`), `BasePlugin.DataFolderPath` (Jellyfin.Common, transitive via Jellyfin.Controller).
- [x] Name collision check done (2026-12-19): `fl4pj4ck/JellyTrailers` exists (same niche, near-identical name) → renamed to **Local Trailers**; no collision found for that name (Jellyfin org search: 0 results; official "Local Intros" plugin sets the naming pattern).
- [x] Build locally: Release, 0 warnings/errors, strict analyzers (StyleCop + AllEnabledByDefault + TreatWarningsAsErrors). Build SDK: brew dotnet 11.0.101 targeting net10.0 (targeting packs restored via NuGet).
- [ ] Load into CI test Jellyfin container (harness from Phase 9); plugin loads, no errors in log. Deferred to Phase 9 CI (no local server by design, decision 18).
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
- [ ] Test live server config save/load + UI events (`pageshow` vs `viewshow`, `getUserViews` vs `getVirtualFolders`): deferred to Phase 9 CI smoke test (no local server, decision 18).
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
- [ ] Live YouTube download test from dev machine (residential IP); CI uses stubbed/fixture downloads (datacenter IPs get blocked/rate-limited by Google).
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
- [ ] Buffer retention on error when `DebugMode=true` (optional Phase 6 `TrailerPipeline` orchestration concern).
- **Acceptance:** output = valid MKV with HEVC video + EAC3 audio; playable in Jellyfin; Copy profile preserves source quality.

### Phase 6 — Orchestration, triggers & skip logic
- [ ] `TrailerPipeline`: discover → download → convert → place → state. Per item:
  1. Target file `<mediafolder>/trailers/Trailer.mkv` exists → **skip** (Info log).
  2. State store: item already processed (same profile/language?) → skip; failed → retry up to max (default 3).
  3. Otherwise: process.
- [ ] `TrailerStateStore`: JSON in `DataFolderPath` — per item: id, tmdbId, title, language, profile, status (done/failed/skipped), attempts, last error, timestamp. Migration-friendly (versioned schema).
- [ ] **Trigger 1:** `ILibraryPostScanTask` — runs after every scan (incl. manual "Scan All Libraries"); filter on `EnabledLibraries`; process only new/changed items (state store).
- [ ] **Trigger 2:** `IScheduledTask` "Local Trailers: Download missing trailers" — default trigger daily; manual run processes all missing items; show progress + summary (X downloaded, Y skipped, Z failed).
- [ ] **Trigger 3:** `TrailerApiController`:
  - `POST /LocalTrailers/Process/{itemId}` (?force=true optional)
  - `POST /LocalTrailers/ProcessLibrary/{libraryId}`
  - Admin-only authorization.
- [ ] Concurrency: `MaxConcurrency` (default 1) semaphore over downloads + transcodes. Server-side clamp: `MaxConcurrency < 1 → 1`, `MaxTrailersPerItem < 1 → 1` (UI validates, but the REST API accepts 0/negative — clamp in consuming code; noted from Phase 2 review M4).
- [ ] Auto-refresh (configurable, default on): after placing file, trigger refresh of the relevant item/library so Jellyfin indexes the trailer (Trailer button / Cinema Mode usable). Prefer per-item refresh over full library rescan.
- [ ] Re-entrancy guard: auto-refresh re-triggers the post-scan task → guard against concurrent runs; state written before refresh.
- [ ] Season logic: for each season of a series → episode-1 trailer; location: `<series>/Season X/trailers/Trailer.mkv`? or `<series>/trailers/`? **Verify how Jellyfin detects season-level trailers** (Phase 0 research; else series-level as fallback).
- **Acceptance:** new movie → auto trailer in `trailers/`; second scan does nothing; force API works; series/seasons per decision.

### Phase 7 — Logging & debug
- [ ] Central `ILogger` per component; category `Jellyfin.Plugin.LocalTrailers.*`.
- [ ] **Normal (DebugMode=false):** only Info for successes + Warning for recurring problems; no per-item spam on large scans (summary per run in task output).
- [ ] **DebugMode=true:** Debug/Trace: TMDB requests/responses, exact yt-dlp/ffmpeg commands + stdout/stderr, per-step timings; separate debug log file `DataFolderPath/logs/debug-<date>.log`.
- [ ] Errors always Error-level + list of failed items in state store; "Errors" section in configPage (last N errors + retry button?).
- [ ] Failed items retried automatically on next run (max attempts).
- **Acceptance:** main log quiet during normal use; debug mode gives full troubleshooting context.

### Phase 8 — Robustness & edge cases
- [ ] Item without TMDB id → skip + log.
- [ ] No trailer/teaser in configured languages → skip + log (state: skipped-no-trailer).
- [ ] User-placed `trailers/Trailer.mkv` → do not overwrite (unless force via API).
- [ ] Renaming/moving movies: state key on **Tmdb id + library**, not on path (survives renames).
- [ ] Disk full/permissions/missing binaries → clean errors.
- [ ] Cancellation: task cancellable via dashboard; CancellationToken passed to processes.
- [ ] Multi-season series: process all seasons (ep1 trailer per season).
- [ ] Invalid TMDB key → clear Error on first use + task fail (not per item).

### Phase 9 — Tests, packaging & publication
- [ ] xUnit tests: language sorting, type filter, path notation, state store, profile choice, PluginConfiguration round-trip (XML + JSON; empty-list semantics must not duplicate); mocks for HTTP/processes.
- [ ] CI test job (every push/PR): unit tests on GitHub-hosted runner.
- [ ] CI integration/E2E job: Jellyfin **12.x** container on runner + small fixture library (2–3 movies, 1 series with 2 seasons) + plugin installed; downloader stubbed with local fixture videos (no live YouTube in CI); assert trailer placement + API indexing (`LocalTrailerCount` / local trailer metadata) + season notation; both profiles.
- [ ] Optional nightly live smoke test (real TMDB + yt-dlp) via repo secrets — best-effort only (datacenter IP blocking).
- [ ] GitHub Actions CI (adapt jellyfin/jellyfin-meta-plugins workflow: build + zip + release on tag; not blind copy — it targets meta-plugins shared workflows; version stamped from release tag): `manifest.json` generated by jvb from `build.yaml` at publish (own catalog URL, GPLv3).
- [ ] README.md (English): features, installation (repository URL + manual), dependencies, configuration, consumption (native Trailer button + optional Cinema Mode plugin), troubleshooting, FAQ, license, uninstall note (downloaded files stay in library).
- [ ] CHANGELOG.md + release title naming the server line (e.g. "Local Trailers 1.0.0.0 — for Jellyfin 12.x"); also fill `build.yaml` `changelog:` placeholder (currently literal `changelog`).
- [ ] Optional later: submit to official Jellyfin plugin catalog (repo.jellyfin.org).
- **Acceptance:** fresh machine → add repository → install → configure → trailers appear; CI produces releases.

---

## 5. Priorities (v1 vs. later)

| Item | v1 | Later |
|---|---|---|
| TMDB discovery movie + series + season (ep1) | ✅ | |
| Language preference + EN fallback | ✅ | |
| `trailers/Trailer.mkv` notation | ✅ | |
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

1. Phase 6: implement `TrailerStateStore`, `TrailerPipeline` (concurrency semaphore, skip existing, retry failed, per-item refresh + re-entrancy guard), `TrailerLibraryPostScan`, `TrailerScheduledTask`, and `TrailerApiController` + unit tests.
2. Phases 7-9: logging/debug polish, edge cases, GitHub Actions CI (unit tests + Jellyfin 12.x container E2E), README/release packaging.
