using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Core.Preservation;
using AddonLab.Core.Py;

namespace AddonLab.Core.Relief;

/// <summary>One material with relief: its same-length variant and the maps that use the variant.</summary>
public sealed record ReliefEntry(string Variant, IReadOnlyList<string> Maps);

/// <summary>
/// <c>C:\addonlab\surfaces\relief.json</c> – shared with the Python tools (<c>tools/relief.py</c>: bsp_rename renames the
/// material to the variant in the listed maps, bsp_bump gives those maps bump lightmaps, surf.py builds the variant's VMT
/// with <c>$bumpmap</c> from the original's recipe line). Format: <c>{"mat": {"variant": "...", "maps": ["..."]}}</c>,
/// UTF-8 without BOM, indent 2, LF. Unknown keys of an entry are kept.
/// </summary>
public static class ReliefConfig
{
    public static string PathIn(string addonlabRoot) => Path.Combine(addonlabRoot, "surfaces", "relief.json");

    public static JsonObject LoadRoot(string path) =>
        File.Exists(path) && PyJson.Parse(File.ReadAllText(path, Encoding.UTF8)) is JsonObject o ? o : new JsonObject();

    public static IReadOnlyDictionary<string, ReliefEntry> Entries(JsonObject root)
    {
        ArgumentNullException.ThrowIfNull(root);
        var res = new Dictionary<string, ReliefEntry>(StringComparer.Ordinal);
        foreach (var (mat, node) in root)
        {
            if (node is JsonObject e && (string?)e["variant"] is { Length: > 0 } v)
            {
                var maps = e["maps"] is JsonArray a ? a.Select(x => ((string?)x ?? string.Empty).ToLowerInvariant()).Where(x => x.Length > 0).ToList() : [];
                res[mat.ToLowerInvariant()] = new ReliefEntry(v.ToLowerInvariant(), maps);
            }
        }

        return res;
    }

    public static IReadOnlyDictionary<string, ReliefEntry> Load(string path) => Entries(LoadRoot(path));

    /// <summary>The root with the entry of <paramref name="material"/> set (maps sorted, ordinal); other entries untouched.</summary>
    public static JsonObject With(JsonObject root, string material, string variant, IEnumerable<string> maps)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(maps);
        var key = root.Select(kv => kv.Key).FirstOrDefault(k => string.Equals(k, material, StringComparison.OrdinalIgnoreCase)) ?? material;
        var entry = root[key] as JsonObject ?? new JsonObject();
        if (entry.Parent is null && root.ContainsKey(key))
        {
            root.Remove(key);
        }

        entry["variant"] = variant;
        entry["maps"] = new JsonArray(maps.Select(m => m.ToLowerInvariant()).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).Select(m => (JsonNode?)JsonValue.Create(m)).ToArray());
        root[key] = entry;
        return root;
    }

    public static byte[] Serialize(JsonObject root) =>
        new UTF8Encoding(false).GetBytes(PyJson.Dumps(root, indent: 2, ensureAscii: false) + "\n");

    public static PreservingWriter.Result Save(string path, JsonObject root, PreservingWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return writer.Write(path, Serialize(root));
    }

    /// <summary>
    /// A free variant name of the same length (the map string table is patched in place): the last character replaced,
    /// letters p–z, then a–o, then digits; never the original, never a name <paramref name="taken"/> reports.
    /// </summary>
    public static string? VariantName(string material, Func<string, bool> taken)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(taken);
        var m = material.ToLowerInvariant();
        if (m.Length < 2)
        {
            return null;
        }

        const string Order = "pqrstuvwxyzabcdefghijklmno0123456789";
        foreach (var c in Order)
        {
            if (c == m[^1])
            {
                continue;
            }

            var name = m[..^1] + c;
            if (!taken(name))
            {
                return name;
            }
        }

        return null;
    }
}
