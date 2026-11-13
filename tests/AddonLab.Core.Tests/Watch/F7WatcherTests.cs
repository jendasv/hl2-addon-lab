using System.Text;
using AddonLab.Core.Events;
using AddonLab.Core.Watch;
using FluentAssertions;

namespace AddonLab.Core.Tests.Watch;

public sealed class F7WatcherTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("al_watch_").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Sample(string mat) =>
        "##POVRCH##\nsetpos 10.5 20.0 30.0;setang 5.0 90.0 0.0\nhit material \"" + mat + "\"\n";

    [Fact]
    public async Task Old_samples_are_skipped_new_ones_create_tasks_and_errors_do_not_stop_the_watcher()
    {
        var log = Path.Combine(_root, "console.log");
        File.WriteAllText(log, "map d1_trainstation_01\n" + Sample("CONCRETE/OLD"), Encoding.Latin1);
        var made = new List<string>();
        var events = new List<AppEvent>();
        var bus = new EventBus();
        bus.Subscribe<AppEvent>(events.Add);
        var w = new F7Watcher(new WatcherPaths(log, Path.Combine(_root, "data", "povrch_state.json"), _root), ev =>
        {
            if (ev.Material == "BAD/ONE")
            {
                throw new InvalidOperationException("it's broken");
            }

            made.Add(ev.Material!);
        }, bus);

        using var cts = new CancellationTokenSource();
        var run = w.RunAsync(cts.Token);
        await WaitFor(() => File.Exists(w.Paths.StateFile));
        File.AppendAllText(log, Sample("BAD/ONE") + Sample("WOOD/NEW"), Encoding.Latin1);
        await WaitFor(() => made.Count > 0);
        await cts.CancelAsync();
        await run;

        made.Should().Equal("WOOD/NEW");
        events.OfType<WatcherError>().Single().Should().Match<WatcherError>(e => e.Sample && e.Material == "BAD/ONE");
        LegacyEventText.Line(events.OfType<WatcherError>().Single()).Should().Be("POVRCH: CHYBA vzorku BAD/ONE: InvalidOperationException(\"it's broken\")");
        events.First().Should().BeOfType<WatcherStarted>();
        events.Last().Should().BeOfType<WatcherStopped>();

        var state = File.ReadAllText(w.Paths.StateFile);
        state.Should().StartWith("{\r\n \"radek\": ").And.NotEndWith("\n");
        w.LoadState()["hotove"]!.AsArray().Should().HaveCount(3, "old + bad (not retried) + new");
    }

    [Fact]
    public void Unknown_state_keys_and_their_order_are_kept()
    {
        var log = Path.Combine(_root, "console.log");
        File.WriteAllText(log, "x\n");
        var statePath = Path.Combine(_root, "povrch_state.json");
        File.WriteAllText(statePath, "{\r\n \"radek\": 0,\r\n \"hotove\": [],\r\n \"obrazky\": {\r\n  \"a_01.png|1700000000\": \"wood/a\"\r\n },\r\n \"hlaseno\": [\r\n  \"wood/a\"\r\n ]\r\n}");
        var w = new F7Watcher(new WatcherPaths(log, statePath, _root), _ => { }, new EventBus());
        var state = w.LoadState();
        w.Step(state);
        File.ReadAllText(statePath).Should().Be("{\r\n \"radek\": 1,\r\n \"hotove\": [],\r\n \"obrazky\": {\r\n  \"a_01.png|1700000000\": \"wood/a\"\r\n },\r\n \"hlaseno\": [\r\n  \"wood/a\"\r\n ]\r\n}");
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(100);
        }

        condition().Should().BeTrue();
    }

    [Fact]
    public void Setpos_on_the_marker_line_is_found()
    {
        // real log 13 Nov: the game glued setpos to the marker line, setang came on the next one
        var lines = new List<string> { "##POVRCH## setpos 4549.146973 6922.632324 507.998718;", "setang 7.646508 -130.757721 0.001777", "hit material \"nature/cliffface001a\"" };
        var ev = ConsoleLogParser.SamplesFrom(lines, 0).Should().ContainSingle().Subject;
        ev.Pos.Should().Equal(4549.146973, 6922.632324, 507.998718);
        ev.Ang.Should().Equal(7.646508, -130.757721, 0.001777);
        ev.Material.Should().Be("nature/cliffface001a");
    }
}
