using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Converts trailer media files via <c>ffmpeg</c> and places the output atomically.
/// </summary>
public sealed class TrailerConvertService : ITrailerConvertService
{
    private const int MaxCapturedOutputChars = 256 * 1024;
    private const int MaxSanitizedErrorLength = 500;

    private static readonly TimeSpan FfprobeTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FfmpegTimeout = TimeSpan.FromMinutes(20);

    private readonly IProcessRunner _processRunner;
    private readonly ILogger<TrailerConvertService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerConvertService"/> class.
    /// </summary>
    /// <param name="processRunner">External process runner.</param>
    /// <param name="logger">Logger instance.</param>
    public TrailerConvertService(IProcessRunner processRunner, ILogger<TrailerConvertService> logger)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <inheritdoc />
    public async Task ConvertAndPlaceAsync(
        TrailerConvertRequest request,
        PluginConfigurationSnapshot config,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.InputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TargetPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.TempDirectory);

        if (!File.Exists(request.InputPath))
        {
            throw new FileNotFoundException("Input trailer file was not found.", request.InputPath);
        }

        Directory.CreateDirectory(request.TempDirectory);

        var ffmpegExecutable = ResolveFfmpegExecutable(config.FfmpegPath);
        var ffprobeExecutable = ResolveFfprobeExecutable(ffmpegExecutable);

        string? sourceAudioCodec = null;
        if (config.TranscodeProfile != TranscodeProfile.Copy)
        {
            sourceAudioCodec = await ProbeFirstAudioCodecAsync(
                ffprobeExecutable,
                request.InputPath,
                cancellationToken).ConfigureAwait(false);
        }

        var tempOutputPath = Path.Combine(
            request.TempDirectory,
            $"convert-{Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)}.mkv");

        try
        {
            await ExecuteFfmpegWithFallbacksAsync(
                ffmpegExecutable,
                request.InputPath,
                tempOutputPath,
                config.TranscodeProfile,
                config.HardwareAcceleration,
                sourceAudioCodec,
                config.DebugMode,
                cancellationToken).ConfigureAwait(false);

            await TrailerPathHelper.AtomicPlaceFileAsync(
                tempOutputPath,
                request.TargetPath,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            TryDeleteFile(tempOutputPath);
        }
    }

    internal static IReadOnlyList<string> BuildFfmpegArguments(
        string inputPath,
        string outputPath,
        TranscodeProfile profile,
        HardwareAcceleration hwAccel,
        string? sourceAudioCodec,
        bool debugMode)
    {
        var args = new List<string>
        {
            "-y",
            "-nostdin",
            "-hide_banner",
            "-loglevel",
            debugMode ? "warning" : "error",
        };

        if (profile != TranscodeProfile.Copy)
        {
            AddHardwareInputArguments(args, hwAccel);
        }

        args.Add("-i");
        args.Add(inputPath);

        if (profile == TranscodeProfile.Copy)
        {
            args.Add("-map");
            args.Add("0");
            args.Add("-c");
            args.Add("copy");
        }
        else
        {
            args.Add("-map");
            args.Add("0:v:0");
            args.Add("-map");
            args.Add("0:a:0?");

            AddVideoEncoderArguments(args, hwAccel);
            AddAudioEncoderArguments(args, profile, sourceAudioCodec);
        }

        args.Add("-f");
        args.Add("matroska");
        args.Add(outputPath);

        return args;
    }

    private static string ResolveFfmpegExecutable(string? configuredPath)
    {
        return string.IsNullOrWhiteSpace(configuredPath) ? "ffmpeg" : configuredPath;
    }

    private static string ResolveFfprobeExecutable(string ffmpegExecutable)
    {
        if (ffmpegExecutable.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            ffmpegExecutable.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
        {
            var directory = Path.GetDirectoryName(ffmpegExecutable);
            if (!string.IsNullOrEmpty(directory))
            {
                return Path.Combine(directory, "ffprobe" + Path.GetExtension(ffmpegExecutable));
            }
        }

        return "ffprobe";
    }

    private static void AddHardwareInputArguments(List<string> args, HardwareAcceleration hwAccel)
    {
        switch (hwAccel)
        {
            case HardwareAcceleration.Nvenc:
                args.Add("-hwaccel");
                args.Add("cuda");
                break;
            case HardwareAcceleration.Qsv:
                args.Add("-hwaccel");
                args.Add("qsv");
                break;
            case HardwareAcceleration.Vaapi:
                args.Add("-hwaccel");
                args.Add("vaapi");
                args.Add("-hwaccel_output_format");
                args.Add("vaapi");
                break;
            case HardwareAcceleration.None:
                break;
        }
    }

    private static void AddVideoEncoderArguments(List<string> args, HardwareAcceleration hwAccel)
    {
        switch (hwAccel)
        {
            case HardwareAcceleration.Nvenc:
                args.Add("-c:v");
                args.Add("hevc_nvenc");
                args.Add("-preset");
                args.Add("p4");
                args.Add("-cq");
                args.Add("20");
                args.Add("-pix_fmt");
                args.Add("yuv420p");
                break;
            case HardwareAcceleration.Qsv:
                args.Add("-c:v");
                args.Add("hevc_qsv");
                args.Add("-global_quality");
                args.Add("20");
                break;
            case HardwareAcceleration.Vaapi:
                args.Add("-c:v");
                args.Add("hevc_vaapi");
                args.Add("-qp");
                args.Add("20");
                break;
            default:
                args.Add("-c:v");
                args.Add("libx265");
                args.Add("-preset");
                args.Add("medium");
                args.Add("-crf");
                args.Add("20");
                args.Add("-pix_fmt");
                args.Add("yuv420p");
                break;
        }
    }

    private static void AddAudioEncoderArguments(
        List<string> args,
        TranscodeProfile profile,
        string? sourceAudioCodec)
    {
        switch (profile)
        {
            case TranscodeProfile.HevcEac3:
                if (string.Equals(sourceAudioCodec, "eac3", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(sourceAudioCodec, "ac3", StringComparison.OrdinalIgnoreCase))
                {
                    args.Add("-c:a");
                    args.Add("copy");
                }
                else
                {
                    args.Add("-c:a");
                    args.Add("eac3");
                    args.Add("-b:a");
                    args.Add("640k");
                    args.Add("-strict");
                    args.Add("experimental");
                }

                break;

            case TranscodeProfile.HevcAc3:
                if (string.Equals(sourceAudioCodec, "ac3", StringComparison.OrdinalIgnoreCase))
                {
                    args.Add("-c:a");
                    args.Add("copy");
                }
                else
                {
                    args.Add("-c:a");
                    args.Add("ac3");
                    args.Add("-b:a");
                    args.Add("640k");
                }

                break;
        }
    }

    private static string? ParseFirstLine(string? standardOutput)
    {
        if (string.IsNullOrWhiteSpace(standardOutput))
        {
            return null;
        }

        using var reader = new StringReader(standardOutput);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }

        return null;
    }

    private static bool HasNonEmptyOutput(string path)
    {
        var info = new FileInfo(path);
        return info.Exists && info.Length > 0;
    }

    private static bool IsEac3EncoderError(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (text.Contains("Unknown encoder 'eac3'", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Encoder (codec eac3) not found", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return text.Contains("eac3", StringComparison.OrdinalIgnoreCase) &&
            (text.Contains("encoder", StringComparison.OrdinalIgnoreCase) ||
             text.Contains("experimental", StringComparison.OrdinalIgnoreCase));
    }

    private static string SanitizeErrorMessage(string? stderr, bool timedOut, int? exitCode)
    {
        if (timedOut)
        {
            return "ffmpeg conversion timed out.";
        }

        if (!string.IsNullOrWhiteSpace(stderr))
        {
            var flattened = stderr
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Trim();

            if (flattened.Length > MaxSanitizedErrorLength)
            {
                flattened = flattened[..MaxSanitizedErrorLength];
            }

            return $"ffmpeg conversion failed with exit code {exitCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}: {flattened}";
        }

        return $"ffmpeg conversion failed with exit code {exitCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}.";
    }

    private static void TryDeleteFile(string path)
    {
        if (!File.Exists(path))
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

    private async Task<string?> ProbeFirstAudioCodecAsync(
        string ffprobeExecutable,
        string inputPath,
        CancellationToken cancellationToken)
    {
        var request = new ProcessExecutionRequest
        {
            Executable = ffprobeExecutable,
            Arguments =
            [
                "-v",
                "error",
                "-select_streams",
                "a:0",
                "-show_entries",
                "stream=codec_name",
                "-of",
                "default=noprint_wrappers=1:nokey=1",
                inputPath,
            ],
            Timeout = FfprobeTimeout,
            MaxCapturedOutputChars = MaxCapturedOutputChars,
        };

        try
        {
            var result = await _processRunner.RunAsync(request, cancellationToken).ConfigureAwait(false);
            if (result.TimedOut || result.ExitCode != 0)
            {
                _logger.LogDebug(
                    "ffprobe failed for {InputPath} with exit code {ExitCode} (TimedOut={TimedOut}); proceeding without source audio codec optimization.",
                    inputPath,
                    result.ExitCode,
                    result.TimedOut);
                return null;
            }

            return ParseFirstLine(result.StandardOutput);
        }
        catch (ExternalToolException ex)
        {
            _logger.LogDebug(
                ex,
                "ffprobe could not be executed for {InputPath}; proceeding without source audio codec optimization.",
                inputPath);
            return null;
        }
    }

    private async Task ExecuteFfmpegWithFallbacksAsync(
        string ffmpegExecutable,
        string inputPath,
        string tempOutputPath,
        TranscodeProfile initialProfile,
        HardwareAcceleration initialHwAccel,
        string? sourceAudioCodec,
        bool debugMode,
        CancellationToken cancellationToken)
    {
        var currentProfile = initialProfile;
        var currentHwAccel = initialHwAccel;

        while (true)
        {
            var attempt = await RunSingleFfmpegAttemptAsync(
                ffmpegExecutable,
                inputPath,
                tempOutputPath,
                currentProfile,
                currentHwAccel,
                sourceAudioCodec,
                debugMode,
                cancellationToken).ConfigureAwait(false);

            if (attempt.Succeeded)
            {
                return;
            }

            TryDeleteFile(tempOutputPath);

            if (currentProfile == TranscodeProfile.HevcEac3 && IsEac3EncoderError(attempt.ErrorText))
            {
                _logger.LogWarning(
                    "ffmpeg EAC3 encoding failed for {InputPath}; falling back to AC3.",
                    inputPath);
                currentProfile = TranscodeProfile.HevcAc3;
                continue;
            }

            if (currentHwAccel != HardwareAcceleration.None)
            {
                _logger.LogWarning(
                    "Hardware-accelerated ffmpeg conversion ({HardwareAcceleration}) failed for {InputPath}; falling back to CPU (libx265).",
                    currentHwAccel,
                    inputPath);
                currentHwAccel = HardwareAcceleration.None;
                continue;
            }

            throw new ExternalToolException(
                SanitizeErrorMessage(attempt.ErrorText, attempt.TimedOut, attempt.ExitCode))
            {
                ToolName = "ffmpeg",
                IsMissingExecutable = false,
                ExitCode = attempt.ExitCode,
            };
        }
    }

    private async Task<(bool Succeeded, int? ExitCode, bool TimedOut, string? ErrorText)> RunSingleFfmpegAttemptAsync(
        string ffmpegExecutable,
        string inputPath,
        string tempOutputPath,
        TranscodeProfile profile,
        HardwareAcceleration hwAccel,
        string? sourceAudioCodec,
        bool debugMode,
        CancellationToken cancellationToken)
    {
        var args = BuildFfmpegArguments(
            inputPath,
            tempOutputPath,
            profile,
            hwAccel,
            sourceAudioCodec,
            debugMode);

        if (debugMode)
        {
            // Information (not Debug) so DebugMode detail is visible in Jellyfin's stock
            // Information-level log (issue #7).
            _logger.LogInformation(
                "Executing ffmpeg: {Executable} {Arguments}",
                ffmpegExecutable,
                string.Join(' ', args));
        }

        var request = new ProcessExecutionRequest
        {
            Executable = ffmpegExecutable,
            Arguments = args,
            Timeout = FfmpegTimeout,
            MaxCapturedOutputChars = MaxCapturedOutputChars,
        };

        try
        {
            var result = await _processRunner.RunAsync(request, cancellationToken).ConfigureAwait(false);
            if (!result.TimedOut && result.ExitCode == 0 && HasNonEmptyOutput(tempOutputPath))
            {
                return (true, result.ExitCode, false, null);
            }

            var errorText = string.IsNullOrWhiteSpace(result.StandardError) && result.ExitCode == 0 && !result.TimedOut
                ? "ffmpeg exited 0 but produced no output file."
                : result.StandardError;

            return (false, result.ExitCode, result.TimedOut, errorText);
        }
        catch (ExternalToolException ex) when (!ex.IsMissingExecutable)
        {
            return (false, ex.ExitCode, false, ex.Message);
        }
    }
}
