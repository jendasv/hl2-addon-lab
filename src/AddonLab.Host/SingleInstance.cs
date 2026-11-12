namespace AddonLab.Host;

/// <summary>
/// One GUI instance per user session (ADR-7): a named mutex. The named pipe for CLI → GUI commands follows later
/// (F6, watcher control).
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string DefaultName = @"Local\AddonLab.App.SingleInstance";

    private readonly Mutex _mutex;
    private bool _owned;

    public SingleInstance(string name = DefaultName)
    {
        _mutex = new Mutex(initiallyOwned: false, name);
        try
        {
            _owned = _mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            // Previous instance crashed; the mutex is now ours.
            _owned = true;
        }
    }

    /// <summary>True when this process is the first instance.</summary>
    public bool IsFirst => _owned;

    public void Dispose()
    {
        if (_owned)
        {
            _mutex.ReleaseMutex();
            _owned = false;
        }

        _mutex.Dispose();
    }
}
