using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.State;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Default implementation of <see cref="ITrailerPipeline"/>.
/// </summary>
public sealed class TrailerPipeline : ITrailerPipeline, IDisposable
{
    private const int MaxFailedAttempts = 3;
    private const int MaxSummaryErrors = 50;
    private const int MaxLastErrorLength = 500;

    private readonly IPluginConfigurationProvider _configurationProvider;
    private readonly IMediaLibraryAdapter _libraryAdapter;
    private readonly ITrailerDiscoveryService _discoveryService;
    private readonly ITrailerDownloadService _downloadService;
    private readonly ITrailerConvertService _convertService;
    private readonly ITrailerStateStore _stateStore;
    private readonly IPluginPaths _pluginPaths;
    private readonly IDebugLogWriter _debugLogWriter;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TrailerPipeline> _logger;
    private readonly SemaphoreSlim _runGate = new(1, 1);
    private readonly ConcurrentDictionary<Guid, byte> _activeItems = new();
    private readonly object _gateLock = new();
    private SemaphoreSlim _concurrencyGate = new(1, 1);
    private int _configuredConcurrency = 1;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerPipeline"/> class.
    /// </summary>
    /// <param name="configurationProvider">Configuration snapshot provider.</param>
    /// <param name="libraryAdapter">Jellyfin media library adapter.</param>
    /// <param name="discoveryService">TMDB trailer discovery service.</param>
    /// <param name="downloadService">Trailer download service.</param>
    /// <param name="convertService">Trailer conversion service.</param>
    /// <param name="stateStore">Persistent trailer state store.</param>
    /// <param name="pluginPaths">Plugin filesystem paths.</param>
    /// <param name="debugLogWriter">Debug log writer.</param>
    /// <param name="timeProvider">Time provider.</param>
    /// <param name="logger">Logger instance.</param>
    public TrailerPipeline(
        IPluginConfigurationProvider configurationProvider,
        IMediaLibraryAdapter libraryAdapter,
        ITrailerDiscoveryService discoveryService,
        ITrailerDownloadService downloadService,
        ITrailerConvertService convertService,
        ITrailerStateStore stateStore,
        IPluginPaths pluginPaths,
        IDebugLogWriter debugLogWriter,
        TimeProvider timeProvider,
        ILogger<TrailerPipeline> logger)
    {
        _configurationProvider = configurationProvider ?? throw new ArgumentNullException(nameof(configurationProvider));
        _libraryAdapter = libraryAdapter ?? throw new ArgumentNullException(nameof(libraryAdapter));
        _discoveryService = discoveryService ?? throw new ArgumentNullException(nameof(discoveryService));
        _downloadService = downloadService ?? throw new ArgumentNullException(nameof(downloadService));
        _convertService = convertService ?? throw new ArgumentNullException(nameof(convertService));
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _pluginPaths = pluginPaths ?? throw new ArgumentNullException(nameof(pluginPaths));
        _debugLogWriter = debugLogWriter ?? throw new ArgumentNullException(nameof(debugLogWriter));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    private enum ItemOutcome
    {
        Downloaded,
        Skipped,
        Failed,
    }

    /// <inheritdoc />
    public async Task<TrailerRunSummary> ProcessAllAsync(
        bool force,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_runGate.Wait(0, CancellationToken.None))
        {
            _logger.LogInformation("Trailer pipeline run is already in progress; skipping overlapping ProcessAllAsync request.");
            return new TrailerRunSummary();
        }

        try
        {
            var config = _configurationProvider.GetSnapshot();
            var items = _libraryAdapter.GetEligibleItems(config.EnabledLibraries);
            await LogRunStartAsync(config, items, cancellationToken).ConfigureAwait(false);
            return await ProcessBatchAsync(items, config, force, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _runGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<TrailerRunSummary> ProcessLibraryAsync(
        Guid libraryId,
        bool force,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        var config = _configurationProvider.GetSnapshot();
        var items = _libraryAdapter.GetLibraryItems(libraryId);
        return await ProcessBatchAsync(items, config, force, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<TrailerRunSummary> ProcessItemAsync(
        Guid itemId,
        bool force,
        CancellationToken cancellationToken)
    {
        var config = _configurationProvider.GetSnapshot();
        var item = _libraryAdapter.GetItem(itemId);
        if (item is null)
        {
            return new TrailerRunSummary();
        }

        return await ProcessBatchAsync([item], config, force, progress: null, cancellationToken).ConfigureAwait(false);
    }

    private async Task LogRunStartAsync(
        PluginConfigurationSnapshot config,
        IReadOnlyList<TrailerTargetItem> items,
        CancellationToken cancellationToken)
    {
        var enabledLibraries = config.EnabledLibraries;
        var scope = enabledLibraries.Count == 0
            ? "all libraries (none explicitly enabled)"
            : string.Join(", ", enabledLibraries.Select(ResolveLibraryLabel));

        _logger.LogInformation(
            "Trailer run started. Library scope: {Scope}. Eligible items: {ItemCount}.",
            scope,
            items.Count);

        await _debugLogWriter.WriteAsync(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Run start: scope={scope}; eligible items={items.Count}."),
            config,
            cancellationToken).ConfigureAwait(false);

        foreach (var group in items.GroupBy(item => item.LibraryId, StringComparer.Ordinal).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var label = ResolveLibraryLabel(group.Key);
            _logger.LogDebug("Library {Library}: {ItemCount} eligible item(s).", label, group.Count());
            await _debugLogWriter.WriteAsync(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Library {label}: eligible items={group.Count()}."),
                config,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private string ResolveLibraryLabel(string libraryId)
    {
        if (string.IsNullOrWhiteSpace(libraryId))
        {
            return "(unknown library)";
        }

        if (Guid.TryParse(libraryId, out var parsedId))
        {
            var name = _libraryAdapter.GetLibraryName(parsedId);
            if (!string.IsNullOrWhiteSpace(name))
            {
                return $"{name} ({libraryId})";
            }
        }

        return libraryId;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _runGate.Dispose();
        lock (_gateLock)
        {
            _concurrencyGate.Dispose();
        }
    }

    private static bool AllTargetSlotsExist(string mediaFolderPath, int maxTrailersPerItem)
    {
        for (var slot = 1; slot <= maxTrailersPerItem; slot++)
        {
            if (!File.Exists(TrailerPathHelper.GetTrailerFilePath(mediaFolderPath, slot)))
            {
                return false;
            }
        }

        return true;
    }

    private static string SanitizeError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "Unknown error.";
        }

        var flattened = message
            .Replace('\r', ' ')
            .Replace('\n', ' ')
            .Trim();

        if (flattened.Length == 0)
        {
            return "Unknown error.";
        }

        return flattened.Length > MaxLastErrorLength
            ? flattened[..MaxLastErrorLength]
            : flattened;
    }

    private static void TryDeleteFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private async Task<TrailerRunSummary> ProcessBatchAsync(
        IReadOnlyList<TrailerTargetItem> items,
        PluginConfigurationSnapshot config,
        bool force,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            progress?.Report(100d);
            return new TrailerRunSummary();
        }

        if (string.IsNullOrWhiteSpace(config.TmdbApiKey))
        {
            _logger.LogWarning("TMDB API key is not configured; skipping {ItemCount} item(s).", items.Count);
            progress?.Report(100d);
            return new TrailerRunSummary
            {
                Skipped = items.Count,
            };
        }

        var maxConcurrency = config.MaxConcurrency < 1 ? 1 : config.MaxConcurrency;
        var concurrencyGate = GetConcurrencyGate(maxConcurrency);
        using var batchCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        var processed = 0;
        var downloaded = 0;
        var skipped = 0;
        var failed = 0;
        var completedForProgress = 0;
        var authAbortedFlag = 0;
        var errors = new ConcurrentQueue<string>();

        var tasks = new List<Task>(items.Count);
        foreach (var item in items)
        {
            tasks.Add(RunBatchItemAsync(
                item,
                config,
                force,
                concurrencyGate,
                batchCts,
                cancellationToken));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var errorList = new List<string>(Math.Min(errors.Count, MaxSummaryErrors));
        while (errorList.Count < MaxSummaryErrors && errors.TryDequeue(out var err))
        {
            errorList.Add(err);
        }

        var summary = new TrailerRunSummary
        {
            Processed = processed,
            Downloaded = downloaded,
            Skipped = skipped,
            Failed = failed,
            AbortedOnAuthFailure = Volatile.Read(ref authAbortedFlag) == 1,
            Errors = errorList.AsReadOnly(),
        };

        _logger.LogInformation(
            "Trailer pipeline run completed: Processed={Processed}, Downloaded={Downloaded}, Skipped={Skipped}, Failed={Failed}, AbortedOnAuthFailure={AbortedOnAuthFailure}.",
            summary.Processed,
            summary.Downloaded,
            summary.Skipped,
            summary.Failed,
            summary.AbortedOnAuthFailure);

        return summary;

        async Task RunBatchItemAsync(
            TrailerTargetItem targetItem,
            PluginConfigurationSnapshot runConfig,
            bool forceRun,
            SemaphoreSlim gate,
            CancellationTokenSource linkedCts,
            CancellationToken callerToken)
        {
            if (!_activeItems.TryAdd(targetItem.ItemId, 0))
            {
                _logger.LogDebug(
                    "Skipping {Title} ({ItemId}): item is already being processed.",
                    targetItem.Title,
                    targetItem.ItemId);
                Interlocked.Increment(ref processed);
                Interlocked.Increment(ref skipped);
                var skippedDone = Interlocked.Increment(ref completedForProgress);
                progress?.Report(skippedDone * 100d / items.Count);
                return;
            }

            var acquired = false;
            try
            {
                await gate.WaitAsync(linkedCts.Token).ConfigureAwait(false);
                acquired = true;

                var (outcome, errorMessage) = await ProcessSingleItemCoreAsync(
                    targetItem,
                    runConfig,
                    forceRun,
                    linkedCts.Token).ConfigureAwait(false);

                Interlocked.Increment(ref processed);
                switch (outcome)
                {
                    case ItemOutcome.Downloaded:
                        Interlocked.Increment(ref downloaded);
                        break;
                    case ItemOutcome.Skipped:
                        Interlocked.Increment(ref skipped);
                        break;
                    case ItemOutcome.Failed:
                        Interlocked.Increment(ref failed);
                        if (!string.IsNullOrEmpty(errorMessage) && errors.Count < MaxSummaryErrors)
                        {
                            errors.Enqueue(errorMessage);
                        }

                        break;
                }

                var doneCount = Interlocked.Increment(ref completedForProgress);
                progress?.Report(doneCount * 100d / items.Count);
            }
            catch (TmdbAuthenticationException ex)
            {
                if (Interlocked.Exchange(ref authAbortedFlag, 1) == 0)
                {
                    _logger.LogError(ex, "TMDB authentication failed; aborting remaining trailer pipeline items.");
                }

                await linkedCts.CancelAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!callerToken.IsCancellationRequested)
            {
                // Aborted due to TMDB authentication failure on another item.
            }
            finally
            {
                if (acquired)
                {
                    gate.Release();
                }

                _activeItems.TryRemove(targetItem.ItemId, out _);
            }
        }
    }

    private async Task<(ItemOutcome Outcome, string? ErrorMessage)> ProcessSingleItemCoreAsync(
        TrailerTargetItem item,
        PluginConfigurationSnapshot config,
        bool force,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(item.TmdbId) || string.IsNullOrWhiteSpace(item.MediaFolderPath))
        {
            _logger.LogDebug(
                "Skipping {Title} ({ItemId}): missing TMDB ID or media folder path.",
                item.Title,
                item.ItemId);
            return (ItemOutcome.Skipped, null);
        }

        var tmdbId = item.TmdbId.Trim();
        var maxTrailersPerItem = config.MaxTrailersPerItem < 1 ? 1 : config.MaxTrailersPerItem;
        var stateKey = TrailerStateStore.BuildStateKey(item.LibraryId, item.MediaKind, tmdbId, item.SeasonNumber);

        if (!force && AllTargetSlotsExist(item.MediaFolderPath, maxTrailersPerItem))
        {
            _logger.LogDebug(
                "Skipping {Title} ({ItemId}): all {MaxTrailers} trailer slot(s) already exist on disk.",
                item.Title,
                item.ItemId,
                maxTrailersPerItem);
            return (ItemOutcome.Skipped, null);
        }

        var existingState = await _stateStore.GetAsync(stateKey, cancellationToken).ConfigureAwait(false);
        var preferredLanguagesKey = string.Join(",", config.PreferredLanguages);

        if (!force && existingState is not null)
        {
            if (existingState.Status == TrailerItemStatus.SkippedNoTrailer &&
                string.Equals(existingState.Language, preferredLanguagesKey, StringComparison.OrdinalIgnoreCase))
            {
                return (ItemOutcome.Skipped, null);
            }

            if (existingState.Status == TrailerItemStatus.Failed &&
                existingState.Attempts >= MaxFailedAttempts)
            {
                return (ItemOutcome.Skipped, null);
            }
        }

        try
        {
            var request = new TrailerRequest
            {
                MediaKind = item.MediaKind,
                TmdbId = tmdbId,
                SeasonNumber = item.SeasonNumber,
                Title = item.Title,
            };

            var candidates = await _discoveryService.DiscoverAsync(request, config, cancellationToken).ConfigureAwait(false);
            if (candidates.Count == 0)
            {
                await _stateStore.UpsertAsync(
                    new TrailerStateEntry
                    {
                        StateKey = stateKey,
                        ItemId = item.ItemId.ToString("N", CultureInfo.InvariantCulture),
                        LibraryId = item.LibraryId,
                        MediaKind = item.MediaKind,
                        TmdbId = tmdbId,
                        SeasonNumber = item.SeasonNumber,
                        Title = item.Title,
                        Status = TrailerItemStatus.SkippedNoTrailer,
                        Language = preferredLanguagesKey,
                        Profile = null,
                        Attempts = 0,
                        LastError = null,
                        UpdatedAt = _timeProvider.GetUtcNow(),
                    },
                    cancellationToken).ConfigureAwait(false);

                return (ItemOutcome.Skipped, null);
            }

            var slotCount = Math.Min(candidates.Count, maxTrailersPerItem);
            var downloadedAny = false;
            string? lastLanguage = null;

            await _debugLogWriter.WriteAsync(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Discovered {candidates.Count} candidate(s) for {item.Title} ({item.MediaKind}:{tmdbId}); targeting {slotCount} slot(s)."),
                config,
                cancellationToken).ConfigureAwait(false);

            for (var slot = 1; slot <= slotCount; slot++)
            {
                var targetPath = TrailerPathHelper.GetTrailerFilePath(item.MediaFolderPath, slot);
                if (!force && File.Exists(targetPath))
                {
                    continue;
                }

                var candidate = candidates[slot - 1];
                var downloadedPath = await _downloadService.DownloadAsync(
                    candidate,
                    _pluginPaths.TempDirectory,
                    config,
                    cancellationToken).ConfigureAwait(false);

                var keepDownloadedOnError = false;
                try
                {
                    var convertRequest = new TrailerConvertRequest
                    {
                        InputPath = downloadedPath,
                        TargetPath = targetPath,
                        TempDirectory = _pluginPaths.TempDirectory,
                    };

                    await _convertService.ConvertAndPlaceAsync(convertRequest, config, cancellationToken).ConfigureAwait(false);
                    downloadedAny = true;
                    lastLanguage = candidate.Language;

                    await _debugLogWriter.WriteAsync(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"Placed slot {slot} ({candidate.Key}, {candidate.Language}) at {targetPath} for {item.Title}."),
                        config,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException && config.DebugMode)
                {
                    keepDownloadedOnError = true;
                    throw;
                }
                finally
                {
                    if (!keepDownloadedOnError)
                    {
                        TryDeleteFile(downloadedPath);
                    }
                }
            }

            if (!downloadedAny)
            {
                return (ItemOutcome.Skipped, null);
            }

            await _stateStore.UpsertAsync(
                new TrailerStateEntry
                {
                    StateKey = stateKey,
                    ItemId = item.ItemId.ToString("N", CultureInfo.InvariantCulture),
                    LibraryId = item.LibraryId,
                    MediaKind = item.MediaKind,
                    TmdbId = tmdbId,
                    SeasonNumber = item.SeasonNumber,
                    Title = item.Title,
                    Status = TrailerItemStatus.Done,
                    Language = lastLanguage ?? preferredLanguagesKey,
                    Profile = config.TranscodeProfile,
                    Attempts = 0,
                    LastError = null,
                    UpdatedAt = _timeProvider.GetUtcNow(),
                },
                cancellationToken).ConfigureAwait(false);

            if (config.AutoRefreshLibrary)
            {
                try
                {
                    await _libraryAdapter.RefreshItemAsync(item.ItemId, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogWarning(
                        ex,
                        "Failed to queue Jellyfin library refresh for {Title} ({ItemId}) after downloading trailer.",
                        item.Title,
                        item.ItemId);
                }
            }

            return (ItemOutcome.Downloaded, null);
        }
        catch (TmdbAuthenticationException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            var attempts = (existingState?.Status == TrailerItemStatus.Failed ? existingState.Attempts : 0) + 1;
            var sanitizedError = SanitizeError(ex.Message);

            await _stateStore.UpsertAsync(
                new TrailerStateEntry
                {
                    StateKey = stateKey,
                    ItemId = item.ItemId.ToString("N", CultureInfo.InvariantCulture),
                    LibraryId = item.LibraryId,
                    MediaKind = item.MediaKind,
                    TmdbId = tmdbId,
                    SeasonNumber = item.SeasonNumber,
                    Title = item.Title,
                    Status = TrailerItemStatus.Failed,
                    Language = null,
                    Profile = config.TranscodeProfile,
                    Attempts = attempts,
                    LastError = sanitizedError,
                    UpdatedAt = _timeProvider.GetUtcNow(),
                },
                cancellationToken).ConfigureAwait(false);

            await _debugLogWriter.WriteAsync(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Failed processing {item.Title} ({item.ItemId}) [attempt {attempts}/{MaxFailedAttempts}]: {sanitizedError}"),
                config,
                cancellationToken).ConfigureAwait(false);

            _logger.LogError(
                ex,
                "Failed to process trailer for {Title} ({ItemId}) on attempt {Attempts}/{MaxAttempts}.",
                item.Title,
                item.ItemId,
                attempts,
                MaxFailedAttempts);

            return (ItemOutcome.Failed, $"{item.Title}: {sanitizedError}");
        }
    }

    private SemaphoreSlim GetConcurrencyGate(int maxConcurrency)
    {
        lock (_gateLock)
        {
            if (_configuredConcurrency != maxConcurrency)
            {
                _concurrencyGate = new SemaphoreSlim(maxConcurrency, maxConcurrency);
                _configuredConcurrency = maxConcurrency;
            }

            return _concurrencyGate;
        }
    }
}
