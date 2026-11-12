using System.Text.Json.Nodes;
using AddonLab.Core.Py;

namespace AddonLab.Core.Surface;

/// <summary>
/// Options of <c>own_surface.py</c> (spec own-surface.md §1): an insertion-ordered string dictionary with Python dict
/// semantics (assigning an existing key keeps its position, removing and re-adding moves it to the end).
/// </summary>
public sealed class SurfaceOptions
{
    /// <summary><c>OPTS</c> – known options in the order they are written into memory.</summary>
    public static readonly IReadOnlyList<string> Known =
    [
        "grid", "gridx", "liny", "blendx", "bump", "crop", "stretch", "remapy", "bandmean", "vyska", "alfa", "relief",
        "oblast", "normala", "prolnutx", "prolnuty", "meritko", "odraz", "sirka", "opakovat",
    ];

    private static readonly (string Old, string New)[] OldNames = [("mrizka", "grid"), ("linky-y", "liny"), ("prolnout-x", "blendx")];

    private readonly OrderedDictionary<string, string> _values = new(StringComparer.Ordinal);

    public int Count => _values.Count;

    public IEnumerable<KeyValuePair<string, string>> Items => _values;

    public string? this[string key]
    {
        get => _values.TryGetValue(key, out var v) ? v : null;
        set
        {
            if (value is null)
            {
                _values.Remove(key);
            }
            else
            {
                _values[key] = value;
            }
        }
    }

    public bool Has(string key) => _values.ContainsKey(key);

    public string Get(string key, string fallback) => _values.TryGetValue(key, out var v) ? v : fallback;

    /// <summary><c>dict.pop(key, None)</c>.</summary>
    public string? Pop(string key) => _values.Remove(key, out var v) ? v : null;

    /// <summary>Any option from <see cref="Known"/> present.</summary>
    public bool AnyKnown => Known.Any(_values.ContainsKey);

    /// <summary>
    /// <c>{x[2:].split("=", 1)[0]: x.split("=", 1)[1] for x in argv if x.startswith("--") and "=" in x}</c> + old names.
    /// </summary>
    public static SurfaceOptions Parse(IEnumerable<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var o = new SurfaceOptions();
        foreach (var x in args)
        {
            if (!x.StartsWith("--", StringComparison.Ordinal) || !x.Contains('=', StringComparison.Ordinal))
            {
                continue;
            }

            var key = x[2..].Split('=', 2)[0];
            var value = x.Split('=', 2)[1];
            o._values[key] = value;
        }

        foreach (var (old, nw) in OldNames)
        {
            if (o.Pop(old) is { } v)
            {
                o._values[nw] = v;
            }
        }

        return o;
    }

    /// <summary>Options as task arguments <c>--k=v</c> in <see cref="Known"/> order (corpus <c>volby</c>).</summary>
    public IReadOnlyList<string> ToArgs() => [.. Known.Where(_values.ContainsKey).Select(k => $"--{k}={_values[k]}")];

    /// <summary>Known options from a memory record (<c>{k: v for k, v in mem[tex].items() if k in OPTS}</c>).</summary>
    public void UpdateFrom(JsonObject record)
    {
        ArgumentNullException.ThrowIfNull(record);
        foreach (var (k, v) in record)
        {
            if (Known.Contains(k, StringComparer.Ordinal))
            {
                _values[k] = PyStr.Str(v);
            }
        }
    }

    /// <summary>Python repr of the known options (<c>rozvrzeni z pameti: {…}</c>).</summary>
    public string KnownRepr()
    {
        var o = new JsonObject();
        foreach (var (k, v) in _values)
        {
            if (Known.Contains(k, StringComparer.Ordinal))
            {
                o[k] = v;
            }
        }

        return PyStr.Repr(o);
    }
}
