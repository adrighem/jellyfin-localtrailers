namespace Jellyfin.Plugin.LocalTrailers.Configuration;

/// <summary>
/// Provides immutable snapshots of the current plugin configuration.
/// </summary>
public interface IPluginConfigurationProvider
{
    /// <summary>
    /// Captures an immutable normalized snapshot of the current plugin configuration.
    /// </summary>
    /// <returns>The current configuration snapshot.</returns>
    PluginConfigurationSnapshot GetSnapshot();
}
