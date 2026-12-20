using System;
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

public class TrailerStateStoreTests
{
    [Fact]
    public async Task UpsertAndGetRoundTripsAcrossStoreInstances()
    {
        var tempDir = CreateTempDir();
        try
        {
            var paths = new TestPluginPaths(tempDir);
            var key = TrailerStateStore.BuildStateKey("lib-1", TrailerMediaKind.Movie, "550", null);
            var timestamp = new DateTimeOffset(2026, 5, 1, 10, 0, 0, TimeSpan.Zero);
            var entry = new TrailerStateEntry
            {
                StateKey = key,
                ItemId = Guid.NewGuid().ToString("N"),
                LibraryId = "lib-1",
                MediaKind = TrailerMediaKind.Movie,
                TmdbId = "550",
                Title = "Fight Club",
                Status = TrailerItemStatus.Done,
                Language = "en",
                Profile = TranscodeProfile.HevcEac3,
                Attempts = 1,
                UpdatedAt = timestamp,
            };

            using (var writer = new TrailerStateStore(paths, NullLogger<TrailerStateStore>.Instance))
            {
                await writer.UpsertAsync(entry, CancellationToken.None);
            }

            using var reader = new TrailerStateStore(paths, NullLogger<TrailerStateStore>.Instance);
            var loaded = await reader.GetAsync(key, CancellationToken.None);

            Assert.NotNull(loaded);
            Assert.Equal(entry, loaded);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public async Task AtomicWriteLeavesNoTempFiles()
    {
        var tempDir = CreateTempDir();
        try
        {
            var paths = new TestPluginPaths(tempDir);
            using var store = new TrailerStateStore(paths, NullLogger<TrailerStateStore>.Instance);

            var entry = CreateEntry("k1", TrailerItemStatus.Done, DateTimeOffset.UtcNow);
            await store.UpsertAsync(entry, CancellationToken.None);

            Assert.True(File.Exists(paths.StateFilePath));
            var tmpFiles = Directory.GetFiles(tempDir, "*.tmp", SearchOption.AllDirectories);
            Assert.Empty(tmpFiles);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public async Task ConcurrentUpsertsAreSafeAndAllEntriesPersist()
    {
        var tempDir = CreateTempDir();
        try
        {
            var paths = new TestPluginPaths(tempDir);
            using var store = new TrailerStateStore(paths, NullLogger<TrailerStateStore>.Instance);

            const int count = 20;
            var tasks = Enumerable.Range(0, count)
                .Select(i => store.UpsertAsync(
                    CreateEntry($"key-{i}", TrailerItemStatus.Done, DateTimeOffset.UtcNow.AddSeconds(i)),
                    CancellationToken.None));

            await Task.WhenAll(tasks);

            using var verifier = new TrailerStateStore(paths, NullLogger<TrailerStateStore>.Instance);
            for (var i = 0; i < count; i++)
            {
                var found = await verifier.GetAsync($"key-{i}", CancellationToken.None);
                Assert.NotNull(found);
                Assert.Equal($"key-{i}", found.StateKey);
            }
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public async Task CorruptJsonRecoveryBacksUpFileAndAllowsWrites()
    {
        var tempDir = CreateTempDir();
        try
        {
            var paths = new TestPluginPaths(tempDir);
            Directory.CreateDirectory(tempDir);
            await File.WriteAllTextAsync(paths.StateFilePath, "{ not valid json !!!");

            using var store = new TrailerStateStore(paths, NullLogger<TrailerStateStore>.Instance);
            var missing = await store.GetAsync("any-key", CancellationToken.None);
            Assert.Null(missing);
            Assert.True(File.Exists($"{paths.StateFilePath}.corrupt"));

            var entry = CreateEntry("recovered", TrailerItemStatus.Done, DateTimeOffset.UtcNow);
            await store.UpsertAsync(entry, CancellationToken.None);

            using var reloaded = new TrailerStateStore(paths, NullLogger<TrailerStateStore>.Instance);
            var persisted = await reloaded.GetAsync("recovered", CancellationToken.None);
            Assert.NotNull(persisted);
            Assert.Equal("recovered", persisted.StateKey);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void BuildStateKeyIsStableAcrossGuidFormatsAndLibraryRenames()
    {
        var guid = Guid.Parse("A1B2C3D4-E5F6-4789-ABCD-0123456789EF");
        var keyD = TrailerStateStore.BuildStateKey(guid.ToString("D").ToUpperInvariant(), TrailerMediaKind.Movie, " 550 ", null);
        var keyN = TrailerStateStore.BuildStateKey(guid.ToString("N").ToLowerInvariant(), TrailerMediaKind.Movie, "550", null);
        var keyB = TrailerStateStore.BuildStateKey(guid.ToString("B"), TrailerMediaKind.Movie, "550", null);

        Assert.Equal("a1b2c3d4e5f64789abcd0123456789ef:Movie:550", keyD);
        Assert.Equal(keyD, keyN);
        Assert.Equal(keyD, keyB);

        var seasonKey = TrailerStateStore.BuildStateKey("  MyLibrary ", TrailerMediaKind.Season, "1399", 2);
        Assert.Equal("mylibrary:Season:1399:S2", seasonKey);
    }

    [Fact]
    public async Task GetRecentFailuresOrdersDescendingAndClampsLimit()
    {
        var tempDir = CreateTempDir();
        try
        {
            var paths = new TestPluginPaths(tempDir);
            using var store = new TrailerStateStore(paths, NullLogger<TrailerStateStore>.Instance);

            var baseTime = new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero);
            await store.UpsertAsync(CreateEntry("done-1", TrailerItemStatus.Done, baseTime.AddMinutes(200)), CancellationToken.None);
            await store.UpsertAsync(CreateEntry("skip-1", TrailerItemStatus.SkippedNoTrailer, baseTime.AddMinutes(199)), CancellationToken.None);

            for (var i = 0; i < 105; i++)
            {
                await store.UpsertAsync(
                    CreateEntry($"fail-{i}", TrailerItemStatus.Failed, baseTime.AddMinutes(i)),
                    CancellationToken.None);
            }

            var topTwo = await store.GetRecentFailuresAsync(2, CancellationToken.None);
            Assert.Equal(2, topTwo.Count);
            Assert.Equal("fail-104", topTwo[0].StateKey);
            Assert.Equal("fail-103", topTwo[1].StateKey);

            var clampedLow = await store.GetRecentFailuresAsync(0, CancellationToken.None);
            Assert.Single(clampedLow);
            Assert.Equal("fail-104", clampedLow[0].StateKey);

            var clampedHigh = await store.GetRecentFailuresAsync(500, CancellationToken.None);
            Assert.Equal(100, clampedHigh.Count);
            Assert.Equal("fail-104", clampedHigh[0].StateKey);
            Assert.Equal("fail-5", clampedHigh[99].StateKey);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    private static TrailerStateEntry CreateEntry(string stateKey, TrailerItemStatus status, DateTimeOffset updatedAt)
    {
        return new TrailerStateEntry
        {
            StateKey = stateKey,
            ItemId = Guid.NewGuid().ToString("N"),
            LibraryId = "lib-1",
            MediaKind = TrailerMediaKind.Movie,
            TmdbId = "550",
            Title = $"Title {stateKey}",
            Status = status,
            Attempts = 1,
            LastError = status == TrailerItemStatus.Failed ? "boom" : null,
            UpdatedAt = updatedAt,
        };
    }

    private static string CreateTempDir()
    {
        return Path.Combine(Path.GetTempPath(), $"localtrailers-state-tests-{Guid.NewGuid():N}");
    }

    private static void CleanupDir(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class TestPluginPaths : IPluginPaths
    {
        public TestPluginPaths(string dataFolderPath)
        {
            DataFolderPath = dataFolderPath;
        }

        public string DataFolderPath { get; }

        public string TempDirectory => Path.Combine(DataFolderPath, "trailers-tmp");

        public string LogsDirectory => Path.Combine(DataFolderPath, "logs");

        public string StateFilePath => Path.Combine(DataFolderPath, "trailer-state.json");
    }
}
