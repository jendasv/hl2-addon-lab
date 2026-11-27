using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.PolyHaven;
using AddonLab.Core.Preservation;
using AddonLab.Core.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests.Install;

/// <summary>Card "Installed surfaces": deploy history, what wins in custom_src, switching between image / Poly Haven / addon.</summary>
public sealed class InstalledSurfacesTests : IDisposable
{
    private const string Mat = "wood/woodfloor007a";
    private const string Addon = "hd_ab_rezerva_lepsi";

    private readonly string _root = Directory.CreateTempSubdirectory("al_installed_").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 26, 10, 0, 0, TimeSpan.FromHours(1)));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Custom => Path.Combine(_root, "custom_src");

    private string File(string addon, string ext) => Path.Combine(Custom, addon, "materials", "wood", "woodfloor007a" + ext);

    private void Put(string addon, string ext, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File(addon, ext))!);
        System.IO.File.WriteAllText(File(addon, ext), content);
    }

    private static TaskFile NewTask(string extra = "") => TaskFile.Parse(
        "{\n \"material\": \"wood/woodfloor007a\",\n \"role\": \"povrch\",\n \"rozbor\": {\"basetex\": \"wood/woodfloor007a\"},\n \"soubor\": \"woodfloor007a\"" + extra + "\n}");

    [Fact]
    public void History_is_derived_from_older_keys_and_append_keeps_one_record_per_source()
    {
        var t = NewTask("""
            ,
             "stav": "NASAZENO 13. 11. 21:27 (Poly Haven weathered_brown_planks; lisi se 0)",
             "obrazek": "woodfloor007a_02.png",
             "polyhaven": {"asset": "weathered_brown_planks", "otoceni": 90, "prostredi": "uvnitr", "lesk": 0.0, "datum": "2026-11-13 21:27"},
             "polyhaven_predchozi": {"vitez": "hd_ab_rezerva_lepsi", "asset": null, "presunuto": [{"cesta": "C:\\x\\custom_src\\hd_ab_rezerva_lepsi\\materials\\wood\\woodfloor007a.vmt", "zaloha": "C:\\x\\removed\\a.vmt"}]}
            """);

        var h = DeployHistory.Read(t);
        h.Select(r => (string?)r["druh"] + ":" + DeployHistory.RecordKey(r)).Should()
            .Equal("addon:hd_ab_rezerva_lepsi", "obrazek:woodfloor007a_02.png", "polyhaven:weathered_brown_planks");
        DeployHistory.Files(h[0]).Should().ContainSingle().Which.Backup.Should().Be("C:\\x\\removed\\a.vmt");
        DeployHistory.Stored(t).Should().BeFalse("reading does not change the task");

        DeployHistory.Append(t, InstalledKind.Image, "woodfloor007a_02.png", "2026-11-26 10:00");
        DeployHistory.Append(t, InstalledKind.PolyHaven, "weathered_brown_planks", "2026-11-26 10:05", new JsonObject { ["lesk"] = 0.03 });

        DeployHistory.Stored(t).Should().BeTrue();
        h = DeployHistory.Read(t);
        h.Should().HaveCount(3);
        ((string?)h[^1]["asset"]).Should().Be("weathered_brown_planks");
        ((double?)h[^1]["lesk"]).Should().Be(0.03);
        ((int?)h[^1]["otoceni"]).Should().Be(90, "fields not given are kept");
        ((string?)h[^1]["datum"]).Should().Be("2026-11-26 10:05");
        ((string?)h[^2]["obrazek"]).Should().Be("woodfloor007a_02.png");
    }

    [Fact]
    public void Current_follows_the_engine_order_and_skips_0_fixes()
    {
        var src = new SurfaceSources(Custom, _ => "from_recipe");
        var t = NewTask(",\n \"obrazek\": \"woodfloor007a_03.png\"");
        src.Current(t).Kind.Should().BeNull("nothing in custom_src = the HL2 original");

        Put(Addon, ".vtf", "addon");
        src.Current(t).Should().Be(new DeployedSource(InstalledKind.Addon, Addon, Addon));

        Put("0_fixes", ".vmt", "\"LightmappedGeneric\"\n{\n \"$basetexture\" \"wood/woodfloor007a\"\n}");
        Put("hd_aa_vlastni_povrchy", ".vtf", "own");
        src.Current(t).Should().Be(new DeployedSource(InstalledKind.Image, "hd_aa_vlastni_povrchy", "woodfloor007a_03.png"));

        Put("pbr_surfaces", ".vmt", "\"LightmappedGeneric\"\n{\n \"$basetexture\" \"pbr_surfaces/wood_woodfloor007a\"\n}");
        src.Current(t).Should().Be(new DeployedSource(InstalledKind.PolyHaven, "pbr_surfaces", "from_recipe"));

        // an addon VMT ahead of pbr_surfaces with the HL2 texture name: our texture is what it shows
        Put("hd_ai_povrchy", ".vmt", "\"LightmappedGeneric\"\n{\n \"$basetexture\" \"wood/woodfloor007a\"\n}");
        src.Current(t).Kind.Should().Be(InstalledKind.Image);
    }

    [Fact]
    public async Task Poly_Haven_over_an_addon_then_the_addon_again_then_our_image()
    {
        Put(Addon, ".vmt", "\"LightmappedGeneric\"\n{\n \"$basetexture\" \"wood/woodfloor007a\"\n}");
        Put(Addon, ".vtf", "addon texture");
        Directory.CreateDirectory(Path.Combine(_root, "surfaces"));
        System.IO.File.WriteAllText(Path.Combine(_root, "surfaces", "recipes.txt"), "# Predpis\n");
        Directory.CreateDirectory(Path.Combine(_root, "work", "pbr"));
        System.IO.File.WriteAllText(Path.Combine(_root, "work", "pbr", "ph_textures.json"), "{\"weathered_planks\": {\"dimensions\": [2000, 2000]}}");
        var taskDir = Path.Combine(_root, "povrchy", "wood_woodfloor007a");
        Directory.CreateDirectory(taskDir);
        var task = Path.Combine(taskDir, "ukol_woodfloor007a.json");
        System.IO.File.WriteAllText(task, Encoding.UTF8.GetString(NewTask(",\n \"stav\": \"ceka na obrazek\"").ToBytes()));

        var calls = new List<string>();
        var bus = new EventBus();
        var events = new List<AppEvent>();
        using var _ = bus.Subscribe<AppEvent>(events.Add);
        var log = Path.Combine(_root, "game", "console.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        System.IO.File.WriteAllText(log, "log");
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
        var sw = new SurfaceSwitch(ph.Sources, ph, deploy, preserve, bus, _time);
        var catalog = PolyHavenCatalog.Parse("{\"weathered_planks\": {\"name\": \"Weathered Planks\", \"dimensions\": [2000, 2000]}}");
        ph.Sources.Current(TaskFile.Load(task)).Should().Be(new DeployedSource(InstalledKind.Addon, Addon, Addon));

        // 1. Poly Haven: the addon VMT ahead of pbr_surfaces moves away and its record keeps the backup
        var r = await ph.ApplyAsync(task, catalog.Find("weathered_planks")!, catalog, rotate: true, "uvnitr", null, TestContext.Current.CancellationToken);
        r.Status.Should().Be(InstallStatus.Deployed, r.Summary);
        System.IO.File.Exists(File(Addon, ".vmt")).Should().BeFalse();
        var t = TaskFile.Load(task);
        ph.Sources.Current(t).Kind.Should().Be(InstalledKind.PolyHaven);
        var addonRec = DeployHistory.Find(t, InstalledKind.Addon, Addon)!;
        DeployHistory.Files(addonRec).Should().Contain(f => f.Path.EndsWith(".vmt", StringComparison.Ordinal) && f.Backup != null);
        ((int?)DeployHistory.Find(t, InstalledKind.PolyHaven, "weathered_planks")!["otoceni"]).Should().Be(90);

        // our image processed meanwhile ("process only"): its texture would win over the addon
        Put("hd_aa_vlastni_povrchy", ".vtf", "own texture");

        // 2. the addon again: its VMT back, Poly Haven withdrawn (recipe + VMT), our texture of the same name moved away
        calls.Clear();
        var back = await sw.ReinstallAddonAsync(task, Addon, TestContext.Current.CancellationToken);
        back.Status.Should().Be(InstallStatus.Deployed, back.Summary);
        calls.Should().Equal("check_all.py pred", "mask_audit.py", "scale_fix_update.py", "check_all.py po", "vpk_build.py nasad --ok");
        System.IO.File.ReadAllText(File(Addon, ".vmt")).Should().Contain("wood/woodfloor007a");
        System.IO.File.Exists(File("pbr_surfaces", ".vmt")).Should().BeFalse();
        System.IO.File.Exists(File("hd_aa_vlastni_povrchy", ".vtf")).Should().BeFalse();
        System.IO.File.ReadAllText(Path.Combine(_root, "surfaces", "recipes.txt")).Should().NotContain(Mat);
        t = TaskFile.Load(task);
        ph.Sources.Current(t).Should().Be(new DeployedSource(InstalledKind.Addon, Addon, Addon));
        t.Root["polyhaven"].Should().BeNull();
        t.StateText.Should().StartWith("NASAZENO 26. 11. 10:00 (addon hd_ab_rezerva_lepsi;");
        ((string?)DeployHistory.Read(t)[^1]["addon"]).Should().Be(Addon);
        DeployHistory.Find(t, InstalledKind.PolyHaven, "weathered_planks").Should().NotBeNull("the archive keeps Poly Haven");
        events.OfType<AddonReinstalled>().Should().ContainSingle();

        // 3. before our image is deployed: an addon VMT with the HL2 name stays (it shows our texture)
        Put("hd_aa_vlastni_povrchy", ".vtf", "own texture 2");
        sw.ClearForImage(task).Should().BeEmpty();
        ph.Sources.Current(TaskFile.Load(task)).Kind.Should().Be(InstalledKind.Image);

        // nothing was deleted: everything moved is in removed\
        Directory.EnumerateFiles(Path.Combine(_root, "removed"), "woodfloor007a.v*", SearchOption.AllDirectories).Should().HaveCountGreaterThanOrEqualTo(3);
    }

    [Fact]
    public void Clear_for_image_withdraws_Poly_Haven()
    {
        Put("pbr_surfaces", ".vmt", "\"LightmappedGeneric\"\n{\n \"$basetexture\" \"pbr_surfaces/wood_woodfloor007a\"\n}");
        Put("hd_aa_vlastni_povrchy", ".vtf", "own");
        Directory.CreateDirectory(Path.Combine(_root, "surfaces"));
        System.IO.File.WriteAllText(Path.Combine(_root, "surfaces", "recipes.txt"),
            "wood/woodfloor007a             weathered_planks           wood_floor      venku    tint=0.05  # AddonLab 13. 11.\n");
        var taskDir = Path.Combine(_root, "povrchy", "wood_woodfloor007a");
        Directory.CreateDirectory(taskDir);
        var task = Path.Combine(taskDir, "ukol_woodfloor007a.json");
        System.IO.File.WriteAllText(task, Encoding.UTF8.GetString(NewTask(",\n \"obrazek\": \"woodfloor007a_01.png\"").ToBytes()));
        var bus = new EventBus();
        var preserve = new Preserve(new PreserveOptions(_root, Custom), _time);
        var pipe = new PythonPipeline(new PipelineOptions("python", _root, "x", TimeSpan.FromMinutes(1)), (_, s, a, _) =>
            Task.FromResult(new StepResult(s, a, 0, "ok\n", "", TimeSpan.Zero)));
        var deploy = new DeployService(new DeployLock(Path.Combine(_root, "out", "deploy.lock"), preserve, _time), pipe, new FakeGame(), bus, _time);
        var ph = new PolyHavenInstall(new PolyHavenPaths(_root, Custom), deploy, preserve, bus, _time);
        var sw = new SurfaceSwitch(ph.Sources, ph, deploy, preserve, bus, _time);
        ph.Sources.Current(TaskFile.Load(task)).Should().Be(new DeployedSource(InstalledKind.PolyHaven, "pbr_surfaces", "weathered_planks"));

        sw.ClearForImage(task).Should().ContainSingle();

        System.IO.File.Exists(File("pbr_surfaces", ".vmt")).Should().BeFalse();
        System.IO.File.ReadAllText(Path.Combine(_root, "surfaces", "recipes.txt")).Should().NotContain(Mat);
        var t = TaskFile.Load(task);
        ph.Sources.Current(t).Kind.Should().Be(InstalledKind.Image);
        var rec = DeployHistory.Find(t, InstalledKind.PolyHaven, "weathered_planks")!;
        ((string?)rec["prostredi"]).Should().Be("venku");
        ((double?)rec["lesk"]).Should().Be(0.05);
        ((int?)rec["otoceni"]).Should().Be(0);
    }

    private string WritePbr()
    {
        Put("pbr_surfaces", ".vmt", "\"LightmappedGeneric\"\n{\n \"$basetexture\" \"pbr_surfaces/wood_woodfloor007a\"\n}");
        return "wood/woodfloor007a                   OK  weathered_planks           wood_floor    uvnitr  meritko 6.50  normal+lesk\n";
    }

    private sealed class FakeGame : IGameProcess
    {
        public bool IsRunning() => false;
    }
}
