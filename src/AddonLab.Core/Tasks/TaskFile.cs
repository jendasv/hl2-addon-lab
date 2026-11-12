using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AddonLab.Core.Preservation;
using AddonLab.Core.Py;

namespace AddonLab.Core.Tasks;

/// <summary>
/// <c>ukol_&lt;stem&gt;.json</c> (spec formats.md §2) over a <see cref="JsonObject"/>: unknown keys and key order are
/// kept, values written by the oracle round-trip byte for byte (UTF-8 without BOM, CRLF, indent 1, raw Unicode,
/// no trailing newline).
/// </summary>
public sealed partial class TaskFile
{
    private TaskFile(JsonObject root) => Root = root;

    /// <summary>The whole document (for keys without a typed accessor).</summary>
    public JsonObject Root { get; }

    public string? Material
    {
        get => Str("material");
        set => Root["material"] = value;
    }

    public string? Map => Str("mapa");

    public string? Role => Str("role");

    public string? BlendOf => Str("prolinaci");

    public string? Crosshair => Str("crosshair");

    /// <summary>Layer stem (<c>soubor</c>).</summary>
    public string? Stem => Str("soubor");

    public string? Image
    {
        get => Str("obrazek");
        set => Root["obrazek"] = value;
    }

    /// <summary>Raw <c>stav</c> value (data, not UI text).</summary>
    public string? StateText
    {
        get => Str("stav");
        set => Root["stav"] = value;
    }

    public TaskState State => TaskState.Parse(StateText);

    public IReadOnlyList<string> Options =>
        Root["volby"] is JsonArray a ? a.Select(n => (string?)n ?? string.Empty).ToList() : [];

    /// <summary><c>prompt_hash</c> (app key, PLAN §7.3); null for tasks created by the oracle.</summary>
    public PromptHash? PromptHash
    {
        get => Root["prompt_hash"] is JsonObject o && (string?)o["vrstva"] is { } v && (string?)o["prompt"] is { } p
            ? new PromptHash(v, p)
            : null;
        set => Root["prompt_hash"] = value is null ? null : new JsonObject { ["vrstva"] = value.Layer, ["prompt"] = value.Prompt };
    }

    /// <summary>Appends a sample (<c>vzorky</c>, created when missing – oracle <c>setdefault</c>).</summary>
    public void AddSample(JsonObject sample)
    {
        if (Root["vzorky"] is not JsonArray a)
        {
            Root["vzorky"] = a = [];
        }

        a.Add(sample);
    }

    /// <summary>Wraps a new task object (keys in the caller's order).</summary>
    public static TaskFile From(JsonObject root) => new(root ?? throw new ArgumentNullException(nameof(root)));

    public static TaskFile Parse(string json) =>
        new(PyJson.Parse(json) as JsonObject ?? throw new InvalidDataException("Task file is not a JSON object."));

    public static TaskFile Parse(ReadOnlySpan<byte> raw) => Parse(PyText.Utf8.GetString(StripBom(raw)));

    public static TaskFile Load(string path) => Parse(File.ReadAllBytes(path));

    /// <summary>Bytes exactly as the oracle's <c>json.dump(u, f, indent=1, ensure_ascii=False)</c> in text mode.</summary>
    public byte[] ToBytes() => PyText.Encode(PyJson.Dumps(Root, indent: 1, ensureAscii: false), PyText.Utf8);

    /// <summary>Saves the task; the previous version goes through <see cref="Preserve"/> (unchanged content = no write).</summary>
    public PreservingWriter.Result Save(string path, PreservingWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        return writer.Write(path, ToBytes());
    }

    /// <summary>
    /// Task discovery (<c>povrch.tasks()</c>): subfolders ordinal case-insensitive (NTFS order), files <c>sorted()</c>
    /// matching <c>ukol(_.+)?\.json</c>.
    /// </summary>
    public static IEnumerable<string> Discover(string tasksRoot)
    {
        if (!Directory.Exists(tasksRoot))
        {
            yield break;
        }

        foreach (var dir in Directory.GetDirectories(tasksRoot).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var f in Directory.GetFiles(dir).Select(Path.GetFileName).OfType<string>()
                         .Where(n => TaskName().IsMatch(n)).Order(StringComparer.Ordinal))
            {
                yield return Path.Combine(dir, f);
            }
        }
    }

    [GeneratedRegex(@"^ukol(_.+)?\.json\z", RegexOptions.CultureInvariant)]
    private static partial Regex TaskName();

    private string? Str(string key) => Root[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static ReadOnlySpan<byte> StripBom(ReadOnlySpan<byte> raw) =>
        raw.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? raw[3..] : raw;
}

/// <summary>Hashes of the layer's blocks in prompt.txt at the time the app wrote them (PLAN §7.3).</summary>
public sealed record PromptHash(string Layer, string Prompt);
