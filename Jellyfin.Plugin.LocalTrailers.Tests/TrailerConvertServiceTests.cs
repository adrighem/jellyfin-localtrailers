using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;
using Jellyfin.Plugin.LocalTrailers.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.LocalTrailers.Tests;

public class TrailerConvertServiceTests
{
    [Theory]
    [InlineData(1, "Trailer.mkv")]
    [InlineData(2, "Trailer (2).mkv")]
    [InlineData(3, "Trailer (3).mkv")]
    public void GetTrailerFilePathReturnsExpectedJellyfinPath(int index, string expectedFileName)
    {
        var mediaFolder = Path.Combine(Path.GetTempPath(), "SomeMovie");

        var result = TrailerPathHelper.GetTrailerFilePath(mediaFolder, index);

        Assert.Equal(Path.Combine(mediaFolder, "trailers", expectedFileName), result);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void GetTrailerFilePathThrowsWhenIndexLessThanOne(int index)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TrailerPathHelper.GetTrailerFilePath("/media/Movie", index));
    }

    [Fact]
    public async Task AtomicPlaceFileAsyncCreatesDirectoryOverwritesAndCleansTempFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var sourceDir = Path.Combine(root, "work");
            Directory.CreateDirectory(sourceDir);

            var sourcePath = Path.Combine(sourceDir, "converted.mkv");
            await File.WriteAllTextAsync(sourcePath, "new-trailer-bytes");

            var targetDir = Path.Combine(root, "Movie", "trailers");
            var targetPath = Path.Combine(targetDir, "Trailer.mkv");

            await TrailerPathHelper.AtomicPlaceFileAsync(sourcePath, targetPath, CancellationToken.None);

            Assert.True(Directory.Exists(targetDir));
            Assert.Equal("new-trailer-bytes", await File.ReadAllTextAsync(targetPath));
            Assert.False(File.Exists(sourcePath));
            Assert.Empty(Directory.GetFiles(targetDir, "*.tmp"));

            var secondSource = Path.Combine(sourceDir, "converted2.mkv");
            await File.WriteAllTextAsync(secondSource, "updated-trailer-bytes");

            await TrailerPathHelper.AtomicPlaceFileAsync(secondSource, targetPath, CancellationToken.None);

            Assert.Equal("updated-trailer-bytes", await File.ReadAllTextAsync(targetPath));
            Assert.False(File.Exists(secondSource));
            Assert.Empty(Directory.GetFiles(targetDir, "*.tmp"));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task AtomicPlaceFileAsyncMovesDirectlyWhenSourceIsInTargetDirectory()
    {
        var root = CreateTempDirectory();
        try
        {
            var targetDir = Path.Combine(root, "Movie", "trailers");
            Directory.CreateDirectory(targetDir);

            var sourcePath = Path.Combine(targetDir, ".temp-trailer.mkv");
            var targetPath = Path.Combine(targetDir, "Trailer.mkv");
            await File.WriteAllTextAsync(sourcePath, "same-dir-bytes");

            await TrailerPathHelper.AtomicPlaceFileAsync(sourcePath, targetPath, CancellationToken.None);

            Assert.Equal("same-dir-bytes", await File.ReadAllTextAsync(targetPath));
            Assert.False(File.Exists(sourcePath));
            Assert.Empty(Directory.GetFiles(targetDir, "*.tmp"));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task CopyProfileSkipsFfprobeAndUsesStreamCopy()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                WriteFakeFfmpegOutput(req.Arguments, "copied-mkv");
                return OkResult();
            });

            var service = CreateService(runner);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.Copy),
                CancellationToken.None);

            var call = Assert.Single(runner.Requests);
            Assert.Equal("ffmpeg", call.Executable);
            AssertSequenceContains(call.Arguments, "-map", "0");
            AssertSequenceContains(call.Arguments, "-c", "copy");
            Assert.DoesNotContain("-hwaccel", call.Arguments);
            Assert.Equal("copied-mkv", await File.ReadAllTextAsync(targetPath));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task ConvertAndPlaceAsync_DebugModeEnabled_LogsFfmpegCommandLineAtInformationLevel()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                WriteFakeFfmpegOutput(req.Arguments, "copied-mkv");
                return OkResult();
            });

            var logger = new RecordingLogger<TrailerConvertService>();
            var service = new TrailerConvertService(runner, logger);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.Copy, debugMode: true),
                CancellationToken.None);

            Assert.Contains(
                logger.Entries,
                entry => entry.Level == LogLevel.Information
                    && entry.Message.Contains("Executing ffmpeg", StringComparison.Ordinal)
                    && entry.Message.Contains("-c copy", StringComparison.Ordinal));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task ConvertAndPlaceAsync_DebugModeDisabled_DoesNotLogFfmpegCommandLineAtInformationLevel()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                WriteFakeFfmpegOutput(req.Arguments, "copied-mkv");
                return OkResult();
            });

            var logger = new RecordingLogger<TrailerConvertService>();
            var service = new TrailerConvertService(runner, logger);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.Copy, debugMode: false),
                CancellationToken.None);

            Assert.DoesNotContain(
                logger.Entries,
                entry => entry.Level == LogLevel.Information
                    && entry.Message.Contains("Executing ffmpeg", StringComparison.Ordinal));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Theory]
    [InlineData(TranscodeProfile.HevcEac3, "aac", new[] { "-c:a", "eac3", "-b:a", "640k", "-strict", "experimental" })]
    [InlineData(TranscodeProfile.HevcEac3, "eac3", new[] { "-c:a", "copy" })]
    [InlineData(TranscodeProfile.HevcEac3, "ac3", new[] { "-c:a", "copy" })]
    [InlineData(TranscodeProfile.HevcAc3, "aac", new[] { "-c:a", "ac3", "-b:a", "640k" })]
    [InlineData(TranscodeProfile.HevcAc3, "ac3", new[] { "-c:a", "copy" })]
    [InlineData(TranscodeProfile.HevcAc3, "eac3", new[] { "-c:a", "ac3", "-b:a", "640k" })]
    public async Task TranscodeProfileUsesAudioCopyOptimizationWhenCompatible(
        TranscodeProfile profile,
        string probedCodec,
        string[] expectedAudioArgs)
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return OkResult(stdout: probedCodec + "\n");
                }

                WriteFakeFfmpegOutput(req.Arguments, "transcoded");
                return OkResult();
            });

            var service = CreateService(runner);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: profile),
                CancellationToken.None);

            Assert.Equal(2, runner.Requests.Count);
            Assert.Equal("ffprobe", runner.Requests[0].Executable);
            var ffmpegArgs = runner.Requests[1].Arguments;
            AssertSequenceContains(ffmpegArgs, expectedAudioArgs);
            AssertSequenceContains(ffmpegArgs, "-c:v", "libx265");
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task MissingOrFailingFfprobeDoesNotBlockConversion()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable.EndsWith("ffprobe", StringComparison.Ordinal))
                {
                    throw new ExternalToolException("ffprobe missing")
                    {
                        ToolName = "ffprobe",
                        IsMissingExecutable = true,
                        ExitCode = null,
                    };
                }

                WriteFakeFfmpegOutput(req.Arguments, "transcoded-without-probe");
                return OkResult();
            });

            var service = CreateService(runner);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcEac3, ffmpegPath: "/custom/bin/ffmpeg"),
                CancellationToken.None);

            Assert.Equal(2, runner.Requests.Count);
            Assert.Equal(Path.Combine("/custom/bin", "ffprobe"), runner.Requests[0].Executable);
            Assert.Equal("/custom/bin/ffmpeg", runner.Requests[1].Executable);
            AssertSequenceContains(runner.Requests[1].Arguments, "-c:a", "eac3", "-b:a", "640k");
            Assert.Equal("transcoded-without-probe", await File.ReadAllTextAsync(targetPath));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Theory]
    [InlineData(HardwareAcceleration.Nvenc, new[] { "-hwaccel", "cuda" }, new[] { "-c:v", "hevc_nvenc", "-preset", "p4", "-cq", "20", "-pix_fmt", "yuv420p" })]
    [InlineData(HardwareAcceleration.Qsv, new[] { "-hwaccel", "qsv" }, new[] { "-c:v", "hevc_qsv", "-global_quality", "20" })]
    [InlineData(HardwareAcceleration.Vaapi, new[] { "-hwaccel", "vaapi", "-hwaccel_output_format", "vaapi" }, new[] { "-c:v", "hevc_vaapi", "-qp", "20" })]
    public async Task HardwareAccelerationEmitsExpectedFlagsAndFallsBackToCpuOnFailure(
        HardwareAcceleration hwAccel,
        string[] expectedHwInputFlags,
        string[] expectedHwVideoFlags)
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var ffmpegAttempts = 0;

            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return OkResult(stdout: "aac\n");
                }

                ffmpegAttempts++;
                if (ffmpegAttempts == 1)
                {
                    WriteFakeFfmpegOutput(req.Arguments, "partial-bad");
                    return FailResult(1, "Cannot init hardware device");
                }

                WriteFakeFfmpegOutput(req.Arguments, "cpu-fallback-ok");
                return OkResult();
            });

            var service = CreateService(runner);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcEac3, hwAccel: hwAccel),
                CancellationToken.None);

            Assert.Equal(3, runner.Requests.Count);
            AssertSequenceContains(runner.Requests[1].Arguments, expectedHwInputFlags);
            AssertSequenceContains(runner.Requests[1].Arguments, expectedHwVideoFlags);
            AssertSequenceContains(runner.Requests[2].Arguments, "-c:v", "libx265");
            Assert.DoesNotContain("-hwaccel", runner.Requests[2].Arguments);
            Assert.Equal("cpu-fallback-ok", await File.ReadAllTextAsync(targetPath));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task HevcEac3FallsBackToHevcAc3WhenStderrMentionsEac3()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var ffmpegAttempts = 0;

            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return OkResult(stdout: "aac\n");
                }

                ffmpegAttempts++;
                if (ffmpegAttempts == 1)
                {
                    return FailResult(1, "Unknown encoder 'eac3' or unsupported channel layout");
                }

                WriteFakeFfmpegOutput(req.Arguments, "ac3-fallback-ok");
                return OkResult();
            });

            var service = CreateService(runner);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcEac3, hwAccel: HardwareAcceleration.None),
                CancellationToken.None);

            Assert.Equal(3, runner.Requests.Count);
            AssertSequenceContains(runner.Requests[1].Arguments, "-c:a", "eac3");
            AssertSequenceContains(runner.Requests[2].Arguments, "-c:a", "ac3", "-b:a", "640k");
            Assert.Equal("ac3-fallback-ok", await File.ReadAllTextAsync(targetPath));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task MissingFfmpegPropagatesWithoutFallbackRetries()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return OkResult(stdout: "aac\n");
                }

                throw new ExternalToolException("ffmpeg not found")
                {
                    ToolName = "ffmpeg",
                    IsMissingExecutable = true,
                    ExitCode = null,
                };
            });

            var service = CreateService(runner);
            var ex = await Assert.ThrowsAsync<ExternalToolException>(() => service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcEac3, hwAccel: HardwareAcceleration.Nvenc),
                CancellationToken.None));

            Assert.True(ex.IsMissingExecutable);
            Assert.Equal(2, runner.Requests.Count);
            Assert.False(File.Exists(targetPath));
            Assert.Empty(Directory.GetFiles(tempDir));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task FailedConversionCleansUpTempOutputFile()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return OkResult(stdout: "aac\n");
                }

                WriteFakeFfmpegOutput(req.Arguments, "broken-partial-output");
                return FailResult(2, "generic muxer failure");
            });

            var service = CreateService(runner);
            var ex = await Assert.ThrowsAsync<ExternalToolException>(() => service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcAc3, hwAccel: HardwareAcceleration.None),
                CancellationToken.None));

            Assert.Equal(2, ex.ExitCode);
            Assert.False(ex.IsMissingExecutable);
            Assert.False(File.Exists(targetPath));
            Assert.Empty(Directory.GetFiles(tempDir));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task MissingInputFileThrowsFileNotFoundException()
    {
        var root = CreateTempDirectory();
        try
        {
            var tempDir = Path.Combine(root, "temp");
            var targetPath = Path.Combine(root, "trailers", "Trailer.mkv");
            var runner = new StubProcessRunner(_ => throw new InvalidOperationException("Should not run process."));
            var service = CreateService(runner);

            await Assert.ThrowsAsync<FileNotFoundException>(() => service.ConvertAndPlaceAsync(
                new TrailerConvertRequest
                {
                    InputPath = Path.Combine(root, "does-not-exist.mp4"),
                    TargetPath = targetPath,
                    TempDirectory = tempDir,
                },
                CreateConfig(),
                CancellationToken.None));

            Assert.Empty(runner.Requests);
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task Eac3FailureWithHardwareAccelerationPreservesHardwareAcceleration()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var ffmpegAttempts = 0;

            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return OkResult(stdout: "aac\n");
                }

                ffmpegAttempts++;
                if (ffmpegAttempts == 1)
                {
                    return FailResult(1, "Unknown encoder 'eac3'");
                }

                WriteFakeFfmpegOutput(req.Arguments, "hw-ac3-ok");
                return OkResult();
            });

            var service = CreateService(runner);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcEac3, hwAccel: HardwareAcceleration.Nvenc),
                CancellationToken.None);

            Assert.Equal(3, runner.Requests.Count);
            AssertSequenceContains(runner.Requests[2].Arguments, "-hwaccel", "cuda");
            AssertSequenceContains(runner.Requests[2].Arguments, "-c:v", "hevc_nvenc");
            AssertSequenceContains(runner.Requests[2].Arguments, "-c:a", "ac3");
            Assert.Equal("hw-ac3-ok", await File.ReadAllTextAsync(targetPath));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task CombinedFallbackHwThenEac3ToCpuAc3Succeeds()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var ffmpegAttempts = 0;

            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return OkResult(stdout: "aac\n");
                }

                ffmpegAttempts++;
                if (ffmpegAttempts == 1)
                {
                    return FailResult(1, "Cannot load libcuda.so.1");
                }

                if (ffmpegAttempts == 2)
                {
                    return FailResult(1, "Unknown encoder 'eac3'");
                }

                WriteFakeFfmpegOutput(req.Arguments, "cpu-ac3-ok");
                return OkResult();
            });

            var service = CreateService(runner);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcEac3, hwAccel: HardwareAcceleration.Nvenc),
                CancellationToken.None);

            Assert.Equal(4, runner.Requests.Count);
            AssertSequenceContains(runner.Requests[3].Arguments, "-c:v", "libx265");
            AssertSequenceContains(runner.Requests[3].Arguments, "-c:a", "ac3");
            Assert.Equal("cpu-ac3-ok", await File.ReadAllTextAsync(targetPath));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task Eac3InFilePathDoesNotTriggerFalseAc3Fallback()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return OkResult(stdout: "aac\n");
                }

                return FailResult(1, "/media/movies/Matrix_eac3/trailer.mkv: Permission denied");
            });

            var service = CreateService(runner);
            await Assert.ThrowsAsync<ExternalToolException>(() => service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcEac3, hwAccel: HardwareAcceleration.None),
                CancellationToken.None));

            Assert.Equal(2, runner.Requests.Count);
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task DebugModeAndCopyWithHwAccelProduceExpectedFlags()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                WriteFakeFfmpegOutput(req.Arguments, "copied");
                return OkResult();
            });

            var service = CreateService(runner);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.Copy, hwAccel: HardwareAcceleration.Vaapi, debugMode: true),
                CancellationToken.None);

            var call = Assert.Single(runner.Requests);
            AssertSequenceContains(call.Arguments, "-loglevel", "warning");
            Assert.DoesNotContain("-hwaccel", call.Arguments);
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task FfprobeNonZeroOrTimeoutDoesNotBlockConversion()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return new ProcessExecutionResult
                    {
                        ExitCode = -1,
                        StandardOutput = string.Empty,
                        StandardError = string.Empty,
                        Duration = TimeSpan.FromSeconds(30),
                        TimedOut = true,
                    };
                }

                WriteFakeFfmpegOutput(req.Arguments, "ok");
                return OkResult();
            });

            var service = CreateService(runner);
            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcEac3),
                CancellationToken.None);

            Assert.Equal(2, runner.Requests.Count);
            AssertSequenceContains(runner.Requests[1].Arguments, "-c:a", "eac3");
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task FfmpegTimeoutThrowsAndCleansTempOutputFile()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return OkResult(stdout: "aac\n");
                }

                WriteFakeFfmpegOutput(req.Arguments, "partial");
                return new ProcessExecutionResult
                {
                    ExitCode = -1,
                    StandardOutput = string.Empty,
                    StandardError = string.Empty,
                    Duration = TimeSpan.FromMinutes(20),
                    TimedOut = true,
                };
            });

            var service = CreateService(runner);
            await Assert.ThrowsAsync<ExternalToolException>(() => service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcAc3),
                CancellationToken.None));

            Assert.False(File.Exists(targetPath));
            Assert.Empty(Directory.GetFiles(tempDir));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task AtomicPlaceFileAsyncCancellationCleansUpSiblingTempFile()
    {
        var root = CreateTempDirectory();
        try
        {
            var sourcePath = Path.Combine(root, "source.mkv");
            await File.WriteAllTextAsync(sourcePath, "payload");
            var targetDir = Path.Combine(root, "Movie", "trailers");
            var targetPath = Path.Combine(targetDir, "Trailer.mkv");

            using var cts = new CancellationTokenSource();
            await cts.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                TrailerPathHelper.AtomicPlaceFileAsync(sourcePath, targetPath, cts.Token));

            Assert.True(File.Exists(sourcePath));
            Assert.False(File.Exists(targetPath));
            Assert.Empty(Directory.GetFiles(targetDir));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task CancellationDuringConversionCleansUpTempOutputFile()
    {
        var root = CreateTempDirectory();
        try
        {
            var (inputPath, targetPath, tempDir) = await CreateTestPathsAsync(root);
            using var cts = new CancellationTokenSource();
            var runner = new StubProcessRunner(req =>
            {
                if (req.Executable == "ffprobe")
                {
                    return OkResult(stdout: "aac\n");
                }

                WriteFakeFfmpegOutput(req.Arguments, "partial");
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            });

            var service = CreateService(runner);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = targetPath, TempDirectory = tempDir },
                CreateConfig(),
                cts.Token));

            Assert.Empty(Directory.GetFiles(tempDir));
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    [Fact]
    public async Task RealFfmpegSmokeTestProducesPlayableHevcEac3AndCopyOutputs()
    {
        if (!File.Exists("/usr/bin/ffmpeg"))
        {
            return;
        }

        var root = CreateTempDirectory();
        try
        {
            var runner = new ProcessRunner(TimeProvider.System);
            var tempDir = Path.Combine(root, "temp");
            var inputPath = Path.Combine(root, "source.mkv");
            var hevcTarget = Path.Combine(root, "Movie1", "trailers", "Trailer.mkv");
            var copyTarget = Path.Combine(root, "Movie2", "trailers", "Trailer.mkv");

            var generateResult = await runner.RunAsync(
                new ProcessExecutionRequest
                {
                    Executable = "/usr/bin/ffmpeg",
                    Arguments =
                    [
                        "-y",
                        "-nostdin",
                        "-hide_banner",
                        "-loglevel",
                        "error",
                        "-f",
                        "lavfi",
                        "-i",
                        "color=c=black:s=160x90:d=1",
                        "-f",
                        "lavfi",
                        "-i",
                        "sine=frequency=440:duration=1",
                        "-c:v",
                        "libx264",
                        "-c:a",
                        "aac",
                        inputPath,
                    ],
                    Timeout = TimeSpan.FromSeconds(30),
                },
                CancellationToken.None);

            Assert.Equal(0, generateResult.ExitCode);

            var service = new TrailerConvertService(runner, NullLogger<TrailerConvertService>.Instance);

            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = hevcTarget, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.HevcEac3, ffmpegPath: "/usr/bin/ffmpeg"),
                CancellationToken.None);

            await service.ConvertAndPlaceAsync(
                new TrailerConvertRequest { InputPath = inputPath, TargetPath = copyTarget, TempDirectory = tempDir },
                CreateConfig(profile: TranscodeProfile.Copy, ffmpegPath: "/usr/bin/ffmpeg"),
                CancellationToken.None);

            Assert.True(new FileInfo(hevcTarget).Length > 0);
            Assert.True(new FileInfo(copyTarget).Length > 0);
            Assert.Empty(Directory.GetFiles(tempDir));

            var probeResult = await runner.RunAsync(
                new ProcessExecutionRequest
                {
                    Executable = "/usr/bin/ffprobe",
                    Arguments =
                    [
                        "-v",
                        "error",
                        "-show_entries",
                        "stream=codec_name",
                        "-of",
                        "default=noprint_wrappers=1:nokey=1",
                        hevcTarget,
                    ],
                    Timeout = TimeSpan.FromSeconds(15),
                },
                CancellationToken.None);

            Assert.Equal(0, probeResult.ExitCode);
            Assert.Contains("hevc", probeResult.StandardOutput, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("eac3", probeResult.StandardOutput, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectorySafe(root);
        }
    }

    private static TrailerConvertService CreateService(IProcessRunner runner)
    {
        return new TrailerConvertService(runner, NullLogger<TrailerConvertService>.Instance);
    }

    private static PluginConfigurationSnapshot CreateConfig(
        TranscodeProfile profile = TranscodeProfile.HevcEac3,
        HardwareAcceleration hwAccel = HardwareAcceleration.None,
        string? ffmpegPath = null,
        bool debugMode = false)
    {
        return new PluginConfigurationSnapshot
        {
            TranscodeProfile = profile,
            HardwareAcceleration = hwAccel,
            FfmpegPath = ffmpegPath,
            DebugMode = debugMode,
        };
    }

    private static async Task<(string InputPath, string TargetPath, string TempDir)> CreateTestPathsAsync(string root)
    {
        var inputPath = Path.Combine(root, "input.mp4");
        await File.WriteAllTextAsync(inputPath, "fake-input-video");

        var tempDir = Path.Combine(root, "temp");
        var targetPath = Path.Combine(root, "Movie", "trailers", "Trailer.mkv");

        return (inputPath, targetPath, tempDir);
    }

    private static void WriteFakeFfmpegOutput(IReadOnlyList<string> args, string content)
    {
        var outputPath = args[^1];
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(outputPath, content);
    }

    private static ProcessExecutionResult OkResult(string stdout = "")
    {
        return new ProcessExecutionResult
        {
            ExitCode = 0,
            StandardOutput = stdout,
            StandardError = string.Empty,
            Duration = TimeSpan.FromMilliseconds(10),
            TimedOut = false,
        };
    }

    private static ProcessExecutionResult FailResult(int exitCode, string stderr)
    {
        return new ProcessExecutionResult
        {
            ExitCode = exitCode,
            StandardOutput = string.Empty,
            StandardError = stderr,
            Duration = TimeSpan.FromMilliseconds(10),
            TimedOut = false,
        };
    }

    private static void AssertSequenceContains(IReadOnlyList<string> args, params string[] expectedSubsequence)
    {
        for (var i = 0; i <= args.Count - expectedSubsequence.Length; i++)
        {
            var matched = true;
            for (var j = 0; j < expectedSubsequence.Length; j++)
            {
                if (!string.Equals(args[i + j], expectedSubsequence[j], StringComparison.Ordinal))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                return;
            }
        }

        Assert.Fail($"Expected sequence [{string.Join(", ", expectedSubsequence)}] in [{string.Join(", ", args)}].");
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"localtrailers-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectorySafe(string path)
    {
        if (Directory.Exists(path))
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class StubProcessRunner : IProcessRunner
    {
        private readonly Func<ProcessExecutionRequest, ProcessExecutionResult> _handler;

        public StubProcessRunner(Func<ProcessExecutionRequest, ProcessExecutionResult> handler)
        {
            _handler = handler;
        }

        public List<ProcessExecutionRequest> Requests { get; } = new();

        public Task<ProcessExecutionResult> RunAsync(
            ProcessExecutionRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_handler(request));
        }
    }
}
