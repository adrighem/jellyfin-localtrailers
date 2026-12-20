using System;
using System.IO;
using MediaBrowser.Common.Configuration;

namespace Jellyfin.Plugin.LocalTrailers.Services;

/// <summary>
/// Default <see cref="IPluginPaths"/> implementation rooted in Jellyfin's plugin data folder.
/// </summary>
public sealed class PluginPaths : IPluginPaths
{
    private readonly IApplicationPaths _applicationPaths;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginPaths"/> class.
    /// </summary>
    /// <param name="applicationPaths">Jellyfin application paths.</param>
    public PluginPaths(IApplicationPaths applicationPaths)
    {
        _applicationPaths = applicationPaths ?? throw new ArgumentNullException(nameof(applicationPaths));
    }

    /// <inheritdoc />
    public string DataFolderPath =>
        Plugin.Instance?.DataFolderPath ?? Path.Combine(_applicationPaths.DataPath, "plugins", "Local Trailers");

    /// <inheritdoc />
    public string TempDirectory => Path.Combine(DataFolderPath, "trailers-tmp");

    /// <inheritdoc />
    public string LogsDirectory => Path.Combine(DataFolderPath, "logs");

    /// <inheritdoc />
    public string StateFilePath => Path.Combine(DataFolderPath, "trailer-state.json");
}
