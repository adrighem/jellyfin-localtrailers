using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using Jellyfin.Plugin.LocalTrailers.State;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

public sealed class TrailerPipelineTests
{
    [Fact]
    public async Task ProcessAllAsync_HappyPath_PersistsDoneBeforeRefresh_AndDeletesTempBuffer()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var mediaDir = Path.Combine(tempRoot, "MovieA");
            Directory.CreateDirectory(mediaDir);
            var item = CreateMovieItem(mediaDir, "101", "Movie A");

            var events = new List<string>();
            string? downloadedBufferPath = null;

            var stateStore = new StubTrailerStateStore
            {
                OnUpsert = entry => events.Add($"upsert:{entry.Status}"),
            };

            var libraryAdapter = new StubMediaLibraryAdapter([item])
            {
                OnRefresh = id => events.Add($"refresh:{id:N}"),
            };

            var discovery = new StubTrailerDiscoveryService(_ =>
                [CreateCandidate("abc123", "en")]);

            var download = new StubTrailerDownloadService((candidate, tempDir) =>
            {
                Directory.CreateDirectory(tempDir);
                downloadedBufferPath = Path.Combine(tempDir, $"{candidate.Key}.mkv");
                File.WriteAllBytes(downloadedBufferPath, [1, 2, 3]);
                return downloadedBufferPath;
            });

            var convert = new StubTrailerConvertService(request =>
            {
                var targetDir = Path.GetDirectoryName(request.TargetPath)!;
                Directory.CreateDirectory(targetDir);
                File.WriteAllBytes(request.TargetPath, [4, 5, 6]);
            });

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot
                {
                    TmdbApiKey = "test-key",
                    AutoRefreshLibrary = true,
                },
                libraryAdapter,
                discovery,
                download,
                convert,
                stateStore,
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var summary = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);

            Assert.Equal(1, summary.Processed);
            Assert.Equal(1, summary.Downloaded);
            Assert.Equal(0, summary.Skipped);
            Assert.Equal(0, summary.Failed);
            Assert.False(summary.AbortedOnAuthFailure);
            Assert.Empty(summary.Errors);

            var expectedTrailerPath = TrailerPathHelper.GetTrailerFilePath(mediaDir, 1);
            Assert.True(File.Exists(expectedTrailerPath));
            Assert.NotNull(downloadedBufferPath);
            Assert.False(File.Exists(downloadedBufferPath));

            Assert.Equal(2, events.Count);
            Assert.Equal("upsert:Done", events[0]);
            Assert.Equal($"refresh:{item.ItemId:N}", events[1]);
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_PassesEnabledLibrariesToAdapter_AndLogsScopeAndPerLibraryCounts()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var moviesLibraryId = Guid.NewGuid();
            var tvLibraryId = Guid.NewGuid();
            var moviesLibraryIdText = moviesLibraryId.ToString("N");
            var tvLibraryIdText = tvLibraryId.ToString("N");

            var items = new[]
            {
                CreateMovieItem(Path.Combine(tempRoot, "MovieA"), "101", "Movie A") with { LibraryId = moviesLibraryIdText },
                CreateMovieItem(Path.Combine(tempRoot, "MovieB"), "102", "Movie B") with { LibraryId = moviesLibraryIdText },
                CreateMovieItem(Path.Combine(tempRoot, "ShowC"), "103", "Show C") with { LibraryId = tvLibraryIdText },
            };

            var libraryAdapter = new StubMediaLibraryAdapter(
                items,
                new Dictionary<Guid, string>
                {
                    [moviesLibraryId] = "Movies",
                    [tvLibraryId] = "TV Shows",
                });

            var debugLog = new StubDebugLogWriter();
            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot
                {
                    TmdbApiKey = "test-key",
                    DebugMode = true,
                    EnabledLibraries = [moviesLibraryIdText, tvLibraryIdText],
                },
                libraryAdapter,
                new StubTrailerDiscoveryService(_ => []),
                new StubTrailerDownloadService((_, tempDirectory) => throw new InvalidOperationException("download must not run")),
                new StubTrailerConvertService(_ => throw new InvalidOperationException("convert must not run")),
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                debugLog);

            var summary = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);

            Assert.Equal(3, summary.Processed);
            Assert.Equal(3, summary.Skipped);
            Assert.Equal([moviesLibraryIdText, tvLibraryIdText], libraryAdapter.LastEnabledLibraries);

            var messages = debugLog.Messages.ToArray();
            Assert.Contains(
                messages,
                message => message.Contains($"scope=Movies ({moviesLibraryIdText}), TV Shows ({tvLibraryIdText}); eligible items=3.", StringComparison.Ordinal));
            Assert.Contains(
                messages,
                message => message.Contains($"Library Movies ({moviesLibraryIdText}): eligible items=2.", StringComparison.Ordinal));
            Assert.Contains(
                messages,
                message => message.Contains($"Library TV Shows ({tvLibraryIdText}): eligible items=1.", StringComparison.Ordinal));
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_WithoutEnabledLibraries_ProcessesAllAndLogsAllLibrariesScope()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var item = CreateMovieItem(Path.Combine(tempRoot, "MovieA"), "101", "Movie A");
            var libraryAdapter = new StubMediaLibraryAdapter([item]);
            var debugLog = new StubDebugLogWriter();

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot
                {
                    TmdbApiKey = "test-key",
                    DebugMode = true,
                },
                libraryAdapter,
                new StubTrailerDiscoveryService(_ => []),
                new StubTrailerDownloadService((_, tempDirectory) => throw new InvalidOperationException("download must not run")),
                new StubTrailerConvertService(_ => throw new InvalidOperationException("convert must not run")),
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                debugLog);

            var summary = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);

            Assert.Equal(1, summary.Processed);
            Assert.Empty(libraryAdapter.LastEnabledLibraries!);

            var messages = debugLog.Messages.ToArray();
            Assert.Contains(
                messages,
                message => message.Contains("scope=all libraries (none explicitly enabled); eligible items=1.", StringComparison.Ordinal));
            Assert.Contains(
                messages,
                message => message.Contains($"Library lib001: eligible items=1.", StringComparison.Ordinal));
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_ExistingTrailerSkippedWhenNotForced_AndReplacedWhenForced()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var mediaDir = Path.Combine(tempRoot, "MovieExisting");
            var existingTrailerPath = TrailerPathHelper.GetTrailerFilePath(mediaDir, 1);
            Directory.CreateDirectory(Path.GetDirectoryName(existingTrailerPath)!);
            File.WriteAllBytes(existingTrailerPath, [9, 9, 9]);

            var item = CreateMovieItem(mediaDir, "202", "Existing Movie");
            var discoveryCalls = 0;

            var discovery = new StubTrailerDiscoveryService(_ =>
            {
                Interlocked.Increment(ref discoveryCalls);
                return [CreateCandidate("xyz789", "en")];
            });

            var download = new StubTrailerDownloadService((candidate, tempDir) =>
            {
                Directory.CreateDirectory(tempDir);
                var path = Path.Combine(tempDir, $"{candidate.Key}.mkv");
                File.WriteAllBytes(path, [1, 2, 3]);
                return path;
            });

            var convert = new StubTrailerConvertService(request =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(request.TargetPath)!);
                File.WriteAllBytes(request.TargetPath, [7, 7, 7]);
            });

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot { TmdbApiKey = "test-key" },
                new StubMediaLibraryAdapter([item]),
                discovery,
                download,
                convert,
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var firstSummary = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);
            Assert.Equal(1, firstSummary.Processed);
            Assert.Equal(0, firstSummary.Downloaded);
            Assert.Equal(1, firstSummary.Skipped);
            Assert.Equal(0, discoveryCalls);
            Assert.Equal(new byte[] { 9, 9, 9 }, await File.ReadAllBytesAsync(existingTrailerPath));

            var forcedSummary = await pipeline.ProcessAllAsync(force: true, progress: null, CancellationToken.None);
            Assert.Equal(1, forcedSummary.Processed);
            Assert.Equal(1, forcedSummary.Downloaded);
            Assert.Equal(0, forcedSummary.Skipped);
            Assert.Equal(1, discoveryCalls);
            Assert.Equal(new byte[] { 7, 7, 7 }, await File.ReadAllBytesAsync(existingTrailerPath));
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_MissingTmdbId_SkipsWithoutDiscovery()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var mediaDir = Path.Combine(tempRoot, "NoTmdb");
            Directory.CreateDirectory(mediaDir);
            var item = CreateMovieItem(mediaDir, null, "Missing TMDB");
            var discoveryCalls = 0;

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot { TmdbApiKey = "test-key" },
                new StubMediaLibraryAdapter([item]),
                new StubTrailerDiscoveryService(_ =>
                {
                    Interlocked.Increment(ref discoveryCalls);
                    return [];
                }),
                new StubTrailerDownloadService((_, _) => string.Empty),
                new StubTrailerConvertService(_ => { }),
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var summary = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);

            Assert.Equal(1, summary.Processed);
            Assert.Equal(0, summary.Downloaded);
            Assert.Equal(1, summary.Skipped);
            Assert.Equal(0, summary.Failed);
            Assert.Equal(0, discoveryCalls);
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_EmptyCandidates_PersistsSkippedNoTrailer_AndRequeriesWhenLanguagesChange()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var mediaDir = Path.Combine(tempRoot, "NoTrailerMovie");
            Directory.CreateDirectory(mediaDir);
            var item = CreateMovieItem(mediaDir, "303", "No Trailer Movie");
            var discoveryCalls = 0;

            var config = new PluginConfigurationSnapshot
            {
                TmdbApiKey = "test-key",
                PreferredLanguages = ["nl", "en"],
            };

            var configProvider = new MutableConfigurationProvider(config);
            var stateStore = new StubTrailerStateStore();
            var discovery = new StubTrailerDiscoveryService(_ =>
            {
                Interlocked.Increment(ref discoveryCalls);
                return [];
            });

            var pipeline = new TrailerPipeline(
                configProvider,
                new StubMediaLibraryAdapter([item]),
                discovery,
                new StubTrailerDownloadService((_, _) => string.Empty),
                new StubTrailerConvertService(_ => { }),
                stateStore,
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter(),
                TimeProvider.System,
                NullLogger<TrailerPipeline>.Instance);

            var first = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);
            Assert.Equal(1, first.Skipped);
            Assert.Equal(1, discoveryCalls);

            var stateKey = TrailerStateStore.BuildStateKey(item.LibraryId, item.MediaKind, "303", null);
            var stored = await stateStore.GetAsync(stateKey, CancellationToken.None);
            Assert.NotNull(stored);
            Assert.Equal(TrailerItemStatus.SkippedNoTrailer, stored!.Status);
            Assert.Equal("nl,en", stored.Language);

            var second = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);
            Assert.Equal(1, second.Skipped);
            Assert.Equal(1, discoveryCalls);

            configProvider.Snapshot = config with { PreferredLanguages = ["de", "en"] };
            var third = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);
            Assert.Equal(1, third.Skipped);
            Assert.Equal(2, discoveryCalls);
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_FailedAttempts_RetriedUpToThreeThenSkipped_AndBufferRetainedOnlyInDebugMode()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var mediaDir = Path.Combine(tempRoot, "FailingMovie");
            Directory.CreateDirectory(mediaDir);
            var item = CreateMovieItem(mediaDir, "404", "Failing Movie");

            var configProvider = new MutableConfigurationProvider(new PluginConfigurationSnapshot
            {
                TmdbApiKey = "test-key",
                DebugMode = false,
            });

            var stateStore = new StubTrailerStateStore();
            var debugLogWriter = new StubDebugLogWriter();
            var discoveryCalls = 0;
            var createdBuffers = new List<string>();

            var pipeline = new TrailerPipeline(
                configProvider,
                new StubMediaLibraryAdapter([item]),
                new StubTrailerDiscoveryService(_ =>
                {
                    Interlocked.Increment(ref discoveryCalls);
                    return [CreateCandidate("fail123", "en")];
                }),
                new StubTrailerDownloadService((candidate, tempDir) =>
                {
                    Directory.CreateDirectory(tempDir);
                    var path = Path.Combine(tempDir, $"{candidate.Key}-{Guid.NewGuid():N}.mkv");
                    File.WriteAllBytes(path, [1, 2, 3]);
                    createdBuffers.Add(path);
                    return path;
                }),
                new StubTrailerConvertService(_ => throw new ExternalToolException("ffmpeg boom")),
                stateStore,
                new StubPluginPaths(tempRoot),
                debugLogWriter,
                TimeProvider.System,
                NullLogger<TrailerPipeline>.Instance);

            var run1 = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);
            Assert.Equal(1, run1.Failed);
            Assert.False(File.Exists(createdBuffers[0]));

            configProvider.Snapshot = configProvider.Snapshot with { DebugMode = true };
            var run2 = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);
            Assert.Equal(1, run2.Failed);
            Assert.True(File.Exists(createdBuffers[1]));

            configProvider.Snapshot = configProvider.Snapshot with { DebugMode = false };
            var run3 = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);
            Assert.Equal(1, run3.Failed);
            Assert.False(File.Exists(createdBuffers[2]));
            Assert.Equal(3, discoveryCalls);
            Assert.Equal(3, debugLogWriter.Messages.Count(m => m.StartsWith("Failed processing", StringComparison.Ordinal)));

            var run4 = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);
            Assert.Equal(0, run4.Failed);
            Assert.Equal(1, run4.Skipped);
            Assert.Equal(3, discoveryCalls);
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_TmdbAuthenticationException_AbortsBatchCleanlyWithoutMarkingFailed()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var dir1 = Path.Combine(tempRoot, "Movie1");
            var dir2 = Path.Combine(tempRoot, "Movie2");
            Directory.CreateDirectory(dir1);
            Directory.CreateDirectory(dir2);

            var item1 = CreateMovieItem(dir1, "501", "Movie 1");
            var item2 = CreateMovieItem(dir2, "502", "Movie 2");

            var stateStore = new StubTrailerStateStore();
            var discoveryCalls = 0;

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot
                {
                    TmdbApiKey = "bad-key",
                    MaxConcurrency = 1,
                },
                new StubMediaLibraryAdapter([item1, item2]),
                new StubTrailerDiscoveryService(_ =>
                {
                    Interlocked.Increment(ref discoveryCalls);
                    throw new TmdbAuthenticationException("Invalid TMDB API key.");
                }),
                new StubTrailerDownloadService((_, _) => string.Empty),
                new StubTrailerConvertService(_ => { }),
                stateStore,
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var summary = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);

            Assert.True(summary.AbortedOnAuthFailure);
            Assert.Equal(0, summary.Failed);
            Assert.Equal(1, discoveryCalls);
            Assert.Empty(stateStore.Entries);
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_HonorsMaxConcurrency()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var items = new List<TrailerTargetItem>();
            for (var i = 1; i <= 6; i++)
            {
                var dir = Path.Combine(tempRoot, $"Movie{i}");
                Directory.CreateDirectory(dir);
                items.Add(CreateMovieItem(dir, $"60{i}", $"Movie {i}"));
            }

            var activeCount = 0;
            var maxObserved = 0;

            var discovery = new StubTrailerDiscoveryService(async (_, ct) =>
            {
                var current = Interlocked.Increment(ref activeCount);
                UpdateMax(ref maxObserved, current);
                await Task.Delay(40, ct).ConfigureAwait(false);
                Interlocked.Decrement(ref activeCount);
                return [];
            });

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot
                {
                    TmdbApiKey = "test-key",
                    MaxConcurrency = 2,
                },
                new StubMediaLibraryAdapter(items),
                discovery,
                new StubTrailerDownloadService((_, _) => string.Empty),
                new StubTrailerConvertService(_ => { }),
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var summary = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);

            Assert.Equal(6, summary.Processed);
            Assert.InRange(maxObserved, 1, 2);
            Assert.Equal(2, maxObserved);
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_ReentrancyGuardBlocksOverlappingRun()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var mediaDir = Path.Combine(tempRoot, "SlowMovie");
            Directory.CreateDirectory(mediaDir);
            var item = CreateMovieItem(mediaDir, "701", "Slow Movie");

            var enteredDiscovery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseDiscovery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            var discovery = new StubTrailerDiscoveryService(async (_, _) =>
            {
                enteredDiscovery.TrySetResult();
                await releaseDiscovery.Task.ConfigureAwait(false);
                return [];
            });

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot { TmdbApiKey = "test-key" },
                new StubMediaLibraryAdapter([item]),
                discovery,
                new StubTrailerDownloadService((_, _) => string.Empty),
                new StubTrailerConvertService(_ => { }),
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var firstRunTask = pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);
            await enteredDiscovery.Task;

            var overlappingSummary = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);
            Assert.Equal(0, overlappingSummary.Processed);
            Assert.Equal(0, overlappingSummary.Downloaded);
            Assert.Equal(0, overlappingSummary.Skipped);
            Assert.Equal(0, overlappingSummary.Failed);

            releaseDiscovery.TrySetResult();
            var firstSummary = await firstRunTask;
            Assert.Equal(1, firstSummary.Processed);
            Assert.Equal(1, firstSummary.Skipped);
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_AutoRefreshLibraryFalse_SkipsRefresh()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var mediaDir = Path.Combine(tempRoot, "NoRefreshMovie");
            Directory.CreateDirectory(mediaDir);
            var item = CreateMovieItem(mediaDir, "801", "No Refresh");
            var refreshCount = 0;

            var libraryAdapter = new StubMediaLibraryAdapter([item])
            {
                OnRefresh = _ => Interlocked.Increment(ref refreshCount),
            };

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot
                {
                    TmdbApiKey = "test-key",
                    AutoRefreshLibrary = false,
                },
                libraryAdapter,
                new StubTrailerDiscoveryService(_ => [CreateCandidate("noref1", "en")]),
                new StubTrailerDownloadService((candidate, tempDir) =>
                {
                    Directory.CreateDirectory(tempDir);
                    var path = Path.Combine(tempDir, $"{candidate.Key}.mkv");
                    File.WriteAllBytes(path, [1, 2, 3]);
                    return path;
                }),
                new StubTrailerConvertService(request =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(request.TargetPath)!);
                    File.WriteAllBytes(request.TargetPath, [4, 5, 6]);
                }),
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var summary = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);

            Assert.Equal(1, summary.Downloaded);
            Assert.Equal(0, refreshCount);
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_MultiTrailer_CreatesSecondSlotWithoutOverwritingExistingSlotOne()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var mediaDir = Path.Combine(tempRoot, "MultiMovie");
            var slotOnePath = TrailerPathHelper.GetTrailerFilePath(mediaDir, 1);
            var slotTwoPath = TrailerPathHelper.GetTrailerFilePath(mediaDir, 2);
            Directory.CreateDirectory(Path.GetDirectoryName(slotOnePath)!);
            File.WriteAllBytes(slotOnePath, [9, 9, 9]);

            var item = CreateMovieItem(mediaDir, "901", "Multi Movie");
            var downloadedKeys = new List<string>();

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot
                {
                    TmdbApiKey = "test-key",
                    MaxTrailersPerItem = 2,
                },
                new StubMediaLibraryAdapter([item]),
                new StubTrailerDiscoveryService(_ =>
                [
                    CreateCandidate("slot1key", "en"),
                    CreateCandidate("slot2key", "en"),
                ]),
                new StubTrailerDownloadService((candidate, tempDir) =>
                {
                    downloadedKeys.Add(candidate.Key);
                    Directory.CreateDirectory(tempDir);
                    var path = Path.Combine(tempDir, $"{candidate.Key}.mkv");
                    File.WriteAllBytes(path, [1, 2, 3]);
                    return path;
                }),
                new StubTrailerConvertService(request =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(request.TargetPath)!);
                    File.WriteAllBytes(request.TargetPath, [8, 8, 8]);
                }),
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var summary = await pipeline.ProcessAllAsync(force: false, progress: null, CancellationToken.None);

            Assert.Equal(1, summary.Downloaded);
            Assert.Equal(["slot2key"], downloadedKeys);
            Assert.Equal(new byte[] { 9, 9, 9 }, await File.ReadAllBytesAsync(slotOnePath));
            Assert.True(File.Exists(slotTwoPath));
            Assert.Equal(new byte[] { 8, 8, 8 }, await File.ReadAllBytesAsync(slotTwoPath));
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_IncreaseMaxTrailersAfterDone_DownloadsSecondSlot()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var mediaDir = Path.Combine(tempRoot, "Movie");
            var item = CreateMovieItem(mediaDir, "550", "Fight Club");
            var slotOnePath = TrailerPathHelper.GetTrailerFilePath(mediaDir, 1);
            var slotTwoPath = TrailerPathHelper.GetTrailerFilePath(mediaDir, 2);

            var configProvider = new MutableConfigurationProvider(new PluginConfigurationSnapshot
            {
                TmdbApiKey = "test-key",
                MaxTrailersPerItem = 1,
                AutoRefreshLibrary = false,
            });
            var stateStore = new StubTrailerStateStore();

            var pipeline = new TrailerPipeline(
                configProvider,
                new StubMediaLibraryAdapter([item]),
                new StubTrailerDiscoveryService(_ => [CreateCandidate("k1", "en"), CreateCandidate("k2", "en")]),
                new StubTrailerDownloadService((candidate, dir) =>
                {
                    Directory.CreateDirectory(dir);
                    var p = Path.Combine(dir, $"{candidate.Key}.mkv");
                    File.WriteAllBytes(p, [1]);
                    return p;
                }),
                new StubTrailerConvertService(req =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(req.TargetPath)!);
                    File.WriteAllBytes(req.TargetPath, System.Text.Encoding.UTF8.GetBytes(Path.GetFileNameWithoutExtension(req.InputPath)));
                }),
                stateStore,
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter(),
                TimeProvider.System,
                NullLogger<TrailerPipeline>.Instance);

            var firstRun = await pipeline.ProcessAllAsync(false, null, CancellationToken.None);
            Assert.Equal(1, firstRun.Downloaded);
            Assert.True(File.Exists(slotOnePath));
            Assert.False(File.Exists(slotTwoPath));

            configProvider.Snapshot = configProvider.Snapshot with { MaxTrailersPerItem = 2 };

            var secondRun = await pipeline.ProcessAllAsync(false, null, CancellationToken.None);
            Assert.Equal(1, secondRun.Downloaded);
            Assert.Equal("k1", await File.ReadAllTextAsync(slotOnePath));
            Assert.Equal("k2", await File.ReadAllTextAsync(slotTwoPath));
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessAllAsync_MissingTmdbApiKey_SkipsWithoutDiscovery()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var item = CreateMovieItem(Path.Combine(tempRoot, "Movie"), "550", "Fight Club");
            var discoveryCalls = 0;

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot { TmdbApiKey = null },
                new StubMediaLibraryAdapter([item]),
                new StubTrailerDiscoveryService(_ =>
                {
                    discoveryCalls++;
                    return [];
                }),
                new StubTrailerDownloadService((_, _) => string.Empty),
                new StubTrailerConvertService(_ => { }),
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var summary = await pipeline.ProcessAllAsync(false, null, CancellationToken.None);

            Assert.Equal(0, summary.Processed);
            Assert.Equal(1, summary.Skipped);
            Assert.Equal(0, discoveryCalls);
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessItemAsync_SeasonAndMissingItemAndConcurrentDeduplication()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var seasonDir = Path.Combine(tempRoot, "Series", "Season 1");
            var seasonItem = new TrailerTargetItem
            {
                ItemId = Guid.NewGuid(),
                LibraryId = "lib001",
                MediaKind = TrailerMediaKind.Season,
                TmdbId = "1399",
                SeasonNumber = 1,
                Title = "Game of Thrones - Season 1",
                MediaFolderPath = seasonDir,
            };

            TrailerRequest? capturedRequest = null;
            var downloadStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseDownload = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var downloadCalls = 0;

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot { TmdbApiKey = "test-key", AutoRefreshLibrary = false },
                new StubMediaLibraryAdapter([seasonItem]),
                new StubTrailerDiscoveryService(req =>
                {
                    capturedRequest = req;
                    return [CreateCandidate("s1ep1", "en")];
                }),
                new StubTrailerDownloadService(async (candidate, dir, ct) =>
                {
                    Interlocked.Increment(ref downloadCalls);
                    downloadStarted.TrySetResult();
                    await releaseDownload.Task;
                    Directory.CreateDirectory(dir);
                    var p = Path.Combine(dir, $"{candidate.Key}.mkv");
                    await File.WriteAllBytesAsync(p, [1, 2], ct);
                    return p;
                }),
                new StubTrailerConvertService(req =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(req.TargetPath)!);
                    File.WriteAllBytes(req.TargetPath, [3, 4]);
                }),
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var missingSummary = await pipeline.ProcessItemAsync(Guid.NewGuid(), false, CancellationToken.None);
            Assert.Equal(0, missingSummary.Processed);

            var firstTask = pipeline.ProcessItemAsync(seasonItem.ItemId, false, CancellationToken.None);
            await downloadStarted.Task;

            var overlappingSummary = await pipeline.ProcessItemAsync(seasonItem.ItemId, false, CancellationToken.None);
            releaseDownload.SetResult();
            var firstSummary = await firstTask;

            Assert.Equal(1, firstSummary.Downloaded);
            Assert.Equal(1, overlappingSummary.Skipped);
            Assert.Equal(1, downloadCalls);
            Assert.NotNull(capturedRequest);
            Assert.Equal(TrailerMediaKind.Season, capturedRequest.MediaKind);
            Assert.Equal(1, capturedRequest.SeasonNumber);
            Assert.True(File.Exists(TrailerPathHelper.GetTrailerFilePath(seasonDir, 1)));
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ProcessLibraryAsync_SharesGlobalConcurrencyLimitAcrossConcurrentBatches()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var item1 = CreateMovieItem(Path.Combine(tempRoot, "M1"), "101", "M1");
            var item2 = CreateMovieItem(Path.Combine(tempRoot, "M2"), "102", "M2");
            var active = 0;
            var maxObserved = 0;

            var pipeline = CreatePipeline(
                new PluginConfigurationSnapshot { TmdbApiKey = "test-key", MaxConcurrency = 1, AutoRefreshLibrary = false },
                new StubMediaLibraryAdapter([item1, item2]),
                new StubTrailerDiscoveryService(req => [CreateCandidate($"k{req.TmdbId}", "en")]),
                new StubTrailerDownloadService(async (candidate, dir, ct) =>
                {
                    var current = Interlocked.Increment(ref active);
                    while (true)
                    {
                        var observed = Volatile.Read(ref maxObserved);
                        if (current <= observed || Interlocked.CompareExchange(ref maxObserved, current, observed) == observed)
                        {
                            break;
                        }
                    }

                    await Task.Delay(40, ct);
                    Interlocked.Decrement(ref active);
                    Directory.CreateDirectory(dir);
                    var p = Path.Combine(dir, $"{candidate.Key}.mkv");
                    await File.WriteAllBytesAsync(p, [1], ct);
                    return p;
                }),
                new StubTrailerConvertService(req =>
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(req.TargetPath)!);
                    File.WriteAllBytes(req.TargetPath, [2]);
                }),
                new StubTrailerStateStore(),
                new StubPluginPaths(tempRoot),
                new StubDebugLogWriter());

            var lib1 = Guid.NewGuid();
            var lib2 = Guid.NewGuid();
            await Task.WhenAll(
                pipeline.ProcessLibraryAsync(lib1, false, null, CancellationToken.None),
                pipeline.ProcessLibraryAsync(lib2, false, null, CancellationToken.None));

            Assert.Equal(1, maxObserved);
        }
        finally
        {
            CleanupDirectory(tempRoot);
        }
    }

    private static TrailerPipeline CreatePipeline(
        PluginConfigurationSnapshot snapshot,
        IMediaLibraryAdapter libraryAdapter,
        ITrailerDiscoveryService discoveryService,
        ITrailerDownloadService downloadService,
        ITrailerConvertService convertService,
        ITrailerStateStore stateStore,
        IPluginPaths pluginPaths,
        IDebugLogWriter debugLogWriter)
    {
        return new TrailerPipeline(
            new MutableConfigurationProvider(snapshot),
            libraryAdapter,
            discoveryService,
            downloadService,
            convertService,
            stateStore,
            pluginPaths,
            debugLogWriter,
            TimeProvider.System,
            NullLogger<TrailerPipeline>.Instance);
    }

    private static TrailerTargetItem CreateMovieItem(string mediaFolderPath, string? tmdbId, string title)
    {
        return new TrailerTargetItem
        {
            ItemId = Guid.NewGuid(),
            LibraryId = "lib001",
            MediaKind = TrailerMediaKind.Movie,
            TmdbId = tmdbId,
            SeasonNumber = null,
            Title = title,
            MediaFolderPath = mediaFolderPath,
        };
    }

    private static TrailerCandidate CreateCandidate(string key, string language)
    {
        return new TrailerCandidate
        {
            Key = key,
            Name = $"Trailer {key}",
            Language = language,
            Type = "Trailer",
            Site = "YouTube",
            Official = true,
        };
    }

    private static void UpdateMax(ref int target, int value)
    {
        while (true)
        {
            var current = Volatile.Read(ref target);
            if (value <= current)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref target, value, current) == current)
            {
                return;
            }
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"localtrailers-pipeline-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void CleanupDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class MutableConfigurationProvider : IPluginConfigurationProvider
    {
        public MutableConfigurationProvider(PluginConfigurationSnapshot snapshot)
        {
            Snapshot = snapshot;
        }

        public PluginConfigurationSnapshot Snapshot { get; set; }

        public PluginConfigurationSnapshot GetSnapshot() => Snapshot;
    }

    private sealed class StubMediaLibraryAdapter : IMediaLibraryAdapter
    {
        private readonly IReadOnlyList<TrailerTargetItem> _items;
        private readonly IReadOnlyDictionary<Guid, string> _libraryNames;

        public StubMediaLibraryAdapter(
            IReadOnlyList<TrailerTargetItem> items,
            IReadOnlyDictionary<Guid, string>? libraryNames = null)
        {
            _items = items;
            _libraryNames = libraryNames ?? new Dictionary<Guid, string>();
        }

        public Action<Guid>? OnRefresh { get; init; }

        public IReadOnlyList<string>? LastEnabledLibraries { get; private set; }

        public IReadOnlyList<TrailerTargetItem> GetEligibleItems(IReadOnlyList<string> enabledLibraries)
        {
            LastEnabledLibraries = enabledLibraries;
            return _items;
        }

        public IReadOnlyList<TrailerTargetItem> GetLibraryItems(Guid libraryId) => _items;

        public string? GetLibraryName(Guid libraryId)
        {
            return _libraryNames.TryGetValue(libraryId, out var name) ? name : null;
        }

        public TrailerTargetItem? GetItem(Guid itemId) => _items.FirstOrDefault(item => item.ItemId == itemId);

        public Task RefreshItemAsync(Guid itemId, CancellationToken cancellationToken)
        {
            OnRefresh?.Invoke(itemId);
            return Task.CompletedTask;
        }
    }

    private sealed class StubTrailerDiscoveryService : ITrailerDiscoveryService
    {
        private readonly Func<TrailerRequest, CancellationToken, Task<IReadOnlyList<TrailerCandidate>>> _handler;

        public StubTrailerDiscoveryService(Func<TrailerRequest, IReadOnlyList<TrailerCandidate>> handler)
            : this((request, _) => Task.FromResult(handler(request)))
        {
        }

        public StubTrailerDiscoveryService(Func<TrailerRequest, CancellationToken, Task<IReadOnlyList<TrailerCandidate>>> handler)
        {
            _handler = handler;
        }

        public Task<IReadOnlyList<TrailerCandidate>> DiscoverAsync(
            TrailerRequest request,
            PluginConfigurationSnapshot config,
            CancellationToken cancellationToken)
        {
            return _handler(request, cancellationToken);
        }
    }

    private sealed class StubTrailerDownloadService : ITrailerDownloadService
    {
        private readonly Func<TrailerCandidate, string, CancellationToken, Task<string>> _handler;

        public StubTrailerDownloadService(Func<TrailerCandidate, string, string> handler)
            : this((candidate, tempDirectory, _) => Task.FromResult(handler(candidate, tempDirectory)))
        {
        }

        public StubTrailerDownloadService(Func<TrailerCandidate, string, CancellationToken, Task<string>> handler)
        {
            _handler = handler;
        }

        public Task<string> DownloadAsync(
            TrailerCandidate candidate,
            string tempDirectory,
            PluginConfigurationSnapshot config,
            CancellationToken cancellationToken)
        {
            return _handler(candidate, tempDirectory, cancellationToken);
        }
    }

    private sealed class StubTrailerConvertService : ITrailerConvertService
    {
        private readonly Action<TrailerConvertRequest> _handler;

        public StubTrailerConvertService(Action<TrailerConvertRequest> handler)
        {
            _handler = handler;
        }

        public Task ConvertAndPlaceAsync(
            TrailerConvertRequest request,
            PluginConfigurationSnapshot config,
            CancellationToken cancellationToken)
        {
            _handler(request);
            return Task.CompletedTask;
        }
    }

    private sealed class StubTrailerStateStore : ITrailerStateStore
    {
        private readonly ConcurrentDictionary<string, TrailerStateEntry> _entries = new(StringComparer.Ordinal);

        public IReadOnlyDictionary<string, TrailerStateEntry> Entries => _entries;

        public Action<TrailerStateEntry>? OnUpsert { get; init; }

        public Task<TrailerStateEntry?> GetAsync(string stateKey, CancellationToken cancellationToken)
        {
            _entries.TryGetValue(stateKey, out var entry);
            return Task.FromResult(entry);
        }

        public Task UpsertAsync(TrailerStateEntry entry, CancellationToken cancellationToken)
        {
            _entries[entry.StateKey] = entry;
            OnUpsert?.Invoke(entry);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<TrailerStateEntry>> GetRecentFailuresAsync(int maxCount, CancellationToken cancellationToken)
        {
            var failures = _entries.Values
                .Where(entry => entry.Status == TrailerItemStatus.Failed)
                .OrderByDescending(entry => entry.UpdatedAt)
                .Take(maxCount)
                .ToArray();
            return Task.FromResult<IReadOnlyList<TrailerStateEntry>>(failures);
        }
    }

    private sealed class StubPluginPaths : IPluginPaths
    {
        public StubPluginPaths(string root)
        {
            DataFolderPath = root;
            TempDirectory = Path.Combine(root, "temp");
            LogsDirectory = Path.Combine(root, "logs");
            StateFilePath = Path.Combine(root, "state.json");
        }

        public string DataFolderPath { get; }

        public string TempDirectory { get; }

        public string LogsDirectory { get; }

        public string StateFilePath { get; }
    }

    private sealed class StubDebugLogWriter : IDebugLogWriter
    {
        private readonly ConcurrentQueue<string> _messages = new();

        public IReadOnlyCollection<string> Messages => _messages;

        public Task WriteAsync(string message, PluginConfigurationSnapshot config, CancellationToken cancellationToken)
        {
            _messages.Enqueue(message);
            return Task.CompletedTask;
        }
    }
}
