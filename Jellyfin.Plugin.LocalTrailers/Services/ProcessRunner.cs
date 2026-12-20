using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Models;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Executes external processes using <see cref="Process"/> without shell interpretation.
/// </summary>
public sealed class ProcessRunner : IProcessRunner
{
    private const int ReadBufferSize = 4096;

    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProcessRunner"/> class.
    /// </summary>
    /// <param name="timeProvider">Time provider used for timeout and duration tracking.</param>
    public ProcessRunner(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public async Task<ProcessExecutionResult> RunAsync(
        ProcessExecutionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Executable))
        {
            throw new ArgumentException("Executable must not be null or whitespace.", nameof(request));
        }

        ArgumentNullException.ThrowIfNull(request.Arguments);
        if (request.Timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(request), request.Timeout, "Timeout must be greater than zero.");
        }

        if (request.MaxCapturedOutputChars < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.MaxCapturedOutputChars,
                "MaxCapturedOutputChars must be non-negative.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        var startInfo = new ProcessStartInfo
        {
            FileName = request.Executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        if (!string.IsNullOrWhiteSpace(request.WorkingDirectory))
        {
            startInfo.WorkingDirectory = request.WorkingDirectory;
        }

        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        var startedAt = _timeProvider.GetTimestamp();

        try
        {
            if (!process.Start())
            {
                throw new ExternalToolException($"Failed to start external tool '{request.Executable}'.")
                {
                    ToolName = request.Executable,
                };
            }
        }
        catch (Win32Exception ex)
        {
            throw new ExternalToolException($"External tool '{request.Executable}' could not be started: {ex.Message}", ex)
            {
                ToolName = request.Executable,
                IsMissingExecutable = true,
            };
        }
        catch (FileNotFoundException ex)
        {
            throw new ExternalToolException($"External tool '{request.Executable}' was not found: {ex.Message}", ex)
            {
                ToolName = request.Executable,
                IsMissingExecutable = true,
            };
        }

        using var timeoutCts = new CancellationTokenSource(request.Timeout, _timeProvider);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        var stdoutTask = ReadBoundedAsync(process.StandardOutput, request.MaxCapturedOutputChars, linkedCts.Token);
        var stderrTask = ReadBoundedAsync(process.StandardError, request.MaxCapturedOutputChars, linkedCts.Token);

        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            timedOut = true;
            TryKillProcessTree(process);
        }
        catch (OperationCanceledException)
        {
            TryKillProcessTree(process);
            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            throw;
        }

        var outputs = await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
        var duration = _timeProvider.GetElapsedTime(startedAt);

        if (timedOut)
        {
            return new ProcessExecutionResult
            {
                ExitCode = -1,
                StandardOutput = outputs[0],
                StandardError = outputs[1],
                Duration = duration,
                TimedOut = true,
            };
        }

        return new ProcessExecutionResult
        {
            ExitCode = process.ExitCode,
            StandardOutput = outputs[0],
            StandardError = outputs[1],
            Duration = duration,
            TimedOut = false,
        };
    }

    private static async Task<string> ReadBoundedAsync(
        StreamReader reader,
        int maxCapturedChars,
        CancellationToken cancellationToken)
    {
        var buffer = new char[ReadBufferSize];
        var builder = new StringBuilder();
        var remaining = maxCapturedChars;

        try
        {
            while (true)
            {
                var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                if (remaining > 0)
                {
                    var toAppend = Math.Min(read, remaining);
                    builder.Append(buffer, 0, toAppend);
                    remaining -= toAppend;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Return whatever output was captured before timeout or cancellation.
        }

        return builder.ToString();
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Process already exited.
        }
        catch (Win32Exception)
        {
            // Process could not be terminated or already exited.
        }
        catch (NotSupportedException)
        {
            // Process termination not supported for this handle.
        }
    }
}
