using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.PolyHaven;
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
        services.AddSingleton<IGameProcess, GameProcess>();
        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<SettingsStore>().Load();
            var game = sp.GetRequiredService<GameContext>();
            var preserve = sp.GetRequiredService<Preserve>();
            var time = sp.GetRequiredService<TimeProvider>();
            var ai = sp.GetRequiredService<AiContext>();
            var watch = sp.GetRequiredService<WatchContext>();
            return new InstallService(
                new InstallPaths(Path.Combine(settings.Paths.AddonlabRoot, "surfaces"), settings.Paths.CustomSrc, watch.Paths.StateFile, settings.Paths.Tasks),
                sp.GetRequiredService<DeployService>(),
                upscaler => game.CreateOwnSurface(preserve, time, ai.CreateUpscaler(settings.Language, upscaler)),
                new PreservingWriter(preserve), sp.GetRequiredService<IEventBus>(), time, sp.GetRequiredService<SurfaceSwitch>());
        });
        services.AddSingleton(sp =>
        {
            var ph = sp.GetRequiredService<PolyHavenInstall>();
            return new SurfaceSwitch(ph.Sources, ph, sp.GetRequiredService<DeployService>(), sp.GetRequiredService<Preserve>(),
                sp.GetRequiredService<IEventBus>(), sp.GetRequiredService<TimeProvider>());
        });
        // dialog "Install from addon": workshop addons with the layer's material (index and ratings kept in memory)
        services.AddSingleton(sp =>
        {
            var paths = sp.GetRequiredService<SettingsStore>().Load().Paths;
            var game = sp.GetRequiredService<GameContext>();
            return new AddonLab.Core.Reserve.AddonCandidates(new AddonLab.Core.Reserve.WorkshopIndex(paths.Workshop), game.Reserve,
                sp.GetRequiredService<PolyHavenInstall>().Sources, () => game.Base, new PreservingWriter(sp.GetRequiredService<Preserve>()));
        });
        services.AddSingleton(sp => new WatchContext(sp.GetRequiredService<GameContext>(), sp.GetRequiredService<Preserve>(),
            sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<IEventBus>()));
        services.AddSingleton(sp =>
        {
            var paths = sp.GetRequiredService<SettingsStore>().Load().Paths;
            var time = sp.GetRequiredService<TimeProvider>();
            var lk = new DeployLock(Path.Combine(paths.AddonlabRoot, "out", "deploy.lock"), sp.GetRequiredService<Preserve>(), time);
            var pipe = new PythonPipeline(new PipelineOptions(paths.Python, paths.AddonlabRoot,
                Path.Combine(paths.Game, "console.log"), TimeSpan.FromMinutes(15)));
            var bus = sp.GetRequiredService<IEventBus>();
            pipe.StepStarting += (script, args) => bus.Publish(new DeployStepStarted(script, args));
            return new DeployService(lk, pipe, sp.GetRequiredService<IGameProcess>(), sp.GetRequiredService<IEventBus>(), time);
        });
        services.AddSingleton(sp =>
        {
            var paths = sp.GetRequiredService<SettingsStore>().Load().Paths;
            var game = sp.GetRequiredService<GameContext>();
            return new PolyHavenInstall(new PolyHavenPaths(paths.AddonlabRoot, paths.CustomSrc), sp.GetRequiredService<DeployService>(),
                sp.GetRequiredService<Preserve>(), sp.GetRequiredService<IEventBus>(), sp.GetRequiredService<TimeProvider>(),
                mat => game.HasOriginalReflections(mat));
        });
        services.AddSingleton(sp =>
        {
            var game = sp.GetRequiredService<GameContext>();
            // fresh game view per call: an apply adds map copies to 0_fixes (new winners); the base VPK index is reused
            return new AddonLab.Core.Relief.ReliefService(sp.GetRequiredService<PolyHavenInstall>(), () => game.Layout.GameFs(game.Base.Sources),
                sp.GetRequiredService<DeployService>(), sp.GetRequiredService<Preserve>(), sp.GetRequiredService<IEventBus>(),
                sp.GetRequiredService<TimeProvider>());
        });
        return services;
    }

    public static ServiceProvider BuildAddonLab(string? settingsPath = null) =>
        new ServiceCollection().AddAddonLab(settingsPath).BuildServiceProvider();
}
