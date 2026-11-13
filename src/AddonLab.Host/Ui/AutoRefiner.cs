using System.Threading.Channels;
using AddonLab.Core.Events;
using AddonLab.Core.Prompts;
using AddonLab.Core.Tasks;

namespace AddonLab.Host.Ui;

/// <summary>
/// Optional automatic prompt refinement (setting <c>ai.agent.autoRefine</c>, default off): every layer of a task the
/// watcher creates is refined by the agent and the proposal applied – one layer at a time, in the background. Apply
/// writes only when the PROMPT block still has the hash the agent saw, so an edit made meanwhile is never overwritten.
/// The setting is read when the task is created (no restart needed).
/// </summary>
public sealed class AutoRefiner : IDisposable
{
    private readonly Channel<(string Folder, string Material)> _queue = Channel.CreateUnbounded<(string, string)>();
    private readonly CancellationTokenSource _cts = new();
    private readonly IDisposable _subscription;
    private readonly Task _worker;

    /// <param name="events">Bus with <see cref="TaskCreated"/>; progress is published back as events.</param>
    /// <param name="enabled">Reads the setting.</param>
    /// <param name="refine">Refines and applies one layer (folder, stem).</param>
    public AutoRefiner(IEventBus events, Func<bool> enabled, Func<string, string, CancellationToken, Task<ApplyOutcome>> refine)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(enabled);
        ArgumentNullException.ThrowIfNull(refine);
        _subscription = events.Subscribe<TaskCreated>(t =>
        {
            if (!enabled())
            {
                return;
            }

            var folder = Path.GetDirectoryName(t.PromptPath)!;
            foreach (var m in t.Layers)
            {
                _queue.Writer.TryWrite((folder, m));
            }
        });
        _worker = Task.Run(async () =>
        {
            var token = _cts.Token;
            await foreach (var (folder, material) in _queue.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                events.Publish(new PromptRefineStarted(material));
                try
                {
                    var outcome = await refine(folder, TaskMaker.StemOf(material), token).ConfigureAwait(false);
                    events.Publish(new PromptRefined(material, outcome));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    return;
                }
#pragma warning disable CA1031 // a failed refinement must not stop the queue; it is reported as an event
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    events.Publish(new PromptRefineFailed(material, ex.Message));
                }
            }
        });
    }

    /// <summary>Finishes when the queue is empty (tests).</summary>
    public async Task DrainAsync()
    {
        _queue.Writer.TryComplete();
        await _worker.ConfigureAwait(false);
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _queue.Writer.TryComplete();
        _cts.Cancel();
        try
        {
            _worker.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        _cts.Dispose();
    }
}
