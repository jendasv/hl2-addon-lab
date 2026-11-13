using System.Text;
using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.PolyHaven;
using AddonLab.Core.Preservation;
using AddonLab.Core.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests;

/// <summary>Apply → revert of a Poly Haven material with a fake pipeline (surf.py writes the pbr VMT).</summary>
public sealed class PolyHavenFlowTests : IDisposable
{
    private const string Mat = "wood/woodfloor007a";
    private const string Recipes = "# Predpis\nwood/woodfloor005a  dark_wooden_planks  wood_floor  uvnitr  rot=90  # 4C\n";
    private const string ScaleFix = "[\r\n {\r\n  \"material\": \"wood/woodfloor007a\",\r\n  \"r\": 4.0\r\n },\r\n {\r\n  \"material\": \"b/y\",\r\n  \"r\": 2.0\r\n }\r\n]";

    private readonly string _root = Directory.CreateTempSubdirectory("al_phflow_").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 13, 21, 30, 0, TimeSpan.FromHours(1)));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class FakeGame : IGameProcess
    {
        public bool IsRunning() => false;
    }

    private string Custom => Path.Combine(_root, "custom_src");

    private string Vmt(string addon) => Path.Combine(Custom, addon, "materials", "wood", "woodfloor007a.vmt");

    [Fact]
    public async Task Apply_moves_the_competitor_away_and_revert_restores_everything()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Vmt("hd_aa_vlastni_povrchy"))!);
        File.WriteAllText(Vmt("hd_aa_vlastni_povrchy"), "own");
        Directory.CreateDirectory(Path.Combine(Custom, "zz_merged"));
        Directory.CreateDirectory(Path.Combine(_root, "surfaces"));
        File.WriteAllText(Path.Combine(_root, "surfaces", "recipes.txt"), Recipes);
        Directory.CreateDirectory(Path.Combine(_root, "out"));
        File.WriteAllText(Path.Combine(_root, "out", "scale_fix.json"), ScaleFix);
        Directory.CreateDirectory(Path.Combine(_root, "work", "pbr"));
        File.WriteAllText(Path.Combine(_root, "work", "pbr", "ph_textures.json"), "{\"weathered_planks\": {\"dimensions\": [2000, 2000]}}");
        var taskDir = Path.Combine(_root, "povrchy", "wood_woodfloor007a");
        Directory.CreateDirectory(taskDir);
        var task = Path.Combine(taskDir, "ukol_woodfloor007a.json");
        File.WriteAllText(task, "{\n \"material\": \"wood/woodfloor007a\",\n \"role\": \"povrch\",\n \"soubor\": \"woodfloor007a\",\n \"stav\": \"ceka\"\n}", Encoding.UTF8);

        var calls = new List<string>();
        var bus = new EventBus();
        var events = new List<AppEvent>();
        using var _ = bus.Subscribe<AppEvent>(events.Add);
        var log = Path.Combine(_root, "game", "console.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, "log");
        var pipe = new PythonPipeline(new PipelineOptions("python", _root, log, TimeSpan.FromMinutes(1)), (psi, s, a, _) =>
        {
            calls.Add(string.Join(" ", new[] { s }.Concat(a)));
            var stdout = s switch
            {
                "surf.py" => WritePbr(),
                "vpk_build.py" => "kontrola: hra vidi 1 souboru, custom_src+zaklad 1, lisi se 0\n",
                _ => "ok\n",
            };
            return Task.FromResult(new StepResult(s, a, 0, stdout, "", TimeSpan.Zero));
        });
        var preserve = new Preserve(new PreserveOptions(_root, Custom), _time);
        var deploy = new DeployService(new DeployLock(Path.Combine(_root, "out", "deploy.lock"), preserve, _time), pipe, new FakeGame(), bus, _time);
        var ph = new PolyHavenInstall(new PolyHavenPaths(_root, Custom), deploy, preserve, bus, _time, _ => false);
        var catalog = PolyHavenCatalog.Parse("{\"weathered_planks\": {\"name\": \"Weathered Planks\", \"dimensions\": [2000, 2000]}}");

        var r = await ph.ApplyAsync(task, catalog.Find("weathered_planks")!, catalog, rotate: true, "uvnitr", null, TestContext.Current.CancellationToken);

        r.Status.Should().Be(InstallStatus.Deployed, r.Summary);
        calls.Should().Equal("check_all.py pred", "surf.py build wood/woodfloor007a --no-checks", "mask_audit.py", "make_fixes.py", "check_all.py po", "vpk_build.py nasad --ok");
        File.Exists(Vmt("hd_aa_vlastni_povrchy")).Should().BeFalse("the own surface would win over pbr_surfaces");
        ph.Winner(Mat).Should().Be("pbr_surfaces");
        File.ReadAllText(Path.Combine(_root, "surfaces", "recipes.txt")).Should().Contain("wood/woodfloor007a             weathered_planks           wood_floor      uvnitr   rot=90  tint=0.00",
            "the HL2 original has no reflections -> matte by default");
        ph.Gloss(Mat, "wood_floor").Should().Be(new GlossInfo(0, 0, 0.7, false));
        ((double?)TaskFile.Load(task).Root["polyhaven"]!["lesk"]).Should().Be(0);
        File.ReadAllText(Path.Combine(_root, "out", "scale_fix.json")).Should().NotContain(Mat);
        var t = TaskFile.Load(task);
        ((string?)t.Root["polyhaven"]!["asset"]).Should().Be("weathered_planks");
        PolyHavenInstall.CanRevert(t).Should().BeTrue();
        events.OfType<PolyHavenDeployed>().Should().ContainSingle();

        calls.Clear();
        var g = await ph.SetGlossAsync(task, 0.123, TestContext.Current.CancellationToken);
        g.Status.Should().Be(InstallStatus.Deployed, g.Summary);
        calls.Should().Equal("check_all.py pred", "surf.py build wood/woodfloor007a --no-checks", "mask_audit.py", "make_fixes.py", "check_all.py po", "vpk_build.py nasad --ok");
        PolyHavenInstall.RecipeTint(PolyHavenInstall.FindRecipe(File.ReadAllText(Path.Combine(_root, "surfaces", "recipes.txt")), Mat)!).Should().Be(0.12);
        ph.Gloss(Mat, "wood_floor").Current.Should().Be(0.12);
        events.OfType<PolyHavenGlossChanged>().Should().ContainSingle();
        PolyHavenInstall.CanRevert(TaskFile.Load(task)).Should().BeTrue("a gloss change keeps the state before the apply");

        calls.Clear();
        var back = await ph.RevertAsync(task, TestContext.Current.CancellationToken);

        back.Status.Should().Be(InstallStatus.Deployed, back.Summary);
        calls.Should().Equal("check_all.py pred", "mask_audit.py", "make_fixes.py", "check_all.py po", "vpk_build.py nasad --ok");
        File.ReadAllText(Vmt("hd_aa_vlastni_povrchy")).Should().Be("own");
        File.Exists(Vmt("pbr_surfaces")).Should().BeFalse();
        ph.Winner(Mat).Should().Be("hd_aa_vlastni_povrchy");
        File.ReadAllText(Path.Combine(_root, "surfaces", "recipes.txt")).Should().Be(Recipes + "\n# --- AddonLab (aplikace, dialog Poly Haven)\n");
        var fix = File.ReadAllText(Path.Combine(_root, "out", "scale_fix.json"));
        fix.Should().Contain("\"material\": \"wood/woodfloor007a\"").And.Contain("\"material\": \"b/y\"").And.Contain("\r\n");
        t = TaskFile.Load(task);
        t.Root["polyhaven"].Should().BeNull();
        PolyHavenInstall.CanRevert(t).Should().BeFalse();
        t.StateText.Should().StartWith("NASAZENO 13. 11. 21:30 (vraceno pred Poly Haven: hd_aa_vlastni_povrchy");
        events.OfType<PolyHavenReverted>().Should().ContainSingle();

        // nothing was deleted: both VMTs are in removed\
        Directory.EnumerateFiles(Path.Combine(_root, "removed"), "woodfloor007a.vmt", SearchOption.AllDirectories).Should().HaveCount(2);
    }

    private string WritePbr()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Vmt("pbr_surfaces"))!);
        File.WriteAllText(Vmt("pbr_surfaces"), "pbr");
        return "wood/woodfloor007a                   OK  weathered_planks           wood_floor    uvnitr  meritko 6.50  normal+lesk\n";
    }
}
