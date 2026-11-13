using System.Diagnostics;
using System.Text.Json.Serialization;
using AddonLab.Core.Deploy;
using AddonLab.Host.Contract;
using AddonLab.Host.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Host.Ui;

/// <summary>A launchable game of HL2: MMod (base game or an episode) – a sourcemod folder next to the configured game.</summary>
public sealed record GameOption(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("folder")] string Folder,
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("available")] bool Available,
    [property: JsonPropertyName("addons")] bool Addons);

/// <summary>
/// Starting the game from the window: Steam starts Source SDK Base 2013 Singleplayer with the MMod folder and
/// <c>-console -condebug</c> (the watcher reads <c>console.log</c>). Only <c>HL2MMod_HL2</c> (= <c>paths.game</c>) gets
/// this project's addons; the episodes are separate mods.
/// </summary>
public static class GameMethods
{
    /// <summary>Steam app id of Source SDK Base 2013 Singleplayer.</summary>
    public const string SdkAppId = "243730";

    private static readonly (string Id, string Folder)[] Games = [("hl2", "HL2MMod_HL2"), ("ep1", "HL2MMod_EP1"), ("ep2", "HL2MMod_EP2")];

    /// <summary>The games in <c>sourcemods</c> (parent of <paramref name="gamePath"/>); unavailable = no <c>gameinfo.txt</c>.</summary>
    public static IReadOnlyList<GameOption> Options(string gamePath)
    {
        ArgumentNullException.ThrowIfNull(gamePath);
        var game = Path.GetFullPath(gamePath.TrimEnd('\\', '/'));
        var sourcemods = Path.GetDirectoryName(game)!;
        return Games.Select(g =>
        {
            var dir = Path.Combine(sourcemods, g.Folder);
            return new GameOption(g.Id, g.Folder, dir, File.Exists(Path.Combine(dir, "gameinfo.txt")),
                string.Equals(dir, game, StringComparison.OrdinalIgnoreCase));
        }).ToList();
    }

    /// <summary><c>steam.exe</c> of the library that holds the game (<c>…\Steam\steamapps\sourcemods\&lt;mod&gt;</c>).</summary>
    public static string? SteamExe(string gamePath)
    {
        ArgumentNullException.ThrowIfNull(gamePath);
        var steam = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(gamePath.TrimEnd('\\', '/')))));
        var exe = steam is null ? null : Path.Combine(steam, "steam.exe");
        return exe is not null && File.Exists(exe) ? exe : null;
    }

    public static ProcessStartInfo LaunchInfo(string steamExe, GameOption game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var psi = new ProcessStartInfo(steamExe) { UseShellExecute = false };
        foreach (var a in new[] { "-applaunch", SdkAppId, "-game", game.Path, "-console", "-condebug" })
        {
            psi.ArgumentList.Add(a);
        }

        return psi;
    }

    public static void Register(UiHost host, IServiceProvider services, Action<ProcessStartInfo>? start = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(services);
        var store = services.GetRequiredService<SettingsStore>();
        var deploy = services.GetRequiredService<DeployService>();
        start ??= psi => Process.Start(psi)?.Dispose();

        host.Register("game.options", (_, _) => Task.FromResult<object?>(Options(store.Load().Paths.Game)));
        host.Register("game.launch", (p, _) =>
        {
            var gamePath = store.Load().Paths.Game;
            var id = UiHost.Str(p, "id");
            var game = Options(gamePath).FirstOrDefault(g => g.Id == id) ?? throw new RpcException(RpcErrors.BadRequest, id);
            if (!game.Available)
            {
                throw new RpcException(RpcErrors.NotFound, game.Path);
            }

            if (deploy.Game.IsRunning())
            {
                throw new RpcException("gameRunning", game.Folder);
            }

            // a deploy rewrites the VPK the game would open
            if (deploy.Lock.Read() is { } l && deploy.Lock.IsAlive(l))
            {
                throw new RpcException("deploying", $"{l.Holder} ({l.Material ?? "-"})");
            }

            var steam = SteamExe(gamePath) ?? throw new RpcException("noSteam", gamePath);
            start(LaunchInfo(steam, game));
            return Task.FromResult<object?>(new { launched = game.Id });
        });
    }
}
