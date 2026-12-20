using System;
using System.Collections.Generic;

namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Aggregate outcome summary for a trailer processing run.
/// </summary>
public sealed record TrailerRunSummary
{
    /// <summary>
    /// Gets the total number of items inspected during the run.
    /// </summary>
    public int Processed { get; init; }

    /// <summary>
    /// Gets the number of trailers successfully downloaded and converted.
    /// </summary>
    public int Downloaded { get; init; }

    /// <summary>
    /// Gets the number of items skipped.
    /// </summary>
    public int Skipped { get; init; }

    /// <summary>
    /// Gets the number of items that failed processing.
    /// </summary>
    public int Failed { get; init; }

    /// <summary>
    /// Gets a value indicating whether the run aborted early due to TMDB authentication failure.
    /// </summary>
    public bool AbortedOnAuthFailure { get; init; }

    /// <summary>
    /// Gets the list of error messages recorded during the run.
    /// </summary>
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
}
