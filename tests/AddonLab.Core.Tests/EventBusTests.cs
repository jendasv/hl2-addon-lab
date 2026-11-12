using AddonLab.Core.Events;

namespace AddonLab.Core.Tests;

public sealed class EventBusTests
{
    private sealed record Ping(int N) : AppEvent;

    private sealed record Other : AppEvent;

    [Fact]
    public void Delivers_to_subscribers_of_the_type_and_base_type()
    {
        var bus = new EventBus();
        var pings = new List<int>();
        var all = new List<string>();
        using var a = bus.Subscribe<Ping>(p => pings.Add(p.N));
        using var b = bus.Subscribe<AppEvent>(e => all.Add(e.Code));

        bus.Publish(new Ping(1));
        bus.Publish(new Other());

        pings.Should().Equal(1);
        all.Should().Equal("Ping", "Other");
    }

    [Fact]
    public void Dispose_unsubscribes()
    {
        var bus = new EventBus();
        var count = 0;
        var sub = bus.Subscribe<Ping>(_ => count++);

        bus.Publish(new Ping(1));
        sub.Dispose();
        bus.Publish(new Ping(2));

        count.Should().Be(1);
    }

    [Fact]
    public void Failing_handler_does_not_block_others()
    {
        var bus = new EventBus();
        var delivered = false;
        using var a = bus.Subscribe<Ping>(_ => throw new InvalidOperationException("boom"));
        using var b = bus.Subscribe<Ping>(_ => delivered = true);

        var act = () => bus.Publish(new Ping(1));

        act.Should().Throw<AggregateException>().WithInnerException<InvalidOperationException>();
        delivered.Should().BeTrue();
    }
}
