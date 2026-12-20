using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Parameters for executing an external tool process.
/// </summary>
public sealed record ProcessExecutionRequest
{
    /// <summary>
    /// Gets the executable name or path to invoke.
    /// </summary>
    public required string Executable { get; init; }

    /// <summary>
    /// Gets the ordered command-line arguments passed directly without shell interpretation.
    /// </summary>
    public required IReadOnlyList<string> Arguments { get; init; }

    /// <summary>
    /// Gets the optional working directory for the process.
    /// </summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>
    /// Gets the maximum execution duration before the process is terminated.
    /// </summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Gets the maximum number of characters captured from each output stream.
    /// </summary>
    public int MaxCapturedOutputChars { get; init; } = 64 * 1024;
}
