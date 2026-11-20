using System.Text;
using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.PolyHaven;
using AddonLab.Core.Preservation;
using AddonLab.Core.Relief;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests.Relief;

/// <summary>Stop button of the „deployed material“ window: cancel before packing undoes everything, during packing it is refused.</summary>
public sealed class ReliefCancelTests : IDisposable
{
    private const string Mat = "brick/brickwall017a";
    private const string Line = "brick/brickwall017a            brick_wall_006             concrete_wall   venku  tint=0.11  gloss_low=0.20  gloss_high=0.24  # AddonLab 19. 11.";

    private readonly string _root = Directory.CreateTempSubdirectory("al_relcancel_").FullName;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 19, 15, 0, 0, TimeSpan.FromHours(1)));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private sealed class Closed : IGameProcess
    {
        public bool IsRunning() => false;
    }

    private string Custom => Path.Combine(_root, "custom_src");

    private string Vmt => Path.Combine(Custom, "pbr_surfaces", "materials", "brick", "brickwall017a.vmt");

    private string Vtf => Path.Combine(Custom, "pbr_surfaces", "materials", "pbr_surfaces", "brick_brickwall017a.vtf");

    private string Recipes => Path.Combine(_root, "surfaces", "recipes.txt");

    private (ReliefService Relief, List<string> Calls, List<AppEvent> Events, string Task) Setup(string cancelAt)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Vmt)!);
        Directory.CreateDirectory(Path.GetDirectoryName(Vtf)!);
        File.WriteAllText(Vmt, "old vmt");
        File.WriteAllText(Vtf, "old vtf");
        Directory.CreateDirectory(Path.GetDirectoryName(Recipes)!);
        File.WriteAllText(Recipes, "# Predpis\n" + Line + "\n");
        Directory.CreateDirectory(Path.Combine(_root, "out"));
        var taskDir = Path.Combine(_root, "povrchy", "brick_brickwall017a");
        Directory.CreateDirectory(taskDir);
        var task = Path.Combine(taskDir, "ukol_brickwall017a.json");
        File.WriteAllText(task, "{\n \"material\": \"brick/brickwall017a\",\n \"stav\": \"ceka\"\n}", Encoding.UTF8);
        var log = Path.Combine(_root, "game", "console.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        File.WriteAllText(log, "log");

        var calls = new List<string>();
        var bus = new EventBus();
        var events = new List<AppEvent>();
        bus.Subscribe<AppEvent>(events.Add);
        ReliefService? relief = null;
        var cancelled = false;
        var pipe = new PythonPipeline(new PipelineOptions("python", _root, log, TimeSpan.FromMinutes(1)), (psi, s, a, ct) =>
        {
            var call = string.Join(" ", new[] { s }.Concat(a));
            calls.Add(call);
            if (call == cancelAt && !cancelled)
            {
                cancelled = true;
                relief!.Cancel().Should().Be(s == "vpk_build.py" ? ReliefCancel.Packing : ReliefCancel.Cancelling);
                ct.ThrowIfCancellationRequested();
            }

            var stdout = s switch
            {
                "surf.py" => Surf(),
                "vpk_build.py" => "kontrola: hra vidi 1 souboru, custom_src+zaklad 1, lisi se 0\n",
                _ => "ok\n",
            };
            return Task.FromResult(new StepResult(s, a, 0, stdout, "", TimeSpan.Zero));
        });
        var preserve = new Preserve(new PreserveOptions(_root, Custom), _time);
        var deploy = new DeployService(new DeployLock(Path.Combine(_root, "out", "deploy.lock"), preserve, _time), pipe, new Closed(), bus, _time);
        var ph = new PolyHavenInstall(new PolyHavenPaths(_root, Custom), deploy, preserve, bus, _time, _ => false);
        relief = new ReliefService(ph, () => throw new InvalidOperationException("no maps in this test"), deploy, preserve, bus, _time);
        return (relief, calls, events, task);
    }

    private string Surf()
    {
        File.WriteAllText(Vmt, "new vmt");
        File.WriteAllText(Vtf, "new vtf");
        return Mat + "  OK  brick_wall_006\n";
    }

    [Fact]
    public async Task Cancel_before_packing_restores_recipe_and_textures_and_never_packs()
    {
        var (relief, calls, events, task) = Setup("check_all.py po");

        var r = await relief.ApplyAsync(task, new ReliefRequest([], 0.33, "venku", 0.22, 0.28), TestContext.Current.CancellationToken);

        r.Status.Should().Be(InstallStatus.Cancelled, r.Summary);
        calls.Should().Equal("check_all.py pred", "surf.py build brick/brickwall017a --no-checks", "mask_audit.py", "make_fixes.py", "check_all.py po", "make_fixes.py");
        calls.Should().NotContain(c => c.StartsWith("vpk_build", StringComparison.Ordinal), "the game must keep the state from before Apply");
        File.ReadAllText(Recipes).Should().Contain(Line, "the recipe is back");
        File.ReadAllText(Vmt).Should().Be("old vmt");
        File.ReadAllText(Vtf).Should().Be("old vtf");
        Directory.EnumerateFiles(Path.Combine(_root, "removed"), "brickwall017a.vmt", SearchOption.AllDirectories).Should().NotBeEmpty("nothing is deleted");
        events.OfType<ReliefCancelled>().Should().ContainSingle().Which.Ok.Should().BeTrue();
        relief.Cancel().Should().Be(ReliefCancel.Idle);
    }

    [Fact]
    public async Task Cancel_while_packing_is_refused_and_the_deploy_finishes()
    {
        var (relief, calls, _, task) = Setup("vpk_build.py nasad --ok");

        var r = await relief.ApplyAsync(task, new ReliefRequest([], 0.33, "venku", 0.22, 0.28, NormalStrength: 2.5), TestContext.Current.CancellationToken);

        r.Status.Should().Be(InstallStatus.Deployed, r.Summary);
        calls[^1].Should().Be("vpk_build.py nasad --ok");
        File.ReadAllText(Vmt).Should().Be("new vmt");
        File.ReadAllText(Recipes).Should().Contain("tint=0.33");
        File.ReadAllText(Recipes).Should().Contain("normal_strength=2.5", "the relief strength goes into the recipe");
    }

    [Fact]
    public async Task Apply_without_a_task_writes_matte_joints_and_the_fixed_map_into_the_recipe()
    {
        var (relief, calls, _, task) = Setup("none");
        var before = File.ReadAllText(task);

        var r = await relief.ApplyMaterialAsync(Mat, null, new ReliefRequest([], 0.2, "uvnitr", EnvLocal: false, GlossAo: true),
            TestContext.Current.CancellationToken);

        r.Status.Should().Be(InstallStatus.Deployed, r.Summary);
        calls[^1].Should().Be("vpk_build.py nasad --ok");
        var recipe = File.ReadAllText(Recipes);
        recipe.Should().Contain("gloss_ao_low=0.75").And.Contain("gloss_ao_high=0.90").And.Contain("env_local=0").And.Contain("uvnitr");
        File.ReadAllText(task).Should().Be(before, "without a task no task state is written");
    }

    [Fact]
    public async Task Turning_matte_joints_off_removes_the_options()
    {
        var (relief, _, _, task) = Setup("none");
        File.WriteAllLines(Recipes, ["# Predpis", Line.Replace("  # AddonLab", "  gloss_ao_low=0.75  gloss_ao_high=0.90  # AddonLab", StringComparison.Ordinal)]);

        var r = await relief.ApplyAsync(task, new ReliefRequest([], 0.11, "venku", GlossAo: false), TestContext.Current.CancellationToken);

        r.Status.Should().Be(InstallStatus.Deployed, r.Summary);
        File.ReadAllText(Recipes).Should().NotContain("gloss_ao");
    }
}
