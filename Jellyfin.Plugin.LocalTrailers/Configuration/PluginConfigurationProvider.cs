namespace Jellyfin.Plugin.LocalTrailers.Configuration;

/// <summary>
/// Default <see cref="IPluginConfigurationProvider"/> reading from <see cref="Plugin.Instance"/>.
/// </summary>
public sealed class PluginConfigurationProvider : IPluginConfigurationProvider
{
    /// <inheritdoc />
    public PluginConfigurationSnapshot GetSnapshot()
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        return PluginConfigurationSnapshot.FromConfiguration(config);
    }
}
