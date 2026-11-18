using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.Preservation;
using AddonLab.Core.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests.Install;

public sealed class InstallServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("al_install_").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 13, 9, 30, 0, TimeSpan.FromHours(1)));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Closed : IGameProcess
    {
        public bool IsRunning() => false;
    }

    private (InstallService Svc, List<string> Calls) Service()
    {
        var preserve = new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), _time);
        var calls = new List<string>();
        var pipe = new PythonPipeline(new PipelineOptions("python", _root, Path.Combine(_root, "console.log"), TimeSpan.FromMinutes(1)), (psi, s, a, _) =>
        {
            calls.Add(string.Join(" ", new[] { s }.Concat(a)));
            var stdout = s == "vpk_build.py" ? "kontrola: hra vidi 5 souboru, custom_src+zaklad 5, lisi se 0\n" : "";
            return System.Threading.Tasks.Task.FromResult(new StepResult(s, a, 0, stdout, "", TimeSpan.Zero));
        });
        var deploy = new DeployService(new DeployLock(Path.Combine(_root, "out", "deploy.lock"), preserve, _time), pipe, new Closed(), new EventBus(), _time);
        var paths = new InstallPaths(Path.Combine(_root, "surfaces"), Path.Combine(_root, "custom_src"),
            Path.Combine(_root, "app", "data", "povrch_state.json"), Path.Combine(_root, "app", "data", "povrchy"));
        return (new InstallService(paths, deploy, _ => throw new InvalidOperationException("no processing in this test"), new PreservingWriter(preserve), _bus, _time), calls);
    }

    private readonly EventBus _bus = new();

    private string Task(string folder, string json)
    {
        var dir = Path.Combine(_root, "app", "data", "povrchy", folder);
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, "ukol_" + folder.Split('_')[^1] + ".json");
        File.WriteAllText(p, json);
        return p;
    }

    private void Image(string name, TimeSpan age)
    {
        var dir = Path.Combine(_root, "surfaces");
        Directory.CreateDirectory(dir);
        var p = Path.Combine(dir, name);
        File.WriteAllBytes(p, [1]);
        File.SetLastWriteTimeUtc(p, _time.GetUtcNow().UtcDateTime - age);
    }

    [Fact]
    public void Scan_matches_the_stem_skips_fresh_and_already_processed_images()
    {
        var (svc, _) = Service();
        Task("wood_gravelpath01a", """{"material": "overlays/gravelpath01a", "soubor": "gravelpath01a", "stav": "ceka na obrazek"}""");
        Image("gravelpath01a_01.png", TimeSpan.FromMinutes(5));
        Image("GRAVELPATH01A_02.PNG", TimeSpan.FromMinutes(5));
        Image("gravelpath01a_03.png", TimeSpan.FromSeconds(1)); // still being written
        Image("gravelpath01ab_01.png", TimeSpan.FromMinutes(5)); // other stem
        Image("gravelpath01a_x.png", TimeSpan.FromMinutes(5));
        Image("gravelpath01a_zdroj_01.png", TimeSpan.FromMinutes(5)); // pasted source of the region editor (2:1) – never processed
        var mtime = _time.GetUtcNow().ToUnixTimeSeconds() - 300;
        Directory.CreateDirectory(Path.GetDirectoryName(svc.Paths.StateFile)!);
        File.WriteAllText(svc.Paths.StateFile, $$$"""{"radek": 1, "obrazky": {"gravelpath01a_01.png|{{{mtime}}}": "overlays/gravelpath01a"}}""");

        svc.Scan().Select(c => Path.GetFileName(c.Image)).Should().Equal("GRAVELPATH01A_02.PNG");

        // an image saved by the app is announced alone, once older than MinAge (UI: "ready to install")
        var detected = new List<ImageDetected>();
        using var sub = _bus.Subscribe<ImageDetected>(detected.Add);
        svc.Detect(Path.Combine(_root, "surfaces", "gravelpath01a_03.png")).Should().BeEmpty("still too fresh");
        _time.Advance(InstallService.MinAge);
        svc.Detect(Path.Combine(_root, "surfaces", "gravelpath01a_03.png")).Should().ContainSingle();
        detected.Should().Equal(new ImageDetected("gravelpath01a_03.png", "overlays/gravelpath01a"));
    }

    [Fact]
    public async System.Threading.Tasks.Task Deploy_pending_uses_full_scale_when_any_task_needs_it_and_marks_tasks_deployed()
    {
        var (svc, calls) = Service();
        var a = Task("wood_a", """{"material": "wood/a", "soubor": "a", "stav": "zdroj hotov, ceka na nasazeni", "plne_meritko": true}""");
        var b = Task("wood_b", """{"material": "wood/b", "soubor": "b", "stav": "zdroj hotov, ceka na nasazeni"}""");
        Task("wood_c", """{"material": "wood/c", "soubor": "c", "stav": "ceka na obrazek"}""");

        svc.Pending().Should().Equal(a, b);
        var r = await svc.DeployPendingAsync(CancellationToken.None);

        r.Ok.Should().BeTrue();
        calls.Should().Contain("scale_fix_update.py");
        TaskFile.Load(a).StateText.Should().Be("NASAZENO 13. 11. 09:30 (kontrola: hra vidi 5 souboru, custom_src+zaklad 5, lisi se 0)");
        TaskFile.Load(a).State.Kind.Should().Be(TaskStateKind.Deployed);
        TaskFile.Load(b).State.Kind.Should().Be(TaskStateKind.Deployed);
        svc.Pending().Should().BeEmpty();
    }

    [Fact]
    public async System.Threading.Tasks.Task Install_of_the_already_processed_image_only_deploys()
    {
        // processing throws in this test service -> any re-processing would fail the test (13 Nov: process only, then Install)
        var (svc, calls) = Service();
        var t = Task("wood_a", """{"material": "wood/a", "soubor": "a", "stav": "zdroj hotov, ceka na nasazeni", "obrazek": "a_02.png", "plne_meritko": true}""");
        Image("a_02.png", TimeSpan.FromMinutes(5));
        InstallService.IsProcessed(t, "a_02.png").Should().BeTrue();
        InstallService.IsProcessed(t, "a_01.png").Should().BeFalse();

        var r = await svc.InstallAsync(t, Path.Combine(_root, "surfaces", "a_02.png"), false, null, CancellationToken.None);

        r.Status.Should().Be(InstallStatus.Deployed);
        calls.Should().NotContain("check_all.py pred").And.Contain("scale_fix_update.py").And.Contain("vpk_build.py nasad --ok");
        TaskFile.Load(t).State.Kind.Should().Be(TaskStateKind.Deployed);
        InstallService.IsProcessed(t, "a_02.png").Should().BeFalse("deployed, nothing waiting");
    }

    [Fact]
    public async System.Threading.Tasks.Task Deploy_updates_last_image_and_next_save_name_in_prompt_only()
    {
        var (svc, _) = Service();
        var a = Task("wood_a", """{"material": "wood/a", "soubor": "a", "stav": "zdroj hotov, ceka na nasazeni", "obrazek": "a_02.png"}""");
        Image("a_01.png", TimeSpan.FromHours(1));
        Image("A_02.PNG", TimeSpan.FromHours(1));
        var rule = new string('=', 70);
        string Prompt(string extra, string save, string cmd) => string.Join("\r\n",
            "Vzorek: wood/a", "", rule, "VRSTVA 1: wood/a – povrch", rule, "", "PROMPT", "", "rucne upraveny text", "",
            "Negativně: nic", "", extra + save, "Ve hře teď: x", "", "Zpracování (spustí se samo, když hlídač běží): own_surface.py " + cmd + " wood/a --nasad", "");
        var pt = Path.Combine(Path.GetDirectoryName(a)!, "prompt.txt");
        File.WriteAllBytes(pt, [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(Prompt("", @"Ulož jako: C:\s\a_01.png (poměr 1:1)", "surfaces/a_01.png"))]);

        (await svc.DeployPendingAsync(CancellationToken.None)).Ok.Should().BeTrue();

        var raw = File.ReadAllBytes(pt);
        raw[..3].Should().Equal(0xEF, 0xBB, 0xBF);
        System.Text.Encoding.UTF8.GetString(raw[3..]).Should().Be(Prompt("Poslední obrázek: a_02.png – nasazeno 13. 11. 09:30\r\n", @"Ulož jako: C:\s\a_03.png (poměr 1:1)", "surfaces/a_03.png"));
        svc.NextImageName("a").Should().Be("a_03.png");
    }
}
