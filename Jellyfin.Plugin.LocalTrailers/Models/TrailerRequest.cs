namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Request parameters for discovering trailer candidates on TMDB.
/// </summary>
public sealed record TrailerRequest
{
    /// <summary>
    /// Gets the media item kind.
    /// </summary>
    public required TrailerMediaKind MediaKind { get; init; }

    /// <summary>
    /// Gets the TMDB identifier (series TMDB ID when <see cref="MediaKind"/> is <see cref="TrailerMediaKind.Season"/>).
    /// </summary>
    public required string TmdbId { get; init; }

    /// <summary>
    /// Gets the season number (required and &gt;= 0 when <see cref="MediaKind"/> is <see cref="TrailerMediaKind.Season"/>).
    /// </summary>
    public int? SeasonNumber { get; init; }

    /// <summary>
    /// Gets an optional human-readable item title used for log context.
    /// </summary>
    public string? Title { get; init; }
}
