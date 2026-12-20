using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Models;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Orchestrates discovery, downloading, conversion, state tracking, and library refresh for local trailers.
/// </summary>
public interface ITrailerPipeline
{
    /// <summary>
    /// Processes all eligible items across the configured libraries.
    /// </summary>
    /// <param name="force">When <c>true</c>, ignores prior state and existing trailer files.</param>
    /// <param name="progress">Optional progress reporter receiving completion percentage (0 to 100).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Summary of the pipeline run.</returns>
    Task<TrailerRunSummary> ProcessAllAsync(
        bool force,
        IProgress<double>? progress,
        CancellationToken cancellationToken);

    /// <summary>
    /// Processes all eligible items in the specified library.
    /// </summary>
    /// <param name="libraryId">Jellyfin library identifier.</param>
    /// <param name="force">When <c>true</c>, ignores prior state and existing trailer files.</param>
    /// <param name="progress">Optional progress reporter receiving completion percentage (0 to 100).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Summary of the pipeline run.</returns>
    Task<TrailerRunSummary> ProcessLibraryAsync(
        Guid libraryId,
        bool force,
        IProgress<double>? progress,
        CancellationToken cancellationToken);

    /// <summary>
    /// Processes a single Jellyfin media item.
    /// </summary>
    /// <param name="itemId">Jellyfin item identifier.</param>
    /// <param name="force">When <c>true</c>, ignores prior state and existing trailer files.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Summary of the pipeline run.</returns>
    Task<TrailerRunSummary> ProcessItemAsync(
        Guid itemId,
        bool force,
        CancellationToken cancellationToken);
}
