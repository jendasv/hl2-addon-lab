using System.Globalization;
using System.Text.RegularExpressions;
using AddonLab.Core.GameFs;
using AddonLab.Core.PolyHaven;
using AddonLab.Imaging.Vtf;

namespace AddonLab.Core.Relief;

/// <summary>Gloss state of a deployed material against the approved reference (20 Nov, woodfloor005a/008a d2_coast_07).</summary>
public enum GlossState
{
    /// <summary>Reflection 0.02–0.045 with a fixed reflection map – like the reference.</summary>
    Ok,

    /// <summary>Reflection below 0.02 – not visible in game (brick 0.007).</summary>
    Weak,

    /// <summary>Reflection above 0.045 – towards „gel“ (0.067).</summary>
    Strong,

    /// <summary>The gloss mask is (almost) empty – the gloss does nothing; the mask range has to change.</summary>
    EmptyMask,

    /// <summary>Strength fits, but the VMT reflects the map's own cubemap – gave no visible reflection on the reference deck.</summary>
    LocalCubemap,

    /// <summary>Gloss 0 – matte on purpose.</summary>
    Matte,

    /// <summary>Metal profile – shines more on purpose, the wood reference does not apply.</summary>
    Metal,
}

/// <summary>What the deployed VMT and textures really do: mean of the gloss mask × <c>$envmaptint</c>.</summary>
public sealed record DeployedGloss(double MaskMean, double Tint, string? Envmap)
{
    public double Strength => MaskMean * Tint;

    /// <summary>The VMT reflects the map's own cubemap (<c>env_cubemap</c>), not a fixed one.</summary>
    public bool LocalCubemap => string.Equals(Envmap, "env_cubemap", StringComparison.OrdinalIgnoreCase);
}

/// <summary>One row of the „Poly Haven materials“ list; <c>Area</c> = square metres in all maps the game loads, with renamed
/// copies of the same texture (005n, relief variants), <c>Maps</c> = how many maps.</summary>
public sealed record MaterialGloss(string Material, string Asset, string? Profile, DeployedGloss Deployed, GlossState State, bool AoMask,
    double Area = 0, int Maps = 0);

/// <summary>
/// Measures the deployed gloss of Poly Haven materials (custom_src\pbr_surfaces): the mask is the alpha of
/// <c>_normal.vtf</c> (with <c>$normalmapalphaenvmapmask</c>) or <c>_mask.vtf</c>; strength = mask mean × tint.
/// Reference 20 Nov: ~0.03 with the fixed cubemap; &lt; 0.01 invisible, 0.067 gel.
/// </summary>
public static partial class DeployedGlossReader
{
    public const double ReferenceStrength = 0.03;

    public const double OkLow = 0.02;

    public const double OkHigh = 0.045;

    /// <summary>Mask mean below this = empty mask (plaster 0.000–0.002).</summary>
    public const double EmptyMean = 0.005;

    [GeneratedRegex("\"\\$envmaptint\"\\s+\"\\[\\s*([0-9.]+)", RegexOptions.IgnoreCase)]
    private static partial Regex TintRx();

    [GeneratedRegex("\"\\$envmap\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex EnvRx();

    [GeneratedRegex("\"?\\$envmap\"?\\s", RegexOptions.IgnoreCase)]
    private static partial Regex AnyEnvRx();

    /// <summary>Gloss of the deployed VMT of <paramref name="material"/>, or null when pbr_surfaces has no VMT for it.</summary>
    public static DeployedGloss? Read(string customSrc, string material)
    {
        ArgumentNullException.ThrowIfNull(material);
        var dir = Path.Combine(customSrc, PolyHavenPaths.OutDir, "materials");
        var vmt = Path.Combine(dir, material.Replace('/', Path.DirectorySeparatorChar) + ".vmt");
        if (!File.Exists(vmt))
        {
            return null;
        }

        var text = File.ReadAllText(vmt);
        var tint = TintRx().Match(text) is { Success: true } m ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        var env = EnvRx().Match(text) is { Success: true } e ? e.Groups[1].Value : null;
        var tex = Path.Combine(dir, PolyHavenPaths.OutDir, material.Replace('/', '_'));
        double mean = 0;
        if (tint > 0)
        {
            if (text.Contains("$normalmapalphaenvmapmask", StringComparison.OrdinalIgnoreCase) && File.Exists(tex + "_normal.vtf"))
            {
                mean = AlphaMean(File.ReadAllBytes(tex + "_normal.vtf"));
            }
            else if (File.Exists(tex + "_mask.vtf"))
            {
                mean = GreyMean(File.ReadAllBytes(tex + "_mask.vtf"));
            }
        }

        return new DeployedGloss(Math.Round(mean, 4), tint, env);
    }

    public static GlossState Classify(DeployedGloss gloss, string? profile)
    {
        ArgumentNullException.ThrowIfNull(gloss);
        if (gloss.Tint <= 0)
        {
            return GlossState.Matte;
        }

        if (profile?.StartsWith("metal", StringComparison.OrdinalIgnoreCase) == true)
        {
            return GlossState.Metal;
        }

        if (gloss.MaskMean < EmptyMean)
        {
            return GlossState.EmptyMask;
        }

        return gloss.Strength < OkLow ? GlossState.Weak
            : gloss.Strength > OkHigh ? GlossState.Strong
            : gloss.LocalCubemap ? GlossState.LocalCubemap
            : GlossState.Ok;
    }

    [GeneratedRegex("\"?\\$basetexture\"?\\s+\"?([^\"\\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex BaseTextureRx();

    /// <summary>
    /// Area (m²) and number of maps per surveyed material: its own faces plus faces of every other world material whose
    /// winning VMT (custom_src) uses the same <c>pbr_surfaces/&lt;tag&gt;</c> base texture – map renames like 005n/005r
    /// and the relief variants.
    /// </summary>
    public static IReadOnlyList<MaterialGloss> WithArea(IReadOnlyList<MaterialGloss> rows, GameFileSystem fs,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, MaterialFaces>> index)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(index);
        var byTex = rows.ToDictionary(r => PolyHavenPaths.OutDir + "/" + r.Material.Replace('/', '_'), r => r.Material, StringComparer.OrdinalIgnoreCase);
        var owner = rows.ToDictionary(r => r.Material, r => r.Material, StringComparer.Ordinal);
        foreach (var name in index.Values.SelectMany(m => m.Keys).Distinct(StringComparer.Ordinal))
        {
            if (owner.ContainsKey(name))
            {
                continue;
            }

            var rel = $"materials/{name}.vmt";
            if (fs.Winner(rel) is not { Kind: SourceKind.Dir } src)
            {
                continue;
            }

            if (BaseTextureRx().Match(GamePath.DecodeText(src.Read(rel))) is { Success: true } m
                && byTex.TryGetValue(m.Groups[1].Value.Replace('\\', '/'), out var mat))
            {
                owner[name] = mat;
            }
        }

        var area = new Dictionary<string, double>(StringComparer.Ordinal);
        var maps = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var (map, mats) in index)
        {
            foreach (var (name, f) in mats)
            {
                if (owner.TryGetValue(name, out var mat))
                {
                    area[mat] = area.GetValueOrDefault(mat) + (f.Area * MaterialFaces.SquareMetresPerUnit);
                    (maps.TryGetValue(mat, out var set) ? set : maps[mat] = new HashSet<string>(StringComparer.Ordinal)).Add(map);
                }
            }
        }

        return rows.Select(r => r with
        {
            Area = Math.Round(area.GetValueOrDefault(r.Material), 1, MidpointRounding.ToEven),
            Maps = maps.TryGetValue(r.Material, out var s) ? s.Count : 0,
        }).OrderByDescending(r => r.Area).ThenBy(r => r.Material, StringComparer.Ordinal).ToList();
    }

    /// <summary>The HL2 original (the first provider that is neither pbr_surfaces nor 0_fixes) has <c>$envmap</c>.</summary>
    public static bool OriginalHasEnvmap(GameFileSystem fs, string material)
    {
        ArgumentNullException.ThrowIfNull(fs);
        var rel = $"materials/{material}.vmt";
        var src = fs.Providers(rel).FirstOrDefault(s => !string.Equals(s.Label, PolyHavenPaths.OutDir, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(s.Label, "0_fixes", StringComparison.OrdinalIgnoreCase));
        return src is not null && AnyEnvRx().IsMatch(GamePath.DecodeText(src.Read(rel)));
    }

    /// <summary>Every recipe with a Poly Haven asset whose material is deployed, measured and classified.</summary>
    public static IReadOnlyList<MaterialGloss> Survey(string recipesText, string customSrc)
    {
        ArgumentNullException.ThrowIfNull(recipesText);
        var rows = new List<MaterialGloss>();
        foreach (var raw in recipesText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.Split('#')[0];
            var tok = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tok.Length < 2 || !tok[0].Contains('/', StringComparison.Ordinal) || tok[1] == "-"
                || tok[1].StartsWith("like:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var mat = tok[0].ToLowerInvariant();
            if (Read(customSrc, mat) is not { } d)
            {
                continue;
            }

            var profile = tok.Length > 2 ? tok[2] : null;
            rows.Add(new MaterialGloss(mat, tok[1], profile, d, Classify(d, profile), RecipeOptions.Option(raw, "gloss_ao_low") is not null));
        }

        return rows.OrderBy(r => r.Material, StringComparer.Ordinal).ToList();
    }

    /// <summary>Mean alpha (0–1) of a DXT5 VTF (mask of <c>$normalmapalphaenvmapmask</c>).</summary>
    public static double AlphaMean(ReadOnlySpan<byte> vtf) => VtfDecoder.DecodeAlpha(vtf) is { } a ? Mean(a.Rgb) : 0;

    /// <summary>Mean grey (0–1) of a mask VTF – a smaller mip is enough for the mean.</summary>
    public static double GreyMean(ReadOnlySpan<byte> vtf) => Mean(VtfDecoder.Decode(vtf, 512).Image.Rgb);

    private static double Mean(byte[] rgb)
    {
        long sum = 0;
        for (var i = 1; i < rgb.Length; i += 3)
        {
            sum += rgb[i];
        }

        return rgb.Length == 0 ? 0 : sum / (rgb.Length / 3.0) / 255.0;
    }
}
