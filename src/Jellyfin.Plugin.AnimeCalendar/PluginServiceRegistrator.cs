using Jellyfin.Plugin.AnimeCalendar.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.AnimeCalendar;

/// <summary>
/// Registers AnimeCalendar services in Jellyfin's DI container.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddHttpClient();
        serviceCollection.AddSingleton<SeerrBridgeService>();
        serviceCollection.AddSingleton<AnimeUnityCalendarService>();
        serviceCollection.AddSingleton<AnimeTmdbResolverService>();
        serviceCollection.AddSingleton<TmdbSeriesCalendarService>();
    }
}
