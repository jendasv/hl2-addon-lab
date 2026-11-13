using AddonLab.Core.Events;
using AddonLab.Core.Prompts;
using AddonLab.Core.Tasks;
using AddonLab.Host.Localization;
using AddonLab.Host.Ui;
using FluentAssertions;

namespace AddonLab.Host.Tests;

public sealed class AutoRefinerTests
{
    [Fact]
    public async Task Refines_every_new_layer_only_when_enabled_and_a_failure_does_not_stop_the_queue()
    {
        var bus = new EventBus();
        var seen = new List<AppEvent>();
        using var _ = bus.Subscribe<AppEvent>(e => { lock (seen) seen.Add(e); });
        var enabled = false;
        var calls = new List<(string, string)>();
        using var auto = new AutoRefiner(bus, () => enabled, (folder, stem, _) =>
        {
            calls.Add((folder, stem));
            return stem == "bad" ? throw new InvalidOperationException("agent down") : Task.FromResult(ApplyOutcome.Applied);
        });

        var prompt = Path.Combine("C:\\t", "nature_x", "prompt.txt");
        bus.Publish(new TaskCreated("nature/x", "m", ["nature/x"], prompt));
        enabled = true;
        bus.Publish(new TaskCreated("nature/x", "m", ["nature/bad", "overlays/gravelpath01a"], prompt));
        await auto.DrainAsync();

        calls.Should().Equal((Path.Combine("C:\\t", "nature_x"), "bad"), (Path.Combine("C:\\t", "nature_x"), "gravelpath01a"));
        lock (seen)
        {
            seen.OfType<PromptRefineFailed>().Single().Should().Be(new PromptRefineFailed("nature/bad", "agent down"));
            seen.OfType<PromptRefined>().Single().Should().Be(new PromptRefined("overlays/gravelpath01a", ApplyOutcome.Applied));
            EventText.Format(seen.OfType<PromptRefined>().Single(), "cs").Should().Be("Prompt overlays/gravelpath01a upřesněn Claudem: zapsáno do prompt.txt");
        }
    }
}
