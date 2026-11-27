using System.Text;
using AddonLab.Core.Bsp;
using AddonLab.Core.Events;
using AddonLab.Core.GameFs;
using AddonLab.Core.Preservation;
using AddonLab.Core.Prompts;
using AddonLab.Core.Reserve;
using AddonLab.Core.Tasks;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests.Tasks;

/// <summary>make_task behaviour without the game (empty file system): app deviations and edge cases.</summary>
public sealed class TaskMakerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "addonlab_maker_" + Guid.NewGuid().ToString("N"));
    private readonly List<AppEvent> _events = [];
    private readonly TaskMaker _maker;
    private readonly TaskPaths _paths;

    public TaskMakerTests()
    {
        _paths = new TaskPaths(Path.Combine(_root, "app", "data", "povrchy"), Path.Combine(_root, "surfaces"), Path.Combine(_root, "shots"));
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 11, 0, 0, TimeSpan.Zero));
        var empty = new GameFileSystem([]);
        var bus = new EventBus();
        bus.Subscribe<AppEvent>(_events.Add);
        _maker = new TaskMaker(_paths, empty, empty, new MapFiles(empty, empty), new ReserveIndex(Path.Combine(_root, "rezerva")),
            PromptTemplate.Default, new PreservingWriter(new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), time)), time, bus);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>
    /// 19 Nov, d2_coast_07 deck (the map the game loads, <c>custom_src\0_fixes</c>): <c>getpos</c> is the eye, the floor
    /// wood/woodfloor005n lies 64 below it, but mat_crosshair said the grass far below → the ray hit wins. The 17 Nov
    /// sample (concretefloor027a) keeps its crosshair material. wood/woodfloor005n is our map edit (bsp_rename) without
    /// an HL2 texture → the same ray in the HL2 map gives wood/woodfloor005a.
    /// 25 Nov: the map copy rebuilt on 23 Nov has the deck top as wood/woodfloor005a again (005n only on the underside),
    /// so the ray hits 005a directly and no rename is resolved.
    /// </summary>
    [Theory]
    [Trait("Category", "Slow")]
    [InlineData("nature/blendgrassgravel001b", 933.964355, 5010.03125, 1632.03125, 53.242172, 20.747999, "wood/woodfloor005a", true, false)]
    [InlineData("nature/cliffface001a", 1001.50354, 5038.864258, 1632.03125, 41.228542, -4.822018, "wood/woodfloor005a", true, false)]
    [InlineData("nature/blendgrassgravel001b", 1168.03125, 5075.755859, 1632.03125, 45.692276, -11.826077, "wood/woodfloor005a", true, false)]
    [InlineData("concrete/concretefloor027a", 258.966461, 5636.194336, 1664.03125, 54.230453, -174.876892, "concrete/concretefloor027a", false, false)]
    public void Ray_hit_from_the_eye_wins_over_a_wrong_crosshair(string crosshair, double x, double y, double z, double pitch, double yaw,
        string expected, bool corrected, bool renamed)
    {
        var layout = GameLayout.Default;
        if (!File.Exists(Path.Combine(layout.SourceTree, "0_fixes", "maps", "d2_coast_07.bsp")))
        {
            return; // machine without the game data
        }

        var b = layout.BaseSources();
        var (game, baseFs) = (layout.GameFs(b), layout.BaseFs(b));
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 19, 9, 0, 0, TimeSpan.Zero));
        var bus = new EventBus();
        var events = new List<AppEvent>();
        bus.Subscribe<AppEvent>(events.Add);
        var maker = new TaskMaker(_paths, game, baseFs, new MapFiles(game, baseFs), new ReserveIndex(Path.Combine(_root, "rezerva")),
            PromptTemplate.Default, new PreservingWriter(new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), time)), time, bus);

        var folder = maker.Make(new TaskRequest(crosshair, ["d2_coast_07"], [x, y, z], false, [pitch, yaw, 0.0], null));

        Path.GetFileName(folder).Should().Be(expected.Replace('/', '_'));
        events.OfType<CrosshairCorrected>().Any().Should().Be(corrected);
        events.OfType<RenamedMaterialResolved>().Any().Should().Be(renamed);
        File.Exists(Path.Combine(folder, "prompt.txt")).Should().BeTrue("the task is complete, not a bare folder");
    }

    /// <summary>
    /// 25 Nov, d1_trainstation_01 ceiling: plaster/plasterceiling008s is our rename (bsp_rename) of a map that comes from
    /// an addon (zz_merged, recompiled, other geometry than HL2) → the ray goes into that map, not into the HL2 one.
    /// 26 Nov: the rename was dropped (user keeps the HD 008a from addon 3621323671) → the ray hits 008a directly; the test
    /// still guards the ceiling ray (BSP side) and that a stale 008s crosshair ends in the 008a task.
    /// </summary>
    [Fact]
    [Trait("Category", "Slow")]
    public void Ceiling_of_the_addon_map_is_hit_by_the_ray()
    {
        var layout = GameLayout.Default;
        if (!File.Exists(Path.Combine(layout.SourceTree, "zz_merged", "maps", "d1_trainstation_01.bsp")))
        {
            return; // machine without the game data
        }

        var b = layout.BaseSources();
        var (game, baseFs) = (layout.GameFs(b), layout.BaseFs(b));
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 20, 0, 0, TimeSpan.Zero));
        var bus = new EventBus();
        var events = new List<AppEvent>();
        bus.Subscribe<AppEvent>(events.Add);
        var maker = new TaskMaker(_paths, game, baseFs, new MapFiles(game, baseFs), new ReserveIndex(Path.Combine(_root, "rezerva")),
            PromptTemplate.Default, new PreservingWriter(new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), time)), time, bus);

        var folder = maker.Make(new TaskRequest("plaster/plasterceiling008s", ["d1_trainstation_01"],
            [-3403.335693, -276.828430, 32.031250], false, [-58.238541, -20.553347, -0.006842], null));

        Path.GetFileName(folder).Should().Be("plaster_plasterceiling008a");
        events.OfType<LayerWithoutHl2Texture>().Should().BeEmpty();
    }

    [Fact]
    public void Material_without_vmt_is_reported_and_no_prompt_is_written()
    {
        var d = _maker.Make(TaskRequest.Manual("nature/missing01", null));

        _events.Should().ContainSingle().Which.Should().Be(new LayerWithoutHl2Texture("nature/missing01", "VMT nenalezen"));
        LegacyEventText.Line(_events[0]).Should().Be("POVRCH: nature/missing01: bez HL2 textury (VMT nenalezen) – rucne");
        Directory.GetFiles(d).Should().BeEmpty();
    }

    [Fact]
    public void Stem_collision_with_another_material_keeps_the_existing_task()
    {
        var folder = Path.Combine(_paths.TasksRoot, "x_gravel01");
        Directory.CreateDirectory(folder);
        var existing = Path.Combine(folder, "ukol_gravel01.json");
        var original = "{\r\n \"material\": \"overlays/gravel01\",\r\n \"stav\": \"ceka na obrazek\"\r\n}";
        File.WriteAllText(existing, original, new UTF8Encoding(false));

        _maker.Make(TaskRequest.Manual("x/gravel01", null));

        _events.Should().ContainSingle().Which.Should().Be(new TaskStemCollision("x/gravel01", "overlays/gravel01", existing));
        File.ReadAllText(existing).Should().Be(original);
    }

    [Theory]
    [InlineData("wood/woodfloor007a", "woodfloor007a")]
    [InlineData("overlays/Gravel-Path.01", "_ravel_ath_01")] // upper case is not in [a-z0-9] (materials are lower case already)
    [InlineData("a/b c__d", "b_c_d")]
    public void Stem_matches_oracle_regex(string material, string stem) => TaskMaker.StemOf(material).Should().Be(stem);
}
