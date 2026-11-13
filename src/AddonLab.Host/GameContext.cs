using AddonLab.Core.Bsp;
using AddonLab.Core.Events;
using AddonLab.Core.GameFs;
using AddonLab.Core.Preservation;
using AddonLab.Core.Prompts;
using AddonLab.Core.Reserve;
using AddonLab.Core.Surface;
using AddonLab.Core.Tasks;
using AddonLab.Host.Settings;

namespace AddonLab.Host;

/// <summary>
/// The game view of the app (oracle <c>povrch.fs()</c>): search paths are indexed lazily on first use (seconds –
/// thousands of VPK entries), then shared. Paths come from the settings.
/// </summary>
public sealed class GameContext
{
    private readonly Lazy<(GameFileSystem Game, GameFileSystem Base)> _fs;
    private readonly Lazy<MapFiles> _maps;
    private readonly Lazy<ReserveIndex> _reserve;

    public GameContext(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        Paths = paths;
        // Game = <steamapps>\sourcemods\HL2MMod_HL2
        var steamapps = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(paths.Game))) ?? GameLayout.Default.Steamapps;
        Layout = new GameLayout(steamapps, paths.AddonlabRoot);
        _fs = new(() =>
        {
            var b = Layout.BaseSources();
            return (Layout.GameFs(b), Layout.BaseFs(b));
        });
        _maps = new(() => new MapFiles(Game, Base));
        _reserve = new(() => new ReserveIndex(Path.Combine(paths.AddonlabRoot, "out", "rezerva")));
    }

    public AppPaths Paths { get; }

    public GameLayout Layout { get; }

    /// <summary>What the game loads: custom_src addons, then the base.</summary>
    public GameFileSystem Game => _fs.Value.Game;

    /// <summary>The HL2/MMod base only (originals).</summary>
    public GameFileSystem Base => _fs.Value.Base;

    public MapFiles Maps => _maps.Value;

    public ReserveIndex Reserve => _reserve.Value;

    public TaskPaths TaskPaths => new(
        Paths.Tasks,
        Path.Combine(Paths.AddonlabRoot, "surfaces"),
        Path.Combine(Paths.Game, "screenshots"));

    public TaskMaker CreateTaskMaker(Preserve preserve, TimeProvider time, IEventBus events) =>
        new(TaskPaths, Game, Base, Maps, Reserve, PromptTemplate.Default, new PreservingWriter(preserve), time, events);

    /// <summary>Own surface in the app layout (work folder in <c>out\app_cache\own</c>, output to custom_src).</summary>
    /// <summary>Whether the HL2 original VMT (base game, no addons) has reflections (<c>$envmap</c>); null = no such VMT.</summary>
    public bool? HasOriginalReflections(string material)
    {
        var vmt = "materials/" + material + ".vmt";
        return Base.Winner(vmt) is { } w
            ? GamePath.DecodeText(w.Read(vmt)).Contains("$envmap", StringComparison.OrdinalIgnoreCase)
            : null;
    }

    public OwnSurface CreateOwnSurface(Preserve preserve, TimeProvider time, IUpscaler? upscaler) =>
        new(OwnSurfacePaths.App(Paths.AddonlabRoot, Paths.CustomSrc), Base, upscaler, preserve, time);
}
