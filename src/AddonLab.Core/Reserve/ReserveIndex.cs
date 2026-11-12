using System.Text.Json;
using System.Text.Json.Nodes;
using AddonLab.Core.Py;

namespace AddonLab.Core.Reserve;

/// <summary>
/// Candidates from the addon reserve <c>C:\addonlab\out\rezerva\*.json</c> (port of <c>povrch.rezerva</c>, spec reserve.md).
/// Records are <see cref="JsonObject"/> copies with <c>id</c> = workshop id (key order of the file + <c>id</c>).
/// </summary>
public sealed class ReserveIndex
{
    public const string Better = "LEPSI";

    private readonly Dictionary<string, List<JsonObject>> _byMaterial = new(StringComparer.Ordinal);

    public ReserveIndex(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        foreach (var p in Directory.GetFiles(folder, "*.json").Order(StringComparer.OrdinalIgnoreCase))
        {
            var wid = Path.GetFileNameWithoutExtension(p);
            JsonNode? root;
            try
            {
                root = PyJson.Parse(File.ReadAllText(p, PyText.Utf8));
            }
            catch (JsonException)
            {
                continue; // ValueError in the oracle
            }

            Walk(root, wid);
        }
    }

    /// <summary>Records for a material in discovery order (<c>rezerva(mat)</c>).</summary>
    public IReadOnlyList<JsonObject> For(string material) =>
        _byMaterial.TryGetValue(material, out var l) ? l : [];

    /// <summary>
    /// Candidates sorted like the oracle: <c>LEPSI</c> first, then by <c>corr</c> descending (missing/0 = 0), stable.
    /// </summary>
    public IReadOnlyList<JsonObject> Sorted(string material) =>
        For(material).OrderBy(x => (string?)x["verdict"] != Better).ThenBy(x => -Corr(x)).ToList();

    /// <summary><c>x.get("corr") or 0</c>.</summary>
    public static double Corr(JsonObject x) => x["corr"] is JsonValue v && v.TryGetValue<double>(out var d) ? d : 0.0;

    private void Walk(JsonNode? o, string wid)
    {
        switch (o)
        {
            case JsonObject obj when obj.ContainsKey("material") && obj.ContainsKey("verdict"):
                var copy = obj.DeepClone().AsObject();
                copy["id"] = wid; // dict(o, id=wid): existing key keeps its position
                var mat = (string?)copy["material"] ?? string.Empty;
                if (!_byMaterial.TryGetValue(mat, out var list))
                {
                    _byMaterial[mat] = list = [];
                }

                list.Add(copy);
                break;
            case JsonObject obj:
                foreach (var kv in obj)
                {
                    Walk(kv.Value, wid);
                }

                break;
            case JsonArray arr:
                foreach (var x in arr)
                {
                    Walk(x, wid);
                }

                break;
        }
    }
}
