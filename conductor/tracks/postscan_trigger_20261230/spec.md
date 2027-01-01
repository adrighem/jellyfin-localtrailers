# Spec: Trigger trailer download when new media is discovered in the library (issue #12)

## Problem statement

When adding media to the library, trailer download is not initiated (nothing
downloaded, nothing shown in the log). Trailers are only downloaded when the
scheduled task is run. The trailer should also be downloaded immediately when
new media is discovered in the library.

GitHub issue: https://github.com/adrighem/jellyfin-localtrailers/issues/12

## Root cause (traced in Jellyfin 12 source)

The plugin's post-scan trigger (`TrailerLibraryPostScanTask :
ILibraryPostScanTask`) only runs via `LibraryManager.RunPostScanTasks`, which
is reached exclusively from `ValidateMediaLibraryInternal` /
`RefreshMediaLibraryTask` — i.e. a full "Scan All Libraries" or
`POST /Library/Refresh`.

The incremental path never reaches post-scan tasks:

1. File system watcher `Created` event → `LibraryMonitor.OnWatcherChanged`.
2. → `FileRefresher.ProcessPathChanges` → `TryGetAffectedBaseItem` (unknown
   new file walks up to the parent folder item).
3. → `item.ChangedExternally()` → `ProviderManager.QueueRefresh` →
   `RefreshItem(folder)` → `Folder.ValidateChildrenInternal2` → `CreateItems`
   (**ItemAdded** fires; item has no TmdbId yet).
4. → `RefreshMetadataRecursive` → per-item `MetadataService.RefreshMetadata`
   sets `ProviderIds` (Tmdb) → `UpdateToRepositoryAsync(reason)` →
   `LibraryManager.UpdateItemAsync` → **ItemUpdated** fires (for first-time
   items `isFirstRefresh` forces `SaveItemAsync(MetadataImport)`).

Conclusion: `ILibraryPostScanTask` cannot see incrementally added items. The
plugin needs an event-driven trigger of its own, following the pattern used by
StrmTool, JellySTRMprobe and intro-skipper (subscribe → queue → debounce →
process).

## Desired behavior

- When a new Movie or Series (or Season) is discovered by the library
  (incremental watcher path or full scan), its trailer download is initiated
  automatically, without waiting for the scheduled task.
- Behavior stays idempotent: full scans that raise the same events cause only
  cheap skips via the existing pipeline/state-store logic.
- The existing `TrailerLibraryPostScanTask` (full scans) and
  `TrailerScheduledTask` remain unchanged as backstops.

## Design

New singleton service `TrailerNewItemTrigger`:

- Subscribes to `ILibraryManager.ItemAdded` and `ILibraryManager.ItemUpdated`
  in the constructor.
- Filters events to `SupportedItemTypes` (Movie/Series/Season).
- `ItemUpdated` additionally requires `UpdateReason` to include
  `MetadataDownload` or `MetadataImport` — TmdbId only exists after providers
  have run; `ItemAdded` items are too early (no provider ids yet), so
  `ItemAdded` events alone are only useful as an early hint and are accepted
  by the filter (the pipeline itself skips items without a Tmdb id).
- Enqueues item ids into a bounded pending queue (cap 500, dedup by item id)
  with a debounce timer (~10 s, reset per event) to batch scans.
- On drain: scope check against `EnabledLibraries` (empty = all libraries;
  otherwise item's top-parent library id must be in the set) and calls
  `_pipeline.ProcessItemAsync(itemId, force: false, ct)`.
- Registered in `PluginServiceRegistrator` as a singleton and eagerly
  instantiated at startup (subscribed via DI lifetime, no hosted service
  needed — resolution at registration time keeps the subscription alive for
  the app lifetime).

## Out of scope

- Changing `TrailerLibraryPostScanTask` or `TrailerScheduledTask`.
- Any pipeline logic change (idempotency already exists).
- e2e coverage for the trigger path (optional follow-up in CI script).

## Acceptance criteria

1. Unit tests prove: type filter, UpdateReason filter, debounce batching,
   dedup, queue cap, scope check, and that the pipeline is invoked per item.
2. `dotnet test` passes; full build has 0 warnings.
3. Existing tests still pass (no regressions).