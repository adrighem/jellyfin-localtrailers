using System;

namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Result produced by executing an external tool process.
/// </summary>
public sealed record ProcessExecutionResult
{
    /// <summary>
    /// Gets the process exit code, or -1 when terminated due to timeout.
    /// </summary>
    public required int ExitCode { get; init; }

    /// <summary>
    /// Gets the captured standard output, bounded by the request limit.
    /// </summary>
    public required string StandardOutput { get; init; }

    /// <summary>
    /// Gets the captured standard error, bounded by the request limit.
    /// </summary>
    public required string StandardError { get; init; }

    /// <summary>
    /// Gets the elapsed execution duration.
    /// </summary>
    public required TimeSpan Duration { get; init; }

    /// <summary>
    /// Gets a value indicating whether the process exceeded its configured timeout.
    /// </summary>
    public bool TimedOut { get; init; }
}
