using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AddonLab.Core.GameFs;
using AddonLab.Imaging.Vtf;

namespace AddonLab.Core.Analysis;

/// <summary>
/// Port of <c>povrch.analyze(mat)</c> (spec analysis.md §1). The result is a <see cref="JsonObject"/> with the oracle's
/// key order because it goes into <c>ukol_*.json</c> as <c>rozbor</c>; <see cref="MaterialAnalysis"/> reads it typed.
/// </summary>
public sealed partial class MaterialAnalyzer(GameFileSystem game, GameFileSystem baseFs)
{
    // Python \s also matches \x1c-\x1f.
    private const string Ws = @"[\s\x1c-\x1f]";

    [GeneratedRegex(@"\A" + Ws + @"*""?(\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex ShaderName();

    [GeneratedRegex(@"\$basetexturetransform""?" + Ws + @"+""[^""]*scale" + Ws + @"+([0-9.]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TransformScale();

    [GeneratedRegex(@"""?\$texscale""?" + Ws + @"+""?([0-9.]+)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex TexScale();

    public MaterialAnalysis Analyze(string mat)
    {
        ArgumentNullException.ThrowIfNull(mat);
        var v = $"materials/{mat}.vmt";
        var w = baseFs.Winner(v) ?? game.Winner(v);
        var r = new JsonObject { ["material"] = mat };
        if (w is null)
        {
            r["chyba"] = "VMT nenalezen";
            return new MaterialAnalysis(r);
        }

        var txt = GamePath.DecodeText(w.Read(v));
        var sm = ShaderName().Match(txt);
        r["shader"] = sm.Success ? sm.Groups[1].Value : null;
        r["basetex"] = Key(txt, "$basetexture");
        r["basetex2"] = Key(txt, "$basetexture2");
        r["bump"] = Key(txt, "$bumpmap");
        r["surfaceprop"] = Key(txt, "$surfaceprop");
        r["keywords"] = Key(txt, "%keywords");
        r["alphamask"] = !string.IsNullOrEmpty(Key(txt, "$basealphaenvmapmask"));
        r["translucent"] = !string.IsNullOrEmpty(Key(txt, "$translucent")) || !string.IsNullOrEmpty(Key(txt, "$alphatest"));
        var basetex = (string?)r["basetex"];
        if (string.IsNullOrEmpty(basetex))
        {
            return new MaterialAnalysis(r);
        }

        var t = $"materials/{basetex}.vtf";
        var o = baseFs.Winner(t);
        var g = game.Winner(t);
        r["hra"] = g?.Label;
        if (g is not null)
        {
            var gi = VtfHeader.Info(g.ReadHead(t, 96));
            if (gi.Error is not null)
            {
                throw new InvalidDataException($"{t}: {gi.Error}"); // KeyError 'w' in the oracle
            }

            r["hra_rozmer"] = new JsonArray(gi.W, gi.H);
            var gv = game.Winner(v);
            var gt = gv is not null ? GamePath.DecodeText(gv.Read(v)) : string.Empty;
            var m = TransformScale().Match(gt);
            if (!m.Success)
            {
                m = TexScale().Match(gt);
            }

            r["hra_meritko"] = m.Success ? PyNumbers.Float(m.Groups[1].Value) : 1.0;
        }

        if (o is null)
        {
            return new MaterialAnalysis(r);
        }

        var data = o.Read(t);
        var img = VtfDecoder.Decode(data, 4096).Image;
        int ow = img.Width, oh = img.Height;
        r["hl2_rozmer"] = new JsonArray(ow, oh);
        var rgb = img.Rgb;
        int Lum(int y, int x)
        {
            var i = ((y * ow) + x) * 3;
            return rgb[i] + rgb[i + 1] + rgb[i + 2];
        }

        int x0 = ow, y0 = oh, x1 = 0, y1 = 0;
        for (var y = 0; y < oh; y++)
        {
            for (var x = 0; x < ow; x++)
            {
                if (Lum(y, x) > 24)
                {
                    x0 = Math.Min(x0, x);
                    y0 = Math.Min(y0, y);
                    x1 = Math.Max(x1, x + 1);
                    y1 = Math.Max(y1, y + 1);
                }
            }
        }

        if (x1 <= x0)
        {
            (x0, y0, x1, y1) = (0, 0, ow, oh);
        }

        if (x1 - x0 > 0.92 * ow)
        {
            (x0, x1) = (0, ow);
        }

        if (y1 - y0 > 0.92 * oh)
        {
            (y0, y1) = (0, oh);
        }

        r["vyuzito"] = new JsonArray(x0, y0, x1, y1);
        if ((x0, y0, x1, y1) == (0, 0, ow, oh))
        {
            double Edge(int a, int b, int n, Func<int, int, int> f)
            {
                long s = 0;
                for (var i = 0; i < n; i++)
                {
                    s += Math.Abs(f(i, a) - f(i, b));
                }

                return s / (double)Math.Max(1, n);
            }

            var ex = Edge(0, ow - 1, oh, Lum) / Math.Max(1.0, Edge(0, 1, oh, Lum));
            var ey = Edge(0, oh - 1, ow, (i, y) => Lum(y, i)) / Math.Max(1.0, Edge(0, 1, ow, (i, y) => Lum(y, i)));
            r["bezesva"] = ex < 2.5 && ey < 2.5;
            if (ex < 2.5 != ey < 2.5 && ow == oh && !mat.StartsWith("props/", StringComparison.Ordinal))
            {
                // seamless in one direction only (13 Nov, cliffface001a: left/right tiles, grass on top, scree below);
                // squares only – 4:1 bands and signs have their own recipe, blending would break the layout
                r["bezesva_smer"] = ex < 2.5 ? "x" : "y";
            }
        }
        else
        {
            r["bezesva"] = false;
        }

        double gx = 0, gy = 0;
        for (var y = y0 + 1; y < y1 - 1; y += 2)
        {
            for (var x = x0 + 1; x < x1 - 1; x += 2)
            {
                gx += Math.Abs(Lum(y, x + 1) - Lum(y, x - 1));
                gy += Math.Abs(Lum(y + 1, x) - Lum(y - 1, x));
            }
        }

        r["struktura"] = gy > 1.3 * gx ? "vodorovna" : gx > 1.3 * gy ? "svisla" : "bez smeru";
        r["alfa"] = VtfDecoder.DecodeAlpha(data) is not null;
        return new MaterialAnalysis(r);
    }

    /// <summary>
    /// <c>key(k)</c>: <c>(?im)^\s*"?k"?\s+"?([^"\r\n]+?)"?\s*(//.*)?$</c>, first match → strip, <c>\</c> → <c>/</c>, lower.
    /// </summary>
    internal static string? Key(string txt, string k)
    {
        var pattern = "^" + Ws + "*\"?" + Regex.Escape(k) + "\"?" + Ws + "+\"?([^\"\\r\\n]+?)\"?" + Ws + "*(//.*)?$";
        var m = Regex.Match(txt, pattern, RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
        return m.Success ? PyStrip(m.Groups[1].Value).Replace('\\', '/').ToLowerInvariant() : null;
    }

    /// <summary>Python <c>str.strip()</c> (Unicode whitespace incl. \x1c-\x1f).</summary>
    internal static string PyStrip(string s) => s.Trim().Trim('\x1c', '\x1d', '\x1e', '\x1f').Trim();
}

/// <summary>Python <c>float()</c> for the oracle's numeric regex groups.</summary>
internal static class PyNumbers
{
    public static double Float(string s)
    {
        if (s.Count(c => c == '.') > 1 || !s.Any(char.IsAsciiDigit))
        {
            throw new FormatException($"could not convert string to float: '{s}'");
        }

        return double.Parse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }
}
