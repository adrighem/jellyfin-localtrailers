using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Downloads trailer media to a temporary directory.
/// </summary>
public interface ITrailerDownloadService
{
    /// <summary>
    /// Downloads the specified trailer candidate into <paramref name="tempDirectory"/>.
    /// </summary>
    /// <param name="candidate">Trailer candidate metadata.</param>
    /// <param name="tempDirectory">Directory where temporary download files are written.</param>
    /// <param name="config">Immutable configuration snapshot.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Full path to the downloaded non-empty trailer file.</returns>
    Task<string> DownloadAsync(
        TrailerCandidate candidate,
        string tempDirectory,
        PluginConfigurationSnapshot config,
        CancellationToken cancellationToken);
}
