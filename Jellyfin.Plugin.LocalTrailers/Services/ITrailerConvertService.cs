using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Models;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Converts downloaded trailer media files into the configured output format and places them atomically.
/// </summary>
public interface ITrailerConvertService
{
    /// <summary>
    /// Converts the input trailer file according to <paramref name="config"/> and places it at <see cref="TrailerConvertRequest.TargetPath"/>.
    /// </summary>
    /// <param name="request">Conversion and placement request.</param>
    /// <param name="config">Immutable configuration snapshot for the current run.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous conversion and placement operation.</returns>
    Task ConvertAndPlaceAsync(
        TrailerConvertRequest request,
        PluginConfigurationSnapshot config,
        CancellationToken cancellationToken);
}
