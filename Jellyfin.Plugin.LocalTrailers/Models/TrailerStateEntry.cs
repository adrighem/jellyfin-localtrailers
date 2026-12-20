using System;
using Jellyfin.Plugin.LocalTrailers.Configuration;

namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Persisted state record for a processed media item.
/// </summary>
public sealed record TrailerStateEntry
{
    /// <summary>
    /// Gets the deterministic state key for the item.
    /// </summary>
    public required string StateKey { get; init; }

    /// <summary>
    /// Gets the Jellyfin item identifier.
    /// </summary>
    public required string ItemId { get; init; }

    /// <summary>
    /// Gets the Jellyfin library identifier.
    /// </summary>
    public required string LibraryId { get; init; }

    /// <summary>
    /// Gets the media item category.
    /// </summary>
    public required TrailerMediaKind MediaKind { get; init; }

    /// <summary>
    /// Gets the TMDB identifier for the item or parent series.
    /// </summary>
    public required string TmdbId { get; init; }

    /// <summary>
    /// Gets the optional season number when <see cref="MediaKind"/> is <see cref="TrailerMediaKind.Season"/>.
    /// </summary>
    public int? SeasonNumber { get; init; }

    /// <summary>
    /// Gets the display title of the item.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Gets the most recent processing status.
    /// </summary>
    public TrailerItemStatus Status { get; init; }

    /// <summary>
    /// Gets the selected trailer language code, if any.
    /// </summary>
    public string? Language { get; init; }

    /// <summary>
    /// Gets the transcode profile used, if any.
    /// </summary>
    public TranscodeProfile? Profile { get; init; }

    /// <summary>
    /// Gets the cumulative number of processing attempts.
    /// </summary>
    public int Attempts { get; init; }

    /// <summary>
    /// Gets the last recorded error message, if any.
    /// </summary>
    public string? LastError { get; init; }

    /// <summary>
    /// Gets the UTC timestamp of the last update.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; init; }
}
