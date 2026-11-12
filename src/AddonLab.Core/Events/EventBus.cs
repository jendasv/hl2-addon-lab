namespace AddonLab.Core.Events;

/// <summary>
/// In-process event bus. Thread-safe; handlers run synchronously on the publisher's thread, in subscription order.
/// A failing handler does not stop delivery to the others; failures are collected and rethrown as an
/// <see cref="AggregateException"/> after all handlers ran.
/// </summary>
public sealed class EventBus : IEventBus
{
    private readonly Lock _gate = new();
    private readonly List<Subscription> _subscriptions = [];

    public void Publish(AppEvent appEvent)
    {
        ArgumentNullException.ThrowIfNull(appEvent);
        Subscription[] snapshot;
        lock (_gate)
        {
            snapshot = [.. _subscriptions];
        }

        List<Exception>? errors = null;
        foreach (var s in snapshot)
        {
            if (!s.Type.IsInstanceOfType(appEvent))
            {
                continue;
            }

            try
            {
                s.Handler(appEvent);
            }
#pragma warning disable CA1031 // Collect any handler failure; rethrown below.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                (errors ??= []).Add(ex);
            }
        }

        if (errors is not null)
        {
            throw new AggregateException($"Event handler failed for {appEvent.Code}.", errors);
        }
    }

    public IDisposable Subscribe<T>(Action<T> handler)
        where T : AppEvent
    {
        ArgumentNullException.ThrowIfNull(handler);
        var subscription = new Subscription(this, typeof(T), e => handler((T)e));
        lock (_gate)
        {
            _subscriptions.Add(subscription);
        }

        return subscription;
    }

    private void Remove(Subscription subscription)
    {
        lock (_gate)
        {
            _subscriptions.Remove(subscription);
        }
    }

    private sealed class Subscription(EventBus bus, Type type, Action<AppEvent> handler) : IDisposable
    {
        public Type Type { get; } = type;

        public Action<AppEvent> Handler { get; } = handler;

        public void Dispose() => bus.Remove(this);
    }
}
