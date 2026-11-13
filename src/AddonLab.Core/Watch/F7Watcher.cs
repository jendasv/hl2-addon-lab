using System.Text.Json.Nodes;
using AddonLab.Core.Events;
using AddonLab.Core.Py;

namespace AddonLab.Core.Watch;

public sealed record WatcherStarted(string Log, string Surfaces) : AppEvent;

public sealed record WatcherStopped : AppEvent;

/// <summary>A sample failed (<c>CHYBA vzorku &lt;mat&gt;: &lt;repr&gt;</c>) or a pass failed (<c>CHYBA: &lt;repr&gt;</c>, <see cref="Material"/> null).</summary>
public sealed record WatcherError(string? Material, string Message, bool Sample) : AppEvent;

/// <summary>Paths of the watcher: game log, state file (<c>app\data\povrch_state.json</c>), generator images.</summary>
public sealed record WatcherPaths(string ConsoleLog, string StateFile, string Surfaces);

/// <summary>
/// F7 watcher (PLAN §6.1, ADR-12, spec watcher.md §2, console-log.md §5–6): reads <c>console.log</c> and only creates
/// tasks – the log part of <c>povrch.step</c> 1:1 over the same <c>povrch_state.json</c> (keys <c>obrazky</c>/<c>hlaseno</c>
/// of the legacy watcher kept). Triggered by a file watcher on the log with polling every 2 s as a fallback.
/// The state file is rewritten directly like the oracle does (named exception from Preserve – spec README).
/// </summary>
public sealed class F7Watcher(WatcherPaths paths, Action<F7Sample> makeTask, IEventBus events)
{
    public static readonly TimeSpan Poll = TimeSpan.FromSeconds(2);

    public WatcherPaths Paths => paths;

    /// <summary>Loads the state; a missing file = empty object (key order of an existing file kept).</summary>
    public JsonObject LoadState() =>
        File.Exists(paths.StateFile) && PyJson.Parse(File.ReadAllText(paths.StateFile)) is JsonObject o ? o : [];

    /// <summary>Writes the state like <c>json.dump(state, f, indent=1)</c> (ASCII, CRLF, no trailing newline); only when changed.</summary>
    public void SaveState(JsonObject state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var bytes = PyText.Encode(PyJson.Dumps(state, indent: 1, ensureAscii: true), PyText.Utf8);
        if (File.Exists(paths.StateFile) && File.ReadAllBytes(paths.StateFile).AsSpan().SequenceEqual(bytes))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(paths.StateFile)!);
        File.WriteAllBytes(paths.StateFile, bytes);
    }

    /// <summary>First start (<c>main watch</c> without <c>radek</c>): old samples in the log are not processed.</summary>
    public static void Initialize(JsonObject state, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(lines);
        if (state.ContainsKey("radek"))
        {
            return;
        }

        state["radek"] = lines.Count;
        state["hotove"] = new JsonArray(ConsoleLogParser.SamplesFrom(lines, 0).Select(e => (JsonNode?)e.Line).ToArray());
    }

    /// <summary>One pass (log part of <c>step</c>); a sample error is reported and does not stop the pass.</summary>
    public void Step(JsonObject state)
    {
        var lines = File.Exists(paths.ConsoleLog) ? ConsoleLogParser.ReadLog(paths.ConsoleLog) : [];
        LogPass.Step(state, lines, makeTask, (ev, ex) => events.Publish(new WatcherError(ev.Material, PyRepr(ex), Sample: true)));
        SaveState(state);
    }

    /// <summary>Runs until cancelled: initialize, then a pass on every log change or every <see cref="Poll"/>.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var state = LoadState();
        Initialize(state, File.Exists(paths.ConsoleLog) ? ConsoleLogParser.ReadLog(paths.ConsoleLog) : []);
        SaveState(state);
        events.Publish(new WatcherStarted(paths.ConsoleLog, paths.Surfaces));
        using var changed = new SemaphoreSlim(0);
        using var fsw = CreateWatcher(() =>
        {
            if (changed.CurrentCount == 0)
            {
                changed.Release();
            }
        });
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    // reload: the install (another service, maybe another process) adds "obrazky" keys to the same file
                    state = LoadState();
                    Step(state);
                }
#pragma warning disable CA1031 // the watcher must not stop (oracle main loop: "CHYBA: %r")
                catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
                {
                    events.Publish(new WatcherError(null, PyRepr(ex), Sample: false));
                }

                await changed.WaitAsync(Poll, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // stop requested
        }
        finally
        {
            events.Publish(new WatcherStopped());
        }
    }

    private FileSystemWatcher? CreateWatcher(Action onChange)
    {
        var dir = Path.GetDirectoryName(paths.ConsoleLog);
        if (dir is null || !Directory.Exists(dir))
        {
            return null; // polling only
        }

        var fsw = new FileSystemWatcher(dir, Path.GetFileName(paths.ConsoleLog))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
        };
        fsw.Changed += (_, _) => onChange();
        fsw.Created += (_, _) => onChange();
        fsw.EnableRaisingEvents = true;
        return fsw;
    }

    /// <summary>Python-like <c>repr</c> of an exception: <c>TypeName('message')</c>.</summary>
    public static string PyRepr(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return $"{ex.GetType().Name}({PyStr.QuoteString(ex.Message)})";
    }
}
