using AddonLab.Core.Events;
using AddonLab.Core.Preservation;
using AddonLab.Host;
using AddonLab.Host.Settings;
using FluentAssertions;

namespace AddonLab.Host.Tests;

public sealed class WatchContextTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("al_watchctx_").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private WatchContext Context()
    {
        var paths = new AppPaths
        {
            AddonlabRoot = _root,
            CustomSrc = Path.Combine(_root, "custom_src"),
            Game = Path.Combine(_root, "steamapps", "sourcemods", "HL2MMod_HL2"),
            Tasks = Path.Combine(_root, "app", "data", "povrchy"),
        };
        return new WatchContext(new GameContext(paths), new Preserve(new PreserveOptions(_root, paths.CustomSrc), TimeProvider.System),
            TimeProvider.System, new EventBus());
    }

    [Fact]
    public void Only_one_watcher_claim_at_a_time_and_paths_match_the_legacy_layout()
    {
        var ctx = Context();
        ctx.Paths.StateFile.Should().Be(Path.Combine(_root, "app", "data", "povrch_state.json"));
        ctx.Paths.ConsoleLog.Should().EndWith(@"HL2MMod_HL2\console.log");

        using (var first = ctx.TryClaim(out var b1))
        {
            first.Should().NotBeNull();
            b1.Should().Be(WatchBlock.None);
            ctx.TryClaim(out var b2).Should().BeNull();
            b2.Should().Be(WatchBlock.AlreadyRunning);
        }

        File.Exists(ctx.ClaimFile).Should().BeFalse("released and removed on dispose");
        using var again = ctx.TryClaim(out _);
        again.Should().NotBeNull();
    }

    [Fact]
    public async Task Gui_watch_runner_holds_the_claim_until_stopped()
    {
        var ctx = Context();
        using var runner = new AddonLab.Host.Ui.WatchRunner(ctx);
        runner.Start().Should().BeNull();
        runner.Running.Should().BeTrue();
        runner.Start().Should().BeNull("second start is a no-op");
        ctx.TryClaim(out var block).Should().BeNull();
        block.Should().Be(WatchBlock.AlreadyRunning);

        await runner.StopAsync();
        runner.Running.Should().BeFalse();
        using var free = ctx.TryClaim(out _);
        free.Should().NotBeNull("released on stop");
    }

    [Fact]
    public void Legacy_watch_command_line_is_recognized()
    {
        WatchContext.IsLegacyWatch("\"C:\\Program Files\\LibreOffice\\program\\python.exe\" C:\\addonlab\\app\\legacy\\povrch.py watch\r\n").Should().BeTrue();
        WatchContext.IsLegacyWatch("python.exe C:\\addonlab\\app\\legacy\\povrch.py once\r\npython.exe watcher.py\r\n").Should().BeFalse();
    }

    [Fact]
    public void Legacy_log_gets_povrch_lines()
    {
        var ctx = Context();
        var bus = new EventBus();
        var c2 = new WatchContext(new GameContext(new AppPaths { AddonlabRoot = _root, CustomSrc = _root, Game = Path.Combine(_root, "a", "b", "g"), Tasks = Path.Combine(_root, "t", "p") }),
            new Preserve(new PreserveOptions(_root, _root), TimeProvider.System), TimeProvider.System, bus);
        using (c2.WriteLegacyLog())
        {
            bus.Publish(new AddonLab.Core.Watch.WatcherStopped());
            bus.Publish(new AddonLab.Core.Deploy.DeployStepDone("x", 0, "y"));
        }

        File.ReadAllText(c2.LegacyLog).Should().Be("POVRCH: hlidac zastaven\r\n");
        ctx.Should().NotBeNull();
    }
}
