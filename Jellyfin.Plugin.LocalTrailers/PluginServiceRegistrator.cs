using System;
using Jellyfin.Plugin.LocalTrailers.Configuration;
using Jellyfin.Plugin.LocalTrailers.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Jellyfin.Plugin.LocalTrailers;

/// <summary>
/// Registers plugin services with Jellyfin's dependency injection container.
/// </summary>
public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.TryAddSingleton(TimeProvider.System);
        serviceCollection.AddSingleton<IPluginConfigurationProvider, PluginConfigurationProvider>();
        serviceCollection.AddSingleton<IProcessRunner, ProcessRunner>();
        serviceCollection.AddSingleton<ITrailerDiscoveryService, TrailerDiscoveryService>();
        serviceCollection.AddSingleton<ITrailerDownloadService, TrailerDownloadService>();
        serviceCollection.AddSingleton<ITrailerConvertService, TrailerConvertService>();
    }
}
