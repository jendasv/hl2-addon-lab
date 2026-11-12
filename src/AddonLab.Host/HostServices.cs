using AddonLab.Core.Events;
using AddonLab.Core.Preservation;
using AddonLab.Host.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Host;

/// <summary>DI composition shared by the GUI and the CLI.</summary>
public static class HostServices
{
    /// <summary>
    /// Default settings location: <c>C:\addonlab\out\app_settings.json</c>. The environment variable
    /// <c>ADDONLAB_SETTINGS</c> overrides it (development); the file must stay under the AddonLab root, because the
    /// previous version is moved away through Preserve on every save.
    /// </summary>
    public static string DefaultSettingsPath =>
        Environment.GetEnvironmentVariable("ADDONLAB_SETTINGS") is { Length: > 0 } overridden
            ? overridden
            : Path.Combine(new AppPaths().AddonlabRoot, "out", "app_settings.json");

    public static IServiceCollection AddAddonLab(this IServiceCollection services, string? settingsPath = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        var path = settingsPath ?? DefaultSettingsPath;

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IEventBus, EventBus>();

        // Preserve roots come from the stored settings; the settings file itself is preserved under them.
        services.AddSingleton(_ =>
        {
            var bootstrap = SettingsStore.LoadFile(path);
            return new PreserveOptions(bootstrap.Paths.AddonlabRoot, bootstrap.Paths.CustomSrc);
        });
        services.AddSingleton(sp => new Preserve(sp.GetRequiredService<PreserveOptions>(), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton(sp => new SettingsStore(path, sp.GetRequiredService<Preserve>()));
        services.AddSingleton(sp => new GameContext(sp.GetRequiredService<SettingsStore>().Load().Paths));
        services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromMinutes(30) });
        services.AddSingleton(sp => new AiContext(sp.GetRequiredService<SettingsStore>().Load(), sp.GetRequiredService<Preserve>(),
            sp.GetRequiredService<HttpClient>()));
        return services;
    }

    public static ServiceProvider BuildAddonLab(string? settingsPath = null) =>
        new ServiceCollection().AddAddonLab(settingsPath).BuildServiceProvider();
}
