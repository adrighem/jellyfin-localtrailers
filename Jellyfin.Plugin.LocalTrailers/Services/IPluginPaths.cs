namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Provides filesystem paths used by the plugin for state, logs, and temporary files.
/// </summary>
public interface IPluginPaths
{
    /// <summary>
    /// Gets the root plugin data directory.
    /// </summary>
    string DataFolderPath { get; }

    /// <summary>
    /// Gets the directory used for temporary download and conversion files.
    /// </summary>
    string TempDirectory { get; }

    /// <summary>
    /// Gets the directory used for plugin debug logs.
    /// </summary>
    string LogsDirectory { get; }

    /// <summary>
    /// Gets the full path to the persisted trailer state JSON file.
    /// </summary>
    string StateFilePath { get; }
}
