using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

public class DebugLogWriterTests
{
    [Fact]
    public async Task WriteAsyncDoesNothingWhenDebugModeIsDisabled()
    {
        var tempDir = CreateTempDir();
        try
        {
            var paths = new TestPluginPaths(tempDir);
            var timeProvider = new FixedTimeProvider(new DateTimeOffset(2026, 5, 1, 12, 34, 56, TimeSpan.Zero));
            using var writer = new DebugLogWriter(paths, timeProvider, NullLogger<DebugLogWriter>.Instance);

            var config = new PluginConfigurationSnapshot
            {
                DebugMode = false,
                TmdbApiKey = "secret-key",
            };

            await writer.WriteAsync("Should not be written", config, CancellationToken.None);

            Assert.False(Directory.Exists(paths.LogsDirectory));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public async Task WriteAsyncCreatesDailyLogFileWithUtcTimestampAndRedactsSecrets()
    {
        var tempDir = CreateTempDir();
        try
        {
            var paths = new TestPluginPaths(tempDir);
            var utcNow = new DateTimeOffset(2026, 5, 1, 12, 34, 56, TimeSpan.Zero);
            var timeProvider = new FixedTimeProvider(utcNow);
            using var writer = new DebugLogWriter(paths, timeProvider, NullLogger<DebugLogWriter>.Instance);

            const string literalKey = "my-literal-tmdb-secret-999";
            var config = new PluginConfigurationSnapshot
            {
                DebugMode = true,
                TmdbApiKey = literalKey,
            };

            await writer.WriteAsync(
                $"Calling https://api.themoviedb.org/3/movie/550/videos?api_key=query_secret_123&language=en\r\n[FAKE] injected\nwith key {literalKey}",
                config,
                CancellationToken.None);

            var expectedLogFile = Path.Combine(paths.LogsDirectory, "debug-2026-05-01.log");
            Assert.True(File.Exists(expectedLogFile));

            var lines = await File.ReadAllLinesAsync(expectedLogFile);
            var line = Assert.Single(lines);
            Assert.Contains($"[{utcNow:O}]", line, StringComparison.Ordinal);
            Assert.Contains("api_key=[REDACTED]&language=en", line, StringComparison.Ordinal);
            Assert.Contains("with key [REDACTED]", line, StringComparison.Ordinal);
            Assert.DoesNotContain("query_secret_123", line, StringComparison.Ordinal);
            Assert.DoesNotContain(literalKey, line, StringComparison.Ordinal);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    private static string CreateTempDir()
    {
        return Path.Combine(Path.GetTempPath(), $"localtrailers-debuglog-tests-{Guid.NewGuid():N}");
    }

    private static void CleanupDir(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        private readonly DateTimeOffset _utcNow;

        public FixedTimeProvider(DateTimeOffset utcNow)
        {
            _utcNow = utcNow;
        }

        public override DateTimeOffset GetUtcNow() => _utcNow;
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
