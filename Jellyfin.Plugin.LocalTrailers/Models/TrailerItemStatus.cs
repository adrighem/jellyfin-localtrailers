namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Processing outcome recorded for a library item in the trailer state store.
/// </summary>
public enum TrailerItemStatus
{
    /// <summary>
    /// Trailer was successfully downloaded and converted, or already existed on disk.
    /// </summary>
    Done,

    /// <summary>
    /// Trailer processing failed with an error.
    /// </summary>
    Failed,

    /// <summary>
    /// No suitable trailer was found on TMDB for the item.
    /// </summary>
    SkippedNoTrailer,

    /// <summary>
    /// Item was skipped because it lacks a valid TMDB identifier.
    /// </summary>
    SkippedMissingTmdbId,
}
