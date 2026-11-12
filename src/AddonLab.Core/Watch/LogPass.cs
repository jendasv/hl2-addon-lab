using System.Text.Json.Nodes;

namespace AddonLab.Core.Watch;

/// <summary>
/// Log part of the watcher pass <c>povrch.step(state)</c> (spec console-log.md §5). Works directly on the
/// <c>povrch_state.json</c> object so unknown keys (<c>obrazky</c>, <c>hlaseno</c>) and key order stay as they are.
/// </summary>
public static class LogPass
{
    /// <summary>Marker lines re-read on every pass (the marker may stick to an already read line – F6 output).</summary>
    public const int Reread = 30;

    /// <summary>Processed marker lines older than this many lines from the end are forgotten.</summary>
    public const int Keep = 200;

    /// <summary>
    /// One pass over <paramref name="lines"/>: new samples go to <paramref name="makeTask"/>; an exception of one sample
    /// is reported through <paramref name="onError"/> and does not stop the pass.
    /// </summary>
    public static void Step(JsonObject state, IReadOnlyList<string> lines, Action<F7Sample> makeTask, Action<F7Sample, Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(makeTask);
        var radek = (int?)state["radek"] ?? 0;
        if (lines.Count < radek)
        {
            state["hotove"] = new JsonArray(); // log truncated or deleted: start over
        }

        if (!state.ContainsKey("hotove"))
        {
            state["hotove"] = new JsonArray();
        }

        var hotove = state["hotove"]!.AsArray().Select(n => (int)n!).ToHashSet();
        var start = Math.Max(0, Math.Min(radek, lines.Count) - Reread);
        foreach (var ev in ConsoleLogParser.SamplesFrom(lines, start))
        {
            if (!hotove.Add(ev.Line))
            {
                continue;
            }

            try
            {
                makeTask(ev);
            }
#pragma warning disable CA1031 // the watcher must not stop because of one sample (oracle behaviour)
            catch (Exception ex) when (onError is not null)
#pragma warning restore CA1031
            {
                onError(ev, ex);
            }
        }

        state["hotove"] = new JsonArray(hotove.Where(x => x >= lines.Count - Keep).Order().Select(x => (JsonNode?)x).ToArray());
        state["radek"] = lines.Count;
    }

    /// <summary>
    /// First start of the watcher (<c>main</c>): remember the current log so old samples are not processed.
    /// Only when the state has no <c>radek</c> yet.
    /// </summary>
    public static void Initialize(JsonObject state, IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ContainsKey("radek"))
        {
            return;
        }

        state["radek"] = lines.Count;
        state["hotove"] = new JsonArray(ConsoleLogParser.SamplesFrom(lines, 0).Select(e => (JsonNode?)e.Line).ToArray());
    }
}
