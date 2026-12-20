using System;

namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Filtered and ranked trailer candidate returned from TMDB discovery.
/// </summary>
public sealed record TrailerCandidate
{
    /// <summary>
    /// Gets the YouTube video key.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// Gets the video title reported by TMDB.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets the lowercase ISO 639-1 language code, or empty when unspecified.
    /// </summary>
    public required string Language { get; init; }

    /// <summary>
    /// Gets the canonical video type ("Trailer" or "Teaser").
    /// </summary>
    public required string Type { get; init; }

    /// <summary>
    /// Gets the canonical host site ("YouTube").
    /// </summary>
    public required string Site { get; init; }

    /// <summary>
    /// Gets a value indicating whether TMDB marks the video as official.
    /// </summary>
    public bool Official { get; init; }

    /// <summary>
    /// Gets the optional publication timestamp reported by TMDB.
    /// </summary>
    public DateTimeOffset? PublishedAt { get; init; }
}
