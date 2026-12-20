using System;

namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Resolved Jellyfin library item targeted for trailer processing.
/// </summary>
public sealed record TrailerTargetItem
{
    /// <summary>
    /// Gets the Jellyfin item identifier.
    /// </summary>
    public required Guid ItemId { get; init; }

    /// <summary>
    /// Gets the Jellyfin library identifier.
    /// </summary>
    public required string LibraryId { get; init; }

    /// <summary>
    /// Gets the media item category.
    /// </summary>
    public required TrailerMediaKind MediaKind { get; init; }

    /// <summary>
    /// Gets the TMDB identifier, or null when missing.
    /// </summary>
    public string? TmdbId { get; init; }

    /// <summary>
    /// Gets the season number when <see cref="MediaKind"/> is <see cref="TrailerMediaKind.Season"/>.
    /// </summary>
    public int? SeasonNumber { get; init; }

    /// <summary>
    /// Gets the item title.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Gets the root media folder path where the trailer should be stored.
    /// </summary>
    public required string MediaFolderPath { get; init; }
}
