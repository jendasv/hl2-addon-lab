using System.Text.Json.Nodes;

namespace AddonLab.Core.Tasks;

/// <summary>What a deploy record is: an own (generator) image, a Poly Haven asset or a winning addon.</summary>
public enum InstalledKind
{
    Image,
    PolyHaven,
    Addon,
}

/// <summary>
/// Key <c>nasazeni</c> of <c>ukol_*.json</c> (app addition, user 26 Nov): what was ever deployed for the layer, one record
/// per source (oldest first) so the detail can show it as "archive" and install it again. Record keys (data, Czech):
/// <c>druh</c> (<c>obrazek|polyhaven|addon</c>), <c>obrazek</c> / <c>asset</c> (+ <c>otoceni</c>, <c>prostredi</c>,
/// <c>lesk</c>) / <c>addon</c> (+ <c>soubory</c>: <c>[{cesta, zaloha}]</c> – the addon's files and where a switch moved
/// them), <c>datum</c>. Tasks without the key (older ones, legacy watcher) are derived from <c>obrazek</c>, the state,
/// <c>polyhaven</c> and <c>polyhaven_predchozi</c> – no migration (rule 8).
/// </summary>
public static class DeployHistory
{
    public const string Key = "nasazeni";

    public const string OwnAddon = "hd_aa_vlastni_povrchy";
    public const string PolyHavenAddon = "pbr_surfaces";

    public static string KindText(InstalledKind kind) => kind switch
    {
        InstalledKind.Image => "obrazek",
        InstalledKind.PolyHaven => "polyhaven",
        _ => "addon",
    };

    public static InstalledKind? ParseKind(string? text) => text switch
    {
        "obrazek" => InstalledKind.Image,
        "polyhaven" => InstalledKind.PolyHaven,
        "addon" => InstalledKind.Addon,
        _ => null,
    };

    /// <summary>The identifying value of a record: image file, asset id or addon folder.</summary>
    public static string? RecordKey(JsonObject record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return ParseKind((string?)record["druh"]) switch
        {
            InstalledKind.Image => (string?)record["obrazek"],
            InstalledKind.PolyHaven => (string?)record["asset"],
            InstalledKind.Addon => (string?)record["addon"],
            _ => null,
        };
    }

    public static string KeyField(InstalledKind kind) => kind switch
    {
        InstalledKind.Image => "obrazek",
        InstalledKind.PolyHaven => "asset",
        _ => "addon",
    };

    /// <summary>Whether the task stores the history (otherwise <see cref="Read"/> derives it).</summary>
    public static bool Stored(TaskFile task) => task?.Root[Key] is JsonArray;

    /// <summary>The records, oldest first (copies – changing them does not change the task).</summary>
    public static IReadOnlyList<JsonObject> Read(TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task.Root[Key] is JsonArray a
            ? a.OfType<JsonObject>().Select(o => (JsonObject)o.DeepClone()).ToList()
            : Derive(task);
    }

    /// <summary>The record of a source or null.</summary>
    public static JsonObject? Find(TaskFile task, InstalledKind kind, string key) =>
        Read(task).LastOrDefault(r => Matches(r, kind, key));

    /// <summary>
    /// Adds or updates the record of a source (same kind and key = one record, moved to the end): the given fields win,
    /// the others (e.g. Poly Haven parameters, addon files) are kept. A derived history is stored first.
    /// </summary>
    public static void Append(TaskFile task, InstalledKind kind, string key, string date, JsonObject? fields = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentException.ThrowIfNullOrEmpty(key);
        var list = Materialize(task);
        var old = list.OfType<JsonObject>().LastOrDefault(r => Matches(r, kind, key));
        var record = new JsonObject { ["druh"] = KindText(kind), [KeyField(kind)] = key };
        if (old is not null)
        {
            foreach (var (k, v) in old)
            {
                if (!record.ContainsKey(k))
                {
                    record[k] = v?.DeepClone();
                }
            }

            list.Remove(old);
        }

        foreach (var (k, v) in fields ?? [])
        {
            record[k] = v?.DeepClone();
        }

        record.Remove("datum");
        record["datum"] = date;
        list.Add(record);
    }

    /// <summary>
    /// Makes sure the addon has a record with its files (<paramref name="files"/>; already known files keep their backup);
    /// the record keeps its place and date.
    /// </summary>
    public static void NoteAddon(TaskFile task, string addon, IEnumerable<string> files, string date)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(files);
        var list = Materialize(task);
        var record = list.OfType<JsonObject>().LastOrDefault(r => Matches(r, InstalledKind.Addon, addon));
        if (record is null)
        {
            record = new JsonObject { ["druh"] = "addon", ["addon"] = addon, ["soubory"] = new JsonArray(), ["datum"] = date };
            list.Add(record);
        }

        if (record["soubory"] is not JsonArray known)
        {
            record["soubory"] = known = [];
        }

        foreach (var f in files)
        {
            if (!known.OfType<JsonObject>().Any(k => SamePath((string?)k["cesta"], f)))
            {
                known.Add(new JsonObject { ["cesta"] = f, ["zaloha"] = null });
            }
        }
    }

    /// <summary>Remembers where a switch moved <paramref name="path"/> (any addon record that lists the file).</summary>
    public static bool SetBackup(TaskFile task, string path, string? backup)
    {
        ArgumentNullException.ThrowIfNull(task);
        if (task.Root[Key] is not JsonArray list)
        {
            return false;
        }

        var hit = false;
        foreach (var f in list.OfType<JsonObject>().Where(r => ParseKind((string?)r["druh"]) == InstalledKind.Addon)
                     .SelectMany(r => r["soubory"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (SamePath((string?)f["cesta"], path))
            {
                f["zaloha"] = backup;
                hit = true;
            }
        }

        return hit;
    }

    /// <summary>Files of an addon record: path and backup (null = not moved).</summary>
    public static IReadOnlyList<(string Path, string? Backup)> Files(JsonObject record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return (record["soubory"] as JsonArray ?? []).OfType<JsonObject>()
            .Where(f => (string?)f["cesta"] is not null)
            .Select(f => ((string)f["cesta"]!, (string?)f["zaloha"]))
            .ToList();
    }

    private static bool Matches(JsonObject r, InstalledKind kind, string key) =>
        ParseKind((string?)r["druh"]) == kind && string.Equals(RecordKey(r), key, StringComparison.OrdinalIgnoreCase);

    private static bool SamePath(string? a, string? b) =>
        a is not null && b is not null && string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    private static JsonArray Materialize(TaskFile task)
    {
        if (task.Root[Key] is JsonArray a)
        {
            return a;
        }

        var list = new JsonArray([.. Derive(task)]);
        task.Root[Key] = list;
        return list;
    }

    /// <summary>History of a task from before the key existed (best effort, dates unknown except Poly Haven).</summary>
    private static List<JsonObject> Derive(TaskFile task)
    {
        var r = new List<JsonObject>();
        var prev = task.Root["polyhaven_predchozi"] as JsonObject;
        var ph = task.Root["polyhaven"] as JsonObject;
        var image = task.Image;

        // the winner before the last Poly Haven apply: another asset, an addon (with the files that apply moved) or our image
        if (prev is not null)
        {
            var vitez = (string?)prev["vitez"];
            if ((string?)prev["asset"] is { } pa && !string.Equals(pa, (string?)ph?["asset"], StringComparison.OrdinalIgnoreCase))
            {
                r.Add(new JsonObject { ["druh"] = "polyhaven", ["asset"] = pa, ["datum"] = null });
            }
            else if (vitez is not null && !string.Equals(vitez, OwnAddon, StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(vitez, PolyHavenAddon, StringComparison.OrdinalIgnoreCase))
            {
                var files = new JsonArray();
                foreach (var m in (prev["presunuto"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    if ((string?)m["cesta"] is { } c && c.Contains(Path.DirectorySeparatorChar + vitez + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    {
                        files.Add(new JsonObject { ["cesta"] = c, ["zaloha"] = (string?)m["zaloha"] });
                    }
                }

                r.Add(new JsonObject { ["druh"] = "addon", ["addon"] = vitez, ["soubory"] = files, ["datum"] = null });
            }
        }

        // our image counts when it was deployed: the state says so, or a Poly Haven apply replaced it later
        if (image is not null && (task.State.Kind == TaskStateKind.Deployed || ph is not null))
        {
            r.Add(new JsonObject { ["druh"] = "obrazek", ["obrazek"] = image, ["datum"] = null });
        }

        if ((string?)ph?["asset"] is { } asset)
        {
            var rec = new JsonObject { ["druh"] = "polyhaven", ["asset"] = asset };
            foreach (var k in new[] { "otoceni", "prostredi", "lesk" })
            {
                if (ph![k] is { } v)
                {
                    rec[k] = v.DeepClone();
                }
            }

            rec["datum"] = (string?)ph!["datum"];
            r.Add(rec);
        }

        return r;
    }
}
