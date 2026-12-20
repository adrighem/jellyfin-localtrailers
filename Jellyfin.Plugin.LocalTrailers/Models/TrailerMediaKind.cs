namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Media item category used to select the TMDB trailer endpoint.
/// </summary>
public enum TrailerMediaKind
{
    /// <summary>
    /// Movie item (/movie/{id}/videos).
    /// </summary>
    Movie,

    /// <summary>
    /// Series item (/tv/{id}/videos).
    /// </summary>
    Series,

    /// <summary>
    /// Season item (/tv/{seriesId}/season/{seasonNumber}/episode/1/videos).
    /// </summary>
    Season,
}
