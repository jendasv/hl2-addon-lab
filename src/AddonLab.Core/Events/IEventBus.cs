namespace AddonLab.Core.Events;

/// <summary>
/// Base of all typed events. Core publishes codes with parameters; text is produced at the edge
/// (UI/CLI localized, legacy <c>POVRCH:</c> format untranslated – ADR-14, spec watcher.md §3).
/// </summary>
public abstract record AppEvent
{
    /// <summary>Stable event code, e.g. <c>TaskCreated</c>; used as a localization key and in the UI contract.</summary>
    public string Code => GetType().Name;
}

/// <summary>Publish/subscribe channel between Core and the edges (UI, CLI, logs).</summary>
public interface IEventBus
{
    /// <summary>Delivers the event synchronously to all current subscribers of its type (and base types).</summary>
    void Publish(AppEvent appEvent);

    /// <summary>Subscribes to events of type <typeparamref name="T"/>; dispose the result to unsubscribe.</summary>
    IDisposable Subscribe<T>(Action<T> handler)
        where T : AppEvent;
}
