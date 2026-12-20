namespace Jellyfin.Plugin.LocalTrailers.Models;

/// <summary>
/// Request parameters for converting and placing a local trailer file.
/// </summary>
public sealed record TrailerConvertRequest
{
    /// <summary>
    /// Gets the source media file path to convert.
    /// </summary>
    public required string InputPath { get; init; }

    /// <summary>
    /// Gets the final destination trailer file path.
    /// </summary>
    public required string TargetPath { get; init; }

    /// <summary>
    /// Gets the temporary working directory for intermediate conversion files.
    /// </summary>
    public required string TempDirectory { get; init; }
}
