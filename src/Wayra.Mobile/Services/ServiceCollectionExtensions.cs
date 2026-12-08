using Avalonia;
using Avalonia.Styling;
using Microsoft.Extensions.DependencyInjection;
using Wayra.Mobile.Configuration;
using Wayra.Mobile.ViewModels;

namespace Wayra.Mobile.Services;

public sealed class AvaloniaThemeController : IThemeController
{
    public bool IsDarkMode => Application.Current?.RequestedThemeVariant == ThemeVariant.Dark;

    public void SetDarkMode(bool isDarkMode)
    {
        if (Application.Current is not null)
        {
            Application.Current.RequestedThemeVariant = isDarkMode ? ThemeVariant.Dark : ThemeVariant.Light;
        }
    }
}

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddWayraMobile(
        this IServiceCollection services,
        WayraClientOptions? options = null,
        ISessionStore? customSessionStore = null,
        IMapLauncher? customMapLauncher = null)
    {
        var resolvedOptions = options ?? new WayraClientOptions();
        services.AddSingleton(resolvedOptions);

        if (customSessionStore is not null)
        {
            services.AddSingleton(customSessionStore);
        }
        else
        {
            services.AddSingleton<ISessionStore, LocalProtectedSessionStore>();
        }

        services.AddSingleton<IThemeController, AvaloniaThemeController>();

        if (customMapLauncher is not null)
        {
            services.AddSingleton(customMapLauncher);
        }
        else
        {
            services.AddSingleton<IMapLauncher, AvaloniaMapLauncher>();
        }

        services.AddHttpClient("WayraApi", client =>
        {
            client.BaseAddress = resolvedOptions.ApiBaseUri;
            client.Timeout = resolvedOptions.RequestTimeout;
        });

        services.AddSingleton<IAuthService>(sp =>
        {
            var factory = sp.GetRequiredService<IHttpClientFactory>();
            return new AuthService(factory.CreateClient("WayraApi"), sp.GetRequiredService<ISessionStore>());
        });

        services.AddSingleton<IWayraApiClient>(sp =>
        {
            var factory = sp.GetRequiredService<IHttpClientFactory>();
            return new WayraApiClient(factory.CreateClient("WayraApi"), sp.GetRequiredService<IAuthService>());
        });

        services.AddSingleton<MainViewModel>();
        return services;
    }
}
