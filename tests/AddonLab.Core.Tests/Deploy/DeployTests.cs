using System.Diagnostics;
using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.Preservation;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests.Deploy;

public sealed class DeployTests : IDisposable
{
    private const string Python = @"C:\Program Files\LibreOffice\program\python.exe";
    private const string Tools = @"C:\addonlab\tools";

    private readonly string _root = Directory.CreateTempSubdirectory("al_deploy_").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 13, 8, 0, 0, TimeSpan.FromHours(1)));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string LockPath => Path.Combine(_root, "out", "deploy.lock");

    private DeployLock NewLock() => new(LockPath, new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), _time), _time);

    /// <summary>Runs a snippet with tools\deploy_lock.py redirected to the test root.</summary>
    private Process Py(string code, IDictionary<string, string>? env = null)
    {
        var psi = new ProcessStartInfo(Python) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardInput = true, CreateNoWindow = true };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(
            "import sys;sys.path.insert(0,r'" + Tools + "');import deploy_lock as d;d.ROOT=r'" + _root + "';d.LOCK=r'" + LockPath + "'\n" + code);
        psi.Environment.Remove(DeployLock.EnvToken);
        foreach (var (k, v) in env ?? new Dictionary<string, string>())
        {
            psi.Environment[k] = v;
        }

        return Process.Start(psi)!;
    }

    [Fact]
    public void Python_holder_blocks_the_app_and_the_app_holder_blocks_python()
    {
        Assert.SkipUnless(File.Exists(Python) && File.Exists(Path.Combine(Tools, "deploy_lock.py")), "oracle Python missing");

        using (var py = Py("t=d.acquire('cli','wood/x');print('held',flush=True);sys.stdin.readline();d.release(t)"))
        {
            py.StandardOutput.ReadLine().Should().Be("held");
            var act = () => NewLock().Acquire("app", null);
            act.Should().Throw<DeployLockedException>().Which.Holder.Should().Match<DeployLockInfo>(h => h.Holder == "cli" && h.Material == "wood/x");
            py.StandardInput.WriteLine();
            py.WaitForExit();
        }

        File.Exists(LockPath).Should().BeFalse("python released its lock");

        using var mine = NewLock().Acquire("app", "nature/y");
        using (var py = Py("try:\n d.acquire('cli')\n print('ACQUIRED')\nexcept d.Locked as e:\n print(e)"))
        {
            py.StandardOutput.ReadToEnd().Trim().Should().Be("NASAZENI BEZI: app od 2026-11-13 08:00:00 (nature/y)");
        }

        using (var py = Py("print(d.acquire('cli'))", new Dictionary<string, string> { [DeployLock.EnvToken] = mine.Token }))
        {
            py.StandardOutput.ReadToEnd().Trim().Should().Be("None", "a pipeline step with the token passes without its own lock");
        }
    }

    [Fact]
    public void Stale_and_reused_pid_locks_are_preserved_and_taken_over()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LockPath)!);
        File.WriteAllText(LockPath, """{"kdo": "cli", "pid": 999999, "pid_start": "2026-01-01T00:00:00.000+01:00", "od": "x", "material": null, "token": "t"}""");
        var lk = NewLock();
        DeployLockInfo? stale = null;
        using (var h = lk.Acquire("app", null, (i, _) => stale = i))
        {
            stale!.Holder.Should().Be("cli");
            lk.Read()!.Token.Should().Be(h.Token);
            lk.IsAlive(lk.Read()!).Should().BeTrue("our own process with its real start time");
        }

        File.Exists(LockPath).Should().BeFalse();
        Directory.EnumerateFiles(Path.Combine(_root, "removed"), "deploy.lock", SearchOption.AllDirectories).Should().ContainSingle();

        File.WriteAllText(LockPath, $$"""{"kdo": "cli", "pid": {{Environment.ProcessId}}, "pid_start": "2020-01-01T00:00:00.000+01:00", "token": "t"}""");
        lk.IsAlive(lk.Read()!).Should().BeFalse("same pid, different start = reused pid");
        lk.Unlock(out _, out var to).Should().BeTrue();
        to.Should().NotBeNull();
    }

    private sealed class FakeGame : IGameProcess
    {
        public bool Running { get; set; }

        public bool IsRunning() => Running;
    }

    private (DeployService Service, List<string> Calls, List<AppEvent> Events, FakeGame Game) Service(Func<string, IReadOnlyList<string>, StepResult> step)
    {
        var calls = new List<string>();
        var events = new List<AppEvent>();
        var bus = new EventBus();
        bus.Subscribe<AppEvent>(events.Add);
        var log = Path.Combine(_root, "game", "console.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, "log");
        var pipe = new PythonPipeline(new PipelineOptions(Python, _root, log, TimeSpan.FromMinutes(1)), (psi, s, a, _) =>
        {
            psi.Environment[DeployLock.EnvToken].Should().NotBeNullOrEmpty();
            calls.Add(string.Join(" ", new[] { s }.Concat(a)));
            return Task.FromResult(step(s, a));
        });
        var game = new FakeGame();
        return (new DeployService(NewLock(), pipe, game, bus, _time), calls, events, game);
    }

    private static StepResult Ok(string s, IReadOnlyList<string> a, string stdout) => new(s, a, 0, stdout, "", TimeSpan.FromSeconds(1));

    private const string Lisi0 = "kontrola: hra vidi 13001 souboru, custom_src+zaklad 13001, lisi se 0\n";

    [Fact]
    public async Task Each_step_reports_its_start_before_it_runs()
    {
        var order = new List<string>();
        var pipe = new PythonPipeline(new PipelineOptions(Python, _root, Path.Combine(_root, "console.log"), TimeSpan.FromMinutes(1)), (_, s, a, _) =>
        {
            order.Add("run " + s);
            return Task.FromResult(Ok(s, a, ""));
        });
        pipe.StepStarting += (s, a) => order.Add($"start {s} {string.Join(' ', a)}");

        await pipe.RunAsync("check_all.py", ["pred"], null, CancellationToken.None);

        order.Should().Equal("start check_all.py pred", "run check_all.py");
    }

    [Fact]
    public async Task Successful_deploy_runs_the_fixed_order_archives_the_log_and_releases_the_lock()
    {
        var (svc, calls, events, _) = Service((s, a) => Ok(s, a, s == "vpk_build.py" ? "pak: ...\n" + Lisi0 : "== chybejici textury (sachovnice ve hre): 0 VMT  (+3 neskodnych)\n"));

        var r = await svc.DeployAsync("app", ["wood/woodfloor007a"], fullScale: true, CancellationToken.None);

        r.Status.Should().Be(DeployStatus.Deployed);
        calls.Should().Equal("mask_audit.py", "scale_fix_update.py", "check_all.py po", "vpk_build.py nasad --ok");
        r.ArchivedLog.Should().EndWith(@"measure\povrch_1113_0800.log");
        File.Exists(svc.Pipeline.Options.ConsoleLog).Should().BeFalse();
        File.Exists(LockPath).Should().BeFalse();
        events.OfType<Deployed>().Single().Result.Should().Contain("lisi se 0");
        LegacyEventText.Line(events.OfType<Deployed>().Single()).Should().Be("POVRCH: NASAZENO wood/woodfloor007a: " + Lisi0.Trim());
    }

    [Fact]
    public async Task Incomplete_asset_mismatch_failed_step_game_and_lock_stop_the_deploy()
    {
        const string missing = "== chybejici textury (sachovnice ve hre): 1 VMT  (+0 neskodnych)\n   materials/wood/woodfloor007a.vmt   hd_aa_vlastni_povrchy   $bumpmap wood/x_normal\ncelkem 3s\n";
        var (svc, calls, _, game) = Service((s, a) => Ok(s, a, missing));
        var r = await svc.DeployAsync("app", ["wood/WoodFloor007a"], false, CancellationToken.None);
        r.Status.Should().Be(DeployStatus.IncompleteAsset);
        r.Missing.Should().Equal("materials/wood/woodfloor007a.vmt");
        calls.Should().NotContain(c => c.StartsWith("vpk_build", StringComparison.Ordinal));

        // unreadable VMT anywhere (lint_vmt via check_all po) stops before vpk_build (13 Nov, blendrockdirt008d)
        Directory.CreateDirectory(Path.Combine(_root, "out"));
        File.WriteAllText(Path.Combine(_root, "out", "lint_vmt.txt"), "0_fixes                  materials/nature/blendrockdirt008d.vmt\n    nezacina nazvem shaderu: \"$bumptransform\"\n");
        (svc, calls, _, game) = Service((s, a) => Ok(s, a, "== lint: VMT s problemem: 1 (detail x)\n"));
        r = await svc.DeployAsync("app", [], true, CancellationToken.None);
        (r.Status, r.Summary).Should().Be((DeployStatus.InvalidVmt, "neplatne VMT: materials/nature/blendrockdirt008d.vmt"));
        calls.Should().NotContain(c => c.StartsWith("vpk_build", StringComparison.Ordinal));
        PythonPipeline.InvalidVmtCount("== lint: VMT s problemem: 0 (detail x)").Should().Be(0);

        (svc, calls, _, game) = Service((s, a) => s == "make_fixes.py" ? new StepResult(s, a, 1, "x\nboom\n", "", TimeSpan.Zero) : Ok(s, a, ""));
        r = await svc.DeployAsync("app", [], false, CancellationToken.None);
        (r.Status, r.Summary).Should().Be((DeployStatus.StepFailed, "CHYBA tools/make_fixes.py: boom"));
        File.Exists(LockPath).Should().BeFalse("released on failure");

        (svc, _, _, _) = Service((s, a) => Ok(s, a, s == "vpk_build.py" ? "kontrola: hra vidi 1 souboru, custom_src+zaklad 2, lisi se 1\n" : ""));
        (await svc.DeployAsync("app", [], false, CancellationToken.None)).Status.Should().Be(DeployStatus.Mismatch);

        // nothing new to pack (re-processing gave identical files, 13 Nov woodfloor007a): verify with the read-only kontrola
        (svc, calls, _, _) = Service((s, a) => Ok(s, a, (s, a.Count > 0 ? a[0] : null) switch
        {
            ("vpk_build.py", "nasad") => "pak: souboru 1, beze zmeny 1 (crc kontrola 0), zapsat 0 (0 MB), odebrat 0; mrtva data 0 MB\nbeze zmeny\n",
            ("vpk_build.py", "kontrola") => Lisi0,
            _ => "",
        }));
        r = await svc.DeployAsync("app", ["wood/x"], false, CancellationToken.None);
        (r.Status, r.Summary).Should().Be((DeployStatus.Deployed, Lisi0.TrimEnd()));
        calls.Should().EndWith(["vpk_build.py nasad --ok", "vpk_build.py kontrola"]);

        (svc, calls, var ev, game) = Service((s, a) => Ok(s, a, ""));
        game.Running = true;
        (await svc.DeployAsync("app", ["a/b"], false, CancellationToken.None)).Status.Should().Be(DeployStatus.GameRunning);
        calls.Should().BeEmpty();
        LegacyEventText.Line(ev.OfType<WaitingForGameExit>().Single()).Should().Be("POVRCH: hotovo ve zdroji: a/b – nasadim po zavreni hry");

        game.Running = false;
        using (NewLock().Acquire("cli", "c/d"))
        {
            var locked = await svc.DeployAsync("app", [], false, CancellationToken.None);
            (locked.Status, locked.Summary).Should().Be((DeployStatus.Locked, "NASAZENI BEZI: cli od 2026-11-13 08:00:00 (c/d)"));
        }
    }

    [Fact]
    public void Missing_textures_parser_and_deploy_check()
    {
        PythonPipeline.MissingTextures("== lint: ok\n== chybejici textury (sachovnice ve hre): 2 VMT  (+1 neskodnych)\n   materials/a/b.vmt  addon  x\n   materials/c/d.vmt  addon  y\ncelkem 1s\n")
            .Should().Equal("materials/a/b.vmt", "materials/c/d.vmt");
        PythonPipeline.MissingTextures("== chybejici textury: nelze zjistit (x)").Should().BeEmpty();
        PythonPipeline.DeployMatches(Lisi0.Trim()).Should().BeTrue();
        PythonPipeline.DeployMatches("kontrola: hra vidi 1 souboru, custom_src+zaklad 1, lisi se 01").Should().BeFalse();
    }
}
