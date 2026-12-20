using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.LocalTrailers.Configuration;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Writes redacted debug log entries to daily plugin log files when debug mode is enabled.
/// </summary>
public interface IDebugLogWriter
{
    /// <summary>
    /// Appends a timestamped, secret-redacted log line when <see cref="PluginConfigurationSnapshot.DebugMode"/> is enabled.
    /// </summary>
    /// <param name="message">Log message to write.</param>
    /// <param name="config">Configuration snapshot controlling debug mode and secret redaction.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    Task WriteAsync(string message, PluginConfigurationSnapshot config, CancellationToken cancellationToken);
}
