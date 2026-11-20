using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AddonLab.Core.GameFs;
using AddonLab.Core.Py;

namespace AddonLab.Core.Relief;

/// <summary>
/// Faces of one material in one map, how many of them have bump lightmaps (texinfo SURF_BUMPLIGHT) and their area in
/// square units (dface_t.area, written by vbsp).
/// </summary>
public readonly record struct MaterialFaces(int Faces, int Bumped, double Area = 0)
{
    /// <summary>1 unit = 1 inch.</summary>
    public const double SquareMetresPerUnit = 0.0254 * 0.0254;
}

/// <summary>
/// Which maps the game loads use which world materials (cubemap and WVT patches count as their base material).
/// Reads every <c>maps/*.bsp</c> winner of the game view once; the per-map result is cached in
/// <c>out\app_relief\map_index.json</c> keyed by source, size and modification time (a full scan reads ~2 GB).
/// </summary>
public sealed partial class MapMaterialIndex(string cacheFile)
{
    public const int SurfBumpLight = 0x800;
    private const int Version = 2; // 2: face area (20 Nov)

    [GeneratedRegex(@"^maps/[^/]+/(.+?)(?:_-?\d+_-?\d+_-?\d+|_wvt_patch)$", RegexOptions.CultureInvariant)]
    private static partial Regex PatchRe();

    [GeneratedRegex(@"^maps/[^/]+\.bsp$", RegexOptions.CultureInvariant)]
    private static partial Regex MapRe();

    /// <summary>Base material of a texdata name: <c>maps/&lt;map&gt;/brick/x_1_2_3</c> → <c>brick/x</c> (lower case).</summary>
    public static string BaseName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var n = name.Replace('\\', '/').ToLowerInvariant();
        return PatchRe().Match(n) is { Success: true } m ? m.Groups[1].Value : n;
    }

    /// <summary>Material → faces of one BSP (faces lump 7, or 58 when larger like <c>BspMap</c>).</summary>
    public static Dictionary<string, MaterialFaces> Scan(ReadOnlySpan<byte> raw)
    {
        var res = new Dictionary<string, MaterialFaces>(StringComparer.Ordinal);
        if (raw.Length < 1036 || !raw[..4].SequenceEqual("VBSP"u8))
        {
            return res;
        }

        var ti = Lump(raw, 6);
        var td = Lump(raw, 2);
        var st = Lump(raw, 44);
        var sd = Lump(raw, 43);
        var fc = Lump(raw, 7);
        if (Lump(raw, 58).Length > fc.Length)
        {
            fc = Lump(raw, 58);
        }

        var names = new (string Name, bool Bump)?[ti.Length / 72];
        for (var f = 0; f < fc.Length / 56; f++)
        {
            int t = BinaryPrimitives.ReadInt16LittleEndian(fc[((f * 56) + 10)..]);
            if (t < 0 || t >= names.Length)
            {
                continue;
            }

            if (names[t] is not { } n)
            {
                var flags = BinaryPrimitives.ReadInt32LittleEndian(ti[((t * 72) + 64)..]);
                var tdi = BinaryPrimitives.ReadInt32LittleEndian(ti[((t * 72) + 68)..]);
                var nid = BinaryPrimitives.ReadInt32LittleEndian(td[((tdi * 32) + 12)..]);
                var off = BinaryPrimitives.ReadInt32LittleEndian(st[(nid * 4)..]);
                var end = sd[off..].IndexOf((byte)0);
                n = (BaseName(Encoding.Latin1.GetString(end < 0 ? sd[off..] : sd.Slice(off, end))), (flags & SurfBumpLight) != 0);
                names[t] = n;
            }

            var cur = res.GetValueOrDefault(n.Name);
            var area = BinaryPrimitives.ReadSingleLittleEndian(fc[((f * 56) + 24)..]);
            res[n.Name] = new MaterialFaces(cur.Faces + 1, cur.Bumped + (n.Bump ? 1 : 0),
                cur.Area + (float.IsFinite(area) && area > 0 ? area : 0));
        }

        return res;
    }

    /// <summary>map name → (material → faces) for every map of <paramref name="game"/>; updates the cache.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, MaterialFaces>> Build(GameFileSystem game, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(game);
        var cache = File.Exists(cacheFile) && PyJson.Parse(File.ReadAllText(cacheFile, Encoding.UTF8)) is JsonObject c
            && (int?)c["ver"] == Version && c["maps"] is JsonObject cm ? cm : new JsonObject();
        var outMaps = new JsonObject();
        var res = new SortedDictionary<string, IReadOnlyDictionary<string, MaterialFaces>>(StringComparer.Ordinal);
        foreach (var rel in game.Paths.Where(p => MapRe().IsMatch(p)).Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var src = game.Winner(rel)!;
            var map = rel[5..^4];
            var stamp = Stamp(src, rel);
            Dictionary<string, MaterialFaces> mats;
            if (cache[map] is JsonObject e && (string?)e["stamp"] == stamp && e["mats"] is JsonObject jm)
            {
                mats = jm.ToDictionary(kv => kv.Key, kv => new MaterialFaces((int)kv.Value![0]!, (int)kv.Value![1]!, (double)kv.Value![2]!),
                    StringComparer.Ordinal);
            }
            else
            {
                mats = Scan(src.Read(rel));
            }

            if (mats.Count == 0)
            {
                continue;
            }

            res[map] = mats;
            var j = new JsonObject();
            foreach (var (k, v) in mats.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                j[k] = new JsonArray(v.Faces, v.Bumped, Math.Round(v.Area, 1, MidpointRounding.ToEven));
            }

            outMaps[map] = new JsonObject { ["stamp"] = stamp, ["mats"] = j };
        }

        Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
        // derived cache (rebuilt from the maps) – written directly, not preserved
        File.WriteAllText(cacheFile, PyJson.Dumps(new JsonObject { ["ver"] = Version, ["maps"] = outMaps }), new UTF8Encoding(false));
        return res;
    }

    private static string Stamp(Source src, string rel)
    {
        if (src.Kind == SourceKind.Dir && File.Exists(src.AbsPath(rel)))
        {
            var fi = new FileInfo(src.AbsPath(rel));
            return string.Create(CultureInfo.InvariantCulture, $"{src.Label}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{src.Label}|{src.Files.GetValueOrDefault(rel)}");
    }

    private static ReadOnlySpan<byte> Lump(ReadOnlySpan<byte> raw, int i)
    {
        var o = BinaryPrimitives.ReadInt32LittleEndian(raw[(8 + (i * 16))..]);
        var l = BinaryPrimitives.ReadInt32LittleEndian(raw[(12 + (i * 16))..]);
        var start = Math.Clamp(o, 0, raw.Length);
        return raw.Slice(start, Math.Clamp(l, 0, raw.Length - start));
    }
}
