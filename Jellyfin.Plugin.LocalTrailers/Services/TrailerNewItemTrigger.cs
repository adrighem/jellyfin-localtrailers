using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Subscribes to Jellyfin library item events and immediately processes newly discovered media.
/// </summary>
/// <remarks>
/// <para>
/// Jellyfin only runs <see cref="ILibraryPostScanTask"/> implementations on a full library scan
/// (<c>RefreshMediaLibraryTask</c> / <c>POST /Library/Refresh</c>). Items added incrementally by the
/// file system watcher never reach post-scan tasks, so trailers for new media would only appear after
/// the next scheduled run. This trigger closes that gap by subscribing to
/// <see cref="ILibraryManager.ItemAdded"/> and <see cref="ILibraryManager.ItemUpdated"/>, batching the
/// discovered item ids with a debounce timer, and handing each to the trailer pipeline.
/// </para>
/// <para>
/// Processing is idempotent: the pipeline skips items that already have a trailer on disk, have a
/// recorded success state, lack a TMDB id, or are unsupported types. A full scan therefore only causes
/// cheap skips even though it raises the same events for every item.
/// </para>
/// </remarks>
public sealed class TrailerNewItemTrigger : IHostedService
{
    private const int DefaultMaxPendingItems = 500;
    private static readonly TimeSpan DefaultDebounceInterval = TimeSpan.FromSeconds(10);

    private readonly ILibraryManager _libraryManager;
    private readonly IMediaLibraryAdapter _libraryAdapter;
    private readonly ITrailerPipeline _pipeline;
    private readonly IPluginConfigurationProvider _configurationProvider;
    private readonly ILogger<TrailerNewItemTrigger> _logger;
    private readonly TimeSpan _debounceInterval;
    private readonly int _maxPendingItems;

    private readonly ConcurrentQueue<Guid> _pending = new();
    private readonly HashSet<Guid> _pendingSet = [];
    private readonly object _queueGate = new();

    // Incremented on every enqueue; a scheduled drain only runs if it is still the latest version.
    // This provides debounce (reset-on-every-event) semantics without cancelling tokens or timers.
    private int _drainVersion;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerNewItemTrigger"/> class.
    /// </summary>
    /// <param name="libraryManager">The Jellyfin library manager.</param>
    /// <param name="libraryAdapter">The media library adapter used to resolve and filter items.</param>
    /// <param name="pipeline">The trailer processing pipeline.</param>
    /// <param name="configurationProvider">The plugin configuration provider.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="debounceInterval">Optional debounce interval; defaults to 10 seconds.</param>
    /// <param name="maxPendingItems">Optional maximum pending item count; defaults to 500.</param>
    /// <exception cref="ArgumentNullException">Any reference argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">debounceInterval or maxPendingItems is out of range.</exception>
    public TrailerNewItemTrigger(
        ILibraryManager libraryManager,
        IMediaLibraryAdapter libraryAdapter,
        ITrailerPipeline pipeline,
        IPluginConfigurationProvider configurationProvider,
        ILogger<TrailerNewItemTrigger> logger,
        TimeSpan? debounceInterval = null,
        int maxPendingItems = DefaultMaxPendingItems)
    {
        ArgumentNullException.ThrowIfNull(libraryManager);
        ArgumentNullException.ThrowIfNull(libraryAdapter);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(configurationProvider);
        ArgumentNullException.ThrowIfNull(logger);

        _libraryManager = libraryManager;
        _libraryAdapter = libraryAdapter;
        _pipeline = pipeline;
        _configurationProvider = configurationProvider;
        _logger = logger;
        _debounceInterval = debounceInterval ?? DefaultDebounceInterval;
        if (_debounceInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(debounceInterval), "Debounce interval must be positive.");
        }

        if (maxPendingItems <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxPendingItems), "Maximum pending items must be positive.");
        }

        _maxPendingItems = maxPendingItems;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += OnItemAdded;
        _libraryManager.ItemUpdated += OnItemUpdated;

        // Information (not Debug) so the wiring is verifiable in stock server logs and CI.
        _logger.LogInformation("Local trailers new-item trigger subscribed to library item events.");
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItemAdded;
        _libraryManager.ItemUpdated -= OnItemUpdated;

        // Invalidate any pending debounced drains so shutdown does not start new processing.
        lock (_queueGate)
        {
            _drainVersion++;
        }

        _logger.LogDebug("Local trailers new-item trigger unsubscribed from library item events.");
        return Task.CompletedTask;
    }

    private void OnItemAdded(object? sender, ItemChangeEventArgs e) => HandleEvent(e, isUpdate: false);

    private void OnItemUpdated(object? sender, ItemChangeEventArgs e) => HandleEvent(e, isUpdate: true);

    private void HandleEvent(ItemChangeEventArgs e, bool isUpdate)
    {
        var item = e.Item;
        if (item is null || item.Id == Guid.Empty)
        {
            return;
        }

        // For updates, only react when metadata (and thus the TMDB id) may have become available.
        // Image-only or manual metadata edits do not change trailer eligibility and would only add noise.
        if (isUpdate && !IsMetadataRefresh(e.UpdateReason))
        {
            return;
        }

        Enqueue(item.Id);
    }

    private static bool IsMetadataRefresh(ItemUpdateType updateReason)
        => updateReason.HasFlag(ItemUpdateType.MetadataDownload)
            || updateReason.HasFlag(ItemUpdateType.MetadataImport);

    private void Enqueue(Guid itemId)
    {
        lock (_queueGate)
        {
            if (_pendingSet.Contains(itemId))
            {
                return;
            }

            if (_pendingSet.Count >= _maxPendingItems)
            {
                _logger.LogWarning(
                    "New-item trigger pending queue is full ({MaxPendingItems}); dropping item {ItemId}. It will be picked up by the next scheduled run.",
                    _maxPendingItems,
                    itemId);
                return;
            }

            _pendingSet.Add(itemId);
            _pending.Enqueue(itemId);
            _drainVersion++;
        }

        ScheduleDrain();
    }

    private void ScheduleDrain()
    {
        int version;
        lock (_queueGate)
        {
            version = _drainVersion;
        }

        _ = Task.Run(
            async () =>
            {
                await Task.Delay(_debounceInterval, CancellationToken.None).ConfigureAwait(false);

                lock (_queueGate)
                {
                    // A newer event arrived; its own scheduled drain will process the queue instead.
                    if (version != _drainVersion)
                    {
                        return;
                    }
                }

                await DrainPendingItemsAsync(CancellationToken.None).ConfigureAwait(false);
            },
            CancellationToken.None);
    }

    /// <summary>
    /// Processes all items currently queued by the event handlers.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task that completes when the queued items have been processed.</returns>
    /// <remarks>
    /// Invoked automatically by the debounce timer; exposed internally so tests can drain
    /// deterministically without waiting on the timer.
    /// </remarks>
    internal async Task DrainPendingItemsAsync(CancellationToken cancellationToken)
    {
        List<Guid> batch;
        lock (_queueGate)
        {
            if (_pending.IsEmpty)
            {
                return;
            }

            batch = [.. _pending];
            _pending.Clear();
            _pendingSet.Clear();
        }

        var config = _configurationProvider.GetSnapshot();
        foreach (var itemId in batch)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var target = _libraryAdapter.GetItem(itemId);
            if (target is null)
            {
                _logger.LogDebug("New-item trigger: item {ItemId} is no longer present or is not a supported type; skipping.", itemId);
                continue;
            }

            if (!IsLibraryEnabled(target.LibraryId, config.EnabledLibraries))
            {
                _logger.LogDebug(
                    "New-item trigger: item {ItemId} belongs to library {LibraryId}, which is not enabled; skipping.",
                    itemId,
                    target.LibraryId);
                continue;
            }

            try
            {
                await _pipeline.ProcessItemAsync(itemId, force: false, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "New-item trigger: unexpected error processing item {ItemId}.", itemId);
            }
        }
    }

    private static bool IsLibraryEnabled(string libraryId, IReadOnlyList<string> enabledLibraries)
    {
        if (enabledLibraries.Count == 0)
        {
            return true;
        }

        if (!Guid.TryParse(libraryId, out var id))
        {
            return false;
        }

        foreach (var entry in enabledLibraries)
        {
            if (Guid.TryParse(entry, out var enabledId) && enabledId == id)
            {
                return true;
            }
        }

        return false;
    }
}
