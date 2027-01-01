using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

public sealed class TrailerDownloadServiceTests
{
    [Fact]
    public async Task DownloadAsync_BuildsExpectedArgsWithoutCookiesAndWithQuiet()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var runner = new StubProcessRunner(request =>
            {
                var outputTemplate = GetOutputTemplateArg(request.Arguments);
                var mkvPath = outputTemplate.Replace("%(ext)s", "mkv", StringComparison.Ordinal);
                File.WriteAllBytes(mkvPath, [1, 2, 3, 4]);
                return SuccessResult();
            });

            var service = CreateService(runner);
            var candidate = CreateCandidate("dQw4w9WgXcQ");
            var config = new PluginConfigurationSnapshot { DebugMode = false };

            var outputPath = await service.DownloadAsync(candidate, tempDir, config, CancellationToken.None);

            var captured = Assert.Single(runner.Requests);
            Assert.Equal("yt-dlp", captured.Executable);
            Assert.Equal(TimeSpan.FromMinutes(10), captured.Timeout);
            Assert.True(File.Exists(outputPath));

            var expectedPrefix = new[]
            {
                "--no-playlist",
                "--newline",
                "--quiet",
                "-f",
                "bv*+ba/b",
                "--merge-output-format",
                "mkv",
                "-o",
            };

            Assert.Equal(11, captured.Arguments.Count);
            for (var i = 0; i < expectedPrefix.Length; i++)
            {
                Assert.Equal(expectedPrefix[i], captured.Arguments[i]);
            }

            Assert.StartsWith(tempDir, captured.Arguments[8], StringComparison.Ordinal);
            Assert.EndsWith(".%(ext)s", captured.Arguments[8], StringComparison.Ordinal);
            Assert.Equal("--", captured.Arguments[9]);
            Assert.Equal("https://www.youtube.com/watch?v=dQw4w9WgXcQ", captured.Arguments[10]);
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_IncludesCookiesAndOmitsQuietInDebugMode_AndPlacesDoubleDashBeforeUrl()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var runner = new StubProcessRunner(request =>
            {
                var outputTemplate = GetOutputTemplateArg(request.Arguments);
                var mkvPath = outputTemplate.Replace("%(ext)s", "mkv", StringComparison.Ordinal);
                File.WriteAllBytes(mkvPath, [1, 2, 3, 4]);
                return SuccessResult();
            });

            var service = CreateService(runner);
            var candidate = CreateCandidate("-abc123");
            var config = new PluginConfigurationSnapshot
            {
                YtDlpPath = "/usr/local/bin/yt-dlp",
                YtDlpCookiesFile = "/config/cookies.txt",
                DebugMode = true,
            };

            _ = await service.DownloadAsync(candidate, tempDir, config, CancellationToken.None);

            var captured = Assert.Single(runner.Requests);
            Assert.Equal("/usr/local/bin/yt-dlp", captured.Executable);
            Assert.DoesNotContain("--quiet", captured.Arguments);

            var expected = new[]
            {
                "--no-playlist",
                "--newline",
                "-f",
                "bv*+ba/b",
                "--merge-output-format",
                "mkv",
                "--cookies",
                "/config/cookies.txt",
                "-o",
                captured.Arguments[9],
                "--",
                "https://www.youtube.com/watch?v=-abc123",
            };

            Assert.Equal(expected, captured.Arguments);
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc def")]
    [InlineData("../evil")]
    [InlineData("abc?v=1")]
    public async Task DownloadAsync_RejectsInvalidCandidateKeyWithoutInvokingRunner(string invalidKey)
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var runner = new StubProcessRunner(_ => SuccessResult());
            var service = CreateService(runner);
            var candidate = CreateCandidate(invalidKey);

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.DownloadAsync(candidate, tempDir, new PluginConfigurationSnapshot(), CancellationToken.None));

            Assert.Empty(runner.Requests);
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_RejectsTooLongCandidateKeyWithoutInvokingRunner()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var runner = new StubProcessRunner(_ => SuccessResult());
            var service = CreateService(runner);
            var candidate = CreateCandidate(new string('a', 65));

            await Assert.ThrowsAsync<ArgumentException>(
                () => service.DownloadAsync(candidate, tempDir, new PluginConfigurationSnapshot(), CancellationToken.None));

            Assert.Empty(runner.Requests);
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_MissingExecutablePropagatesExternalToolException()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var runner = new StubProcessRunner(_ => throw new ExternalToolException("Missing yt-dlp")
            {
                ToolName = "yt-dlp",
                IsMissingExecutable = true,
            });

            var service = CreateService(runner);
            var candidate = CreateCandidate("validKey_1");

            var ex = await Assert.ThrowsAsync<ExternalToolException>(
                () => service.DownloadAsync(candidate, tempDir, new PluginConfigurationSnapshot(), CancellationToken.None));

            Assert.True(ex.IsMissingExecutable);
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_NonZeroExitCleansUpPartialFilesAndThrows()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var runner = new StubProcessRunner(request =>
            {
                var outputTemplate = GetOutputTemplateArg(request.Arguments);
                var partPath = outputTemplate.Replace("%(ext)s", "mkv.part", StringComparison.Ordinal);
                File.WriteAllBytes(partPath, [1, 2, 3]);

                return new ProcessExecutionResult
                {
                    ExitCode = 1,
                    StandardOutput = string.Empty,
                    StandardError = "ERROR: Video unavailable",
                    Duration = TimeSpan.FromMilliseconds(50),
                    TimedOut = false,
                };
            });

            var service = CreateService(runner);
            var ex = await Assert.ThrowsAsync<ExternalToolException>(
                () => service.DownloadAsync(CreateCandidate("video123"), tempDir, new PluginConfigurationSnapshot(), CancellationToken.None));

            Assert.Equal(1, ex.ExitCode);
            Assert.Contains("Video unavailable", ex.Message, StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(tempDir));
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_TimeoutCleansUpPartialFilesAndThrows()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var runner = new StubProcessRunner(request =>
            {
                var outputTemplate = GetOutputTemplateArg(request.Arguments);
                var ytdlPath = outputTemplate.Replace("%(ext)s", "mp4.ytdl", StringComparison.Ordinal);
                File.WriteAllBytes(ytdlPath, [1, 2, 3]);

                return new ProcessExecutionResult
                {
                    ExitCode = -1,
                    StandardOutput = string.Empty,
                    StandardError = "timed out",
                    Duration = TimeSpan.FromMinutes(10),
                    TimedOut = true,
                };
            });

            var service = CreateService(runner);
            var ex = await Assert.ThrowsAsync<ExternalToolException>(
                () => service.DownloadAsync(CreateCandidate("video123"), tempDir, new PluginConfigurationSnapshot(), CancellationToken.None));

            Assert.Equal(-1, ex.ExitCode);
            Assert.Contains("timed out", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(Directory.GetFiles(tempDir));
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_ReturnsMkvWhenProduced()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            string? expectedMkvPath = null;
            var runner = new StubProcessRunner(request =>
            {
                var outputTemplate = GetOutputTemplateArg(request.Arguments);
                expectedMkvPath = outputTemplate.Replace("%(ext)s", "mkv", StringComparison.Ordinal);
                var mp4Path = outputTemplate.Replace("%(ext)s", "mp4", StringComparison.Ordinal);
                File.WriteAllBytes(mp4Path, [1, 2]);
                File.WriteAllBytes(expectedMkvPath, [1, 2, 3, 4]);
                return SuccessResult();
            });

            var service = CreateService(runner);
            var actual = await service.DownloadAsync(CreateCandidate("video123"), tempDir, new PluginConfigurationSnapshot(), CancellationToken.None);

            Assert.Equal(expectedMkvPath, actual);
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_ReturnsFallbackExtensionAndIgnoresMetadataAndIncompleteFiles()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            string? expectedWebmPath = null;
            var runner = new StubProcessRunner(request =>
            {
                var outputTemplate = GetOutputTemplateArg(request.Arguments);
                File.WriteAllBytes(outputTemplate.Replace("%(ext)s", "mkv.part", StringComparison.Ordinal), [1, 2]);
                File.WriteAllBytes(outputTemplate.Replace("%(ext)s", "mkv.ytdl", StringComparison.Ordinal), [1, 2]);
                File.WriteAllBytes(outputTemplate.Replace("%(ext)s", "mkv.temp", StringComparison.Ordinal), [1, 2]);
                File.WriteAllBytes(outputTemplate.Replace("%(ext)s", "info.json", StringComparison.Ordinal), [1, 2, 3]);
                File.WriteAllBytes(outputTemplate.Replace("%(ext)s", "description", StringComparison.Ordinal), [1, 2, 3]);
                expectedWebmPath = outputTemplate.Replace("%(ext)s", "webm", StringComparison.Ordinal);
                File.WriteAllBytes(expectedWebmPath, [1, 2, 3]);
                return SuccessResult();
            });

            var service = CreateService(runner);
            var actual = await service.DownloadAsync(CreateCandidate("video123"), tempDir, new PluginConfigurationSnapshot(), CancellationToken.None);

            Assert.Equal(expectedWebmPath, actual);
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_CancellationCleansUpPartialFiles()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            using var cts = new CancellationTokenSource();
            var runner = new StubProcessRunner(request =>
            {
                var outputTemplate = GetOutputTemplateArg(request.Arguments);
                File.WriteAllBytes(outputTemplate.Replace("%(ext)s", "mkv.part", StringComparison.Ordinal), [1, 2, 3]);
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            });

            var service = CreateService(runner);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => service.DownloadAsync(CreateCandidate("video123"), tempDir, new PluginConfigurationSnapshot(), cts.Token));

            Assert.Empty(Directory.GetFiles(tempDir));
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_ZeroByteOutputCleansUpAndThrows()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var runner = new StubProcessRunner(request =>
            {
                var outputTemplate = GetOutputTemplateArg(request.Arguments);
                var mkvPath = outputTemplate.Replace("%(ext)s", "mkv", StringComparison.Ordinal);
                File.WriteAllBytes(mkvPath, []);
                return SuccessResult();
            });

            var service = CreateService(runner);
            await Assert.ThrowsAsync<ExternalToolException>(
                () => service.DownloadAsync(CreateCandidate("video123"), tempDir, new PluginConfigurationSnapshot(), CancellationToken.None));

            Assert.Empty(Directory.GetFiles(tempDir));
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_DebugModeEnabled_LogsYtDlpCommandLineAtInformationLevel()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var runner = new StubProcessRunner(request =>
            {
                var outputTemplate = GetOutputTemplateArg(request.Arguments);
                File.WriteAllBytes(outputTemplate.Replace("%(ext)s", "mkv", StringComparison.Ordinal), [1, 2, 3]);
                return SuccessResult();
            });

            var logger = new RecordingLogger<TrailerDownloadService>();
            var service = new TrailerDownloadService(runner, logger);
            var config = new PluginConfigurationSnapshot { DebugMode = true };

            await service.DownloadAsync(CreateCandidate("dQw4w9WgXcQ"), tempDir, config, CancellationToken.None);

            Assert.Contains(
                logger.Entries,
                entry => entry.Level == LogLevel.Information
                    && entry.Message.Contains("Executing yt-dlp", StringComparison.Ordinal)
                    && entry.Message.Contains("--no-playlist", StringComparison.Ordinal));
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    [Fact]
    public async Task DownloadAsync_DebugModeDisabled_DoesNotLogYtDlpCommandLineAtInformationLevel()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var runner = new StubProcessRunner(request =>
            {
                var outputTemplate = GetOutputTemplateArg(request.Arguments);
                File.WriteAllBytes(outputTemplate.Replace("%(ext)s", "mkv", StringComparison.Ordinal), [1, 2, 3]);
                return SuccessResult();
            });

            var logger = new RecordingLogger<TrailerDownloadService>();
            var service = new TrailerDownloadService(runner, logger);
            var config = new PluginConfigurationSnapshot { DebugMode = false };

            await service.DownloadAsync(CreateCandidate("dQw4w9WgXcQ"), tempDir, config, CancellationToken.None);

            Assert.DoesNotContain(
                logger.Entries,
                entry => entry.Level == LogLevel.Information
                    && entry.Message.Contains("Executing yt-dlp", StringComparison.Ordinal));
        }
        finally
        {
            CleanupDirectory(tempDir);
        }
    }

    private static TrailerDownloadService CreateService(IProcessRunner runner)
    {
        return new TrailerDownloadService(runner, NullLogger<TrailerDownloadService>.Instance);
    }

    private static TrailerCandidate CreateCandidate(string key)
    {
        return new TrailerCandidate
        {
            Key = key,
            Name = "Official Trailer",
            Language = "en",
            Type = "Trailer",
            Site = "YouTube",
            Official = true,
        };
    }

    private static ProcessExecutionResult SuccessResult()
    {
        return new ProcessExecutionResult
        {
            ExitCode = 0,
            StandardOutput = string.Empty,
            StandardError = string.Empty,
            Duration = TimeSpan.FromMilliseconds(25),
            TimedOut = false,
        };
    }

    private static string GetOutputTemplateArg(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == "-o")
            {
                return args[i + 1];
            }
        }

        throw new InvalidOperationException("Missing -o argument.");
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "jellyfin-localtrailers-tests", Guid.NewGuid().ToString("N"));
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

    private sealed class StubProcessRunner : IProcessRunner
    {
        private readonly Func<ProcessExecutionRequest, ProcessExecutionResult> _handler;

        public StubProcessRunner(Func<ProcessExecutionRequest, ProcessExecutionResult> handler)
        {
            _handler = handler;
        }

        public List<ProcessExecutionRequest> Requests { get; } = [];

        public Task<ProcessExecutionResult> RunAsync(ProcessExecutionRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_handler(request));
        }
    }
}
