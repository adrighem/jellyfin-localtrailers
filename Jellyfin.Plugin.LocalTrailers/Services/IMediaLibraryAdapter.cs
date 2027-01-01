using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Models;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Abstracts Jellyfin library queries and metadata refresh operations for trailer processing.
/// </summary>
public interface IMediaLibraryAdapter
{
    /// <summary>
    /// Returns all eligible movies, series, and seasons across the configured libraries.
    /// </summary>
    /// <param name="enabledLibraries">Configured library IDs; empty means all libraries.</param>
    /// <returns>Eligible trailer target items.</returns>
    IReadOnlyList<TrailerTargetItem> GetEligibleItems(IReadOnlyList<string> enabledLibraries);

    /// <summary>
    /// Returns all eligible movies, series, and seasons belonging to a specific library.
    /// </summary>
    /// <param name="libraryId">Jellyfin library identifier.</param>
    /// <returns>Eligible trailer target items in the library.</returns>
    IReadOnlyList<TrailerTargetItem> GetLibraryItems(Guid libraryId);

    /// <summary>
    /// Resolves the display name of a library so log output can reference libraries by name.
    /// </summary>
    /// <param name="libraryId">Jellyfin library identifier.</param>
    /// <returns>The library name, or <c>null</c> when the library no longer exists.</returns>
    string? GetLibraryName(Guid libraryId);

    /// <summary>
    /// Resolves a single Jellyfin item by ID into a trailer target item, if supported.
    /// </summary>
    /// <param name="itemId">Jellyfin item identifier.</param>
    /// <returns>The mapped trailer target item, or <c>null</c> if missing or unsupported.</returns>
    TrailerTargetItem? GetItem(Guid itemId);

    /// <summary>
    /// Queues a low-priority metadata refresh for the specified item so Jellyfin discovers new local trailers.
    /// </summary>
    /// <param name="itemId">Jellyfin item identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous refresh request.</returns>
    Task RefreshItemAsync(Guid itemId, CancellationToken cancellationToken);
}
