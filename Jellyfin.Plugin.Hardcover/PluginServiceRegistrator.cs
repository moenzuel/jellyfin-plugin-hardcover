using Jellyfin.Plugin.Hardcover.Hardcover;
using Jellyfin.Plugin.Hardcover.Tracking;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.Hardcover;

/// <summary>
/// Registers Hardcover plugin services, rate-limited HTTP client, and background completion tracker with Jellyfin DI.
/// </summary>
public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddTransient<HardcoverRateLimitHandler>();
        serviceCollection.AddHttpClient(HardcoverClient.HttpClientName, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(25);
            })
            .ConfigurePrimaryHttpMessageHandler<HardcoverRateLimitHandler>()
            .SetHandlerLifetime(TimeSpan.FromMinutes(5));

        serviceCollection.AddSingleton<IHardcoverAuthProvider, PersonalApiTokenAuthProvider>();
        serviceCollection.AddSingleton<IHardcoverClient, HardcoverClient>();
        serviceCollection.AddSingleton<CompletionSyncService>();
        serviceCollection.AddHostedService<HardcoverCompletionTracker>();
    }
}
