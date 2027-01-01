using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Downloads YouTube trailer candidates using yt-dlp.
/// </summary>
public sealed partial class TrailerDownloadService : ITrailerDownloadService
{
    private const int MaxLogTailChars = 512;

    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(10);
    private static readonly string[] AllowedMediaExtensions = [".mkv", ".mp4", ".webm"];

    private readonly IProcessRunner _processRunner;
    private readonly ILogger<TrailerDownloadService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrailerDownloadService"/> class.
    /// </summary>
    /// <param name="processRunner">External process runner.</param>
    /// <param name="logger">Logger instance.</param>
    public TrailerDownloadService(
        IProcessRunner processRunner,
        ILogger<TrailerDownloadService> logger)
    {
        ArgumentNullException.ThrowIfNull(processRunner);
        ArgumentNullException.ThrowIfNull(logger);

        _processRunner = processRunner;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<string> DownloadAsync(
        TrailerCandidate candidate,
        string tempDirectory,
        PluginConfigurationSnapshot config,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentException.ThrowIfNullOrWhiteSpace(tempDirectory);
        ArgumentNullException.ThrowIfNull(config);

        if (string.IsNullOrEmpty(candidate.Key) || !ValidKeyRegex().IsMatch(candidate.Key))
        {
            throw new ArgumentException(
                "Trailer candidate key must match ^[A-Za-z0-9_-]{1,64}$.",
                nameof(candidate));
        }

        Directory.CreateDirectory(tempDirectory);

        var prefix = $"{candidate.Key}-{Guid.NewGuid().ToString("N")}";
        var executable = string.IsNullOrWhiteSpace(config.YtDlpPath) ? "yt-dlp" : config.YtDlpPath;
        var arguments = BuildArguments(candidate.Key, tempDirectory, prefix, config);

        if (config.DebugMode)
        {
            // Information (not Debug) so DebugMode detail is visible in Jellyfin's stock
            // Information-level log (issue #7).
            _logger.LogInformation(
                "Executing yt-dlp: {Executable} {Arguments}",
                executable,
                string.Join(' ', arguments));
        }

        var request = new ProcessExecutionRequest
        {
            Executable = executable,
            Arguments = arguments,
            WorkingDirectory = tempDirectory,
            Timeout = DownloadTimeout,
        };

        ProcessExecutionResult result;
        try
        {
            result = await _processRunner.RunAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            CleanupPrefixedFiles(tempDirectory, prefix);
            throw;
        }

        if (config.DebugMode)
        {
            _logger.LogInformation(
                "yt-dlp finished with exit code {ExitCode} in {DurationMs}ms (TimedOut={TimedOut}). Stdout tail: {StdoutTail}; Stderr tail: {StderrTail}",
                result.ExitCode,
                result.Duration.TotalMilliseconds,
                result.TimedOut,
                SanitizeAndTail(result.StandardOutput, MaxLogTailChars),
                SanitizeAndTail(result.StandardError, MaxLogTailChars));
        }

        if (result.TimedOut)
        {
            CleanupPrefixedFiles(tempDirectory, prefix);
            var stderrTail = SanitizeAndTail(result.StandardError, MaxLogTailChars);
            throw new ExternalToolException(
                $"yt-dlp timed out after {DownloadTimeout.TotalMinutes} minutes while downloading trailer '{candidate.Key}'. Stderr: {stderrTail}")
            {
                ToolName = executable,
                ExitCode = result.ExitCode,
            };
        }

        if (result.ExitCode != 0)
        {
            CleanupPrefixedFiles(tempDirectory, prefix);
            var stderrTail = SanitizeAndTail(result.StandardError, MaxLogTailChars);
            throw new ExternalToolException(
                $"yt-dlp failed with exit code {result.ExitCode} while downloading trailer '{candidate.Key}'. Stderr: {stderrTail}")
            {
                ToolName = executable,
                ExitCode = result.ExitCode,
            };
        }

        var outputPath = LocateOutputFile(tempDirectory, prefix);
        if (outputPath is null)
        {
            CleanupPrefixedFiles(tempDirectory, prefix);
            throw new ExternalToolException(
                $"yt-dlp exited with code 0 but did not produce a non-empty output file for trailer '{candidate.Key}'.")
            {
                ToolName = executable,
                ExitCode = result.ExitCode,
            };
        }

        return outputPath;
    }

    private static List<string> BuildArguments(
        string key,
        string tempDirectory,
        string prefix,
        PluginConfigurationSnapshot config)
    {
        var arguments = new List<string>
        {
            "--no-playlist",
            "--newline",
        };

        if (!config.DebugMode)
        {
            arguments.Add("--quiet");
        }

        arguments.Add("-f");
        arguments.Add("bv*+ba/b");
        arguments.Add("--merge-output-format");
        arguments.Add("mkv");

        if (!string.IsNullOrWhiteSpace(config.YtDlpCookiesFile))
        {
            arguments.Add("--cookies");
            arguments.Add(config.YtDlpCookiesFile);
        }

        arguments.Add("-o");
        arguments.Add(Path.Combine(tempDirectory, $"{prefix}.%(ext)s"));
        arguments.Add("--");
        arguments.Add($"https://www.youtube.com/watch?v={key}");

        return arguments;
    }

    private static string? LocateOutputFile(string tempDirectory, string prefix)
    {
        var preferredMkv = Path.Combine(tempDirectory, $"{prefix}.mkv");
        if (File.Exists(preferredMkv) && new FileInfo(preferredMkv).Length > 0)
        {
            return preferredMkv;
        }

        foreach (var candidatePath in Directory.EnumerateFiles(tempDirectory, $"{prefix}.*")
            .OrderBy(static path => path, StringComparer.Ordinal))
        {
            if (!IsAllowedMediaFile(candidatePath))
            {
                continue;
            }

            var info = new FileInfo(candidatePath);
            if (info.Exists && info.Length > 0)
            {
                return candidatePath;
            }
        }

        return null;
    }

    private static bool IsAllowedMediaFile(string path)
    {
        foreach (var extension in AllowedMediaExtensions)
        {
            if (path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void CleanupPrefixedFiles(string tempDirectory, string prefix)
    {
        if (!Directory.Exists(tempDirectory))
        {
            return;
        }

        try
        {
            foreach (var file in Directory.EnumerateFiles(tempDirectory, $"{prefix}.*"))
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // Best-effort cleanup.
                }
                catch (UnauthorizedAccessException)
                {
                    // Best-effort cleanup.
                }
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }

    private static string SanitizeAndTail(string? text, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "<empty>";
        }

        var start = text.Length > maxLength ? text.Length - maxLength : 0;
        var builder = new StringBuilder(text.Length - start);
        for (var i = start; i < text.Length; i++)
        {
            var ch = text[i];
            builder.Append(char.IsControl(ch) ? ' ' : ch);
        }

        var sanitized = builder.ToString().Trim();
        return sanitized.Length == 0 ? "<empty>" : sanitized;
    }

    [GeneratedRegex(@"^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidKeyRegex();
}
