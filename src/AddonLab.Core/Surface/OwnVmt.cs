using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AddonLab.Core.Py;

namespace AddonLab.Core.Surface;

/// <summary>Own VMT texts of <c>own_surface.py</c> (spec own-surface.md §4, branches A and B).</summary>
public static partial class OwnVmt
{
    private const string Crlf = "\r\n";

    [GeneratedRegex("^[ \\t]*\"?\\$bumpmap\"?[ \\t]+\"[^\"]*\"[ \\t]*\\r?\\n?", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex BumpLine();

    [GeneratedRegex("\"?\\$decal\"?\\s+\"?1", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Decal();

    [GeneratedRegex("\"?\\$detailscale\"?\\s+\"?([\\d.]+)\"?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DetailScale();

    [GeneratedRegex("\"?\\$surfaceprop\"?\\s+\"?([\\w]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SurfaceProp();

    [GeneratedRegex("\"?\\$bumpmap\"?\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BumpMap();

    /// <summary><c>$bumpmap</c> of an HL2 VMT (lower case, <c>/</c>) or null.</summary>
    public static string? Hl2Bump(string hl2Text)
    {
        var m = BumpMap().Match(hl2Text);
        return m.Success ? m.Groups[1].Value.Replace('\\', '/').ToLowerInvariant() : null;
    }

    /// <summary>Header date <c>time.strftime("%d. %m.")</c>.</summary>
    public static string Day(DateTimeOffset now) => now.ToString("dd'. 'MM'.'", CultureInfo.InvariantCulture);

    /// <summary>Branch B – <c>own_vmt(hl2_text, tex, bump, r)</c>; <paramref name="bump"/> null = without a normal.</summary>
    public static string FromHl2(string hl2Text, string? bump, int r, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(hl2Text);
        hl2Text = BumpLine().Replace(hl2Text, "");
        if (Decal().IsMatch(hl2Text))
        {
            return $"// vlastni povrch (tools/own_surface.py, {Day(now)}): prekryv/obtisk - BEZ meritka (UV pres ctyruhelnik){Crlf}" + hl2Text;
        }

        var t = DetailScale().Replace(hl2Text, m =>
            "\"$detailscale\" \"" + PyFormat.Fixed(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * r, 2) + "\"");
        var rs = r.ToString(CultureInfo.InvariantCulture);
        var add = $"\t\"$basetexturetransform\" \"center 0 0 scale {rs} {rs} rotate 0 translate 0 0\"{Crlf}";
        if (bump is not null)
        {
            add = $"\t\"$bumpmap\" \"{bump.Replace('/', '\\')}\"{Crlf}" + add
                + $"\t\"$bumptransform\" \"center 0 0 scale {rs} {rs} rotate 0 translate 0 0\"{Crlf}";
        }

        var i = t.LastIndexOf('}');
        if (i < 0)
        {
            throw new FormatException("HL2 VMT without '}' (substring not found).");
        }

        return $"// vlastni povrch (tools/own_surface.py, {Day(now)}): {(bump is not null ? "normala" : "relief zapeceny v barve")} + meritko {rs}{Crlf}"
            + t[..i] + add + t[i..];
    }

    /// <summary>Branch A – own VMT with a normal, scale <paramref name="k"/>, optional reflection (<c>--odraz=cube[,tint]</c>).</summary>
    public static string WithNormal(string hl2Text, string tex, string bump, string srcRel, bool planks, bool alphaMask,
        double k, string? odraz, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(hl2Text);
        var sp = SurfaceProp().Match(hl2Text);
        var ks = PyFormat.G(k);
        var lines = new List<string>
        {
            "\"LightmappedGeneric\"", "{",
            $"\t// vlastni povrch (tools/own_surface.py, {Day(now)}): {srcRel}, normala {(planks ? "planks" : "z jasu")}, meritko {ks}"
                + (odraz is not null ? ", odraz " + odraz : ", bez odrazu"),
            $"\t\"$basetexture\" \"{tex}\"", $"\t\"$bumpmap\" \"{bump}\"",
            $"\t\"$basetexturetransform\" \"center 0 0 scale {ks} {ks} rotate 0 translate 0 0\"",
            $"\t\"$bumptransform\" \"center 0 0 scale {ks} {ks} rotate 0 translate 0 0\"",
            $"\t\"$surfaceprop\" \"{(sp.Success ? sp.Groups[1].Value : "default")}\"",
        };
        if (odraz is not null)
        {
            var parts = odraz.Split(',').Concat(["0.1"]).Take(2).ToArray();
            if (planks || alphaMask)
            {
                lines.Add("\t\"$normalmapalphaenvmapmask\" 1");
            }

            lines.Add($"\t\"$envmap\" \"{parts[0]}\"");
            lines.Add("\t\"$envmapcontrast\" 1");
            lines.Add("\t\"$envmapsaturation\" 1");
            lines.Add($"\t\"$envmaptint\" \"[ {parts[1]} {parts[1]} {parts[1]} ]\"");
        }

        lines.Add("}");
        return string.Join(Crlf, lines) + Crlf;
    }

    /// <summary>VMT bytes as latin-1; a character outside latin-1 fails like Python's UnicodeEncodeError.</summary>
    public static byte[] Latin1(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var c in text)
        {
            if (c > '\u00ff')
            {
                throw new EncoderFallbackException($"'latin-1' codec can't encode character U+{(int)c:X4}");
            }
        }

        return Encoding.Latin1.GetBytes(text);
    }
}
