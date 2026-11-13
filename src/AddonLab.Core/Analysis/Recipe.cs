using System.Globalization;
using System.Text.RegularExpressions;
using AddonLab.Core.Py;

namespace AddonLab.Core.Analysis;

/// <summary>Result of <c>recipe(a, normal_z)</c>: own_surface options, category, floor and planks flags.</summary>
public sealed record SurfaceRecipe(IReadOnlyList<string> Options, string? Category, bool Floor, bool Planks);

/// <summary>Ports of <c>povrch.category</c>, <c>ratio</c>, <c>recipe</c> (spec analysis.md §2–4) – pure functions.</summary>
public static partial class Recipe
{
    private static readonly string[] Categories = ["wood", "concrete", "plaster", "brick", "metal", "stone", "tile", "dirt"];

    [GeneratedRegex("floor|plank|board", RegexOptions.CultureInvariant)]
    private static partial Regex PlankNames();

    [GeneratedRegex("gravel|dirt|ground|rock|stone|sand|concrete|asphalt|cobble", RegexOptions.CultureInvariant)]
    private static partial Regex GrainyNames();

    public static string? Category(string mat, string? surfaceProp)
    {
        ArgumentNullException.ThrowIfNull(mat);
        var sp = surfaceProp ?? string.Empty;
        foreach (var k in Categories)
        {
            if (mat.StartsWith(k + "/", StringComparison.Ordinal) || sp.ToLowerInvariant().Contains(k, StringComparison.Ordinal))
            {
                return k;
            }
        }

        if (mat.Contains("gravel", StringComparison.Ordinal) || sp.Contains("gravel", StringComparison.Ordinal))
        {
            return "dirt";
        }

        return mat.Contains("rock", StringComparison.Ordinal) || mat.Contains("cobble", StringComparison.Ordinal) ? "stone" : null;
    }

    /// <summary><c>ratio(w, h)</c>: nearest <c>a:b</c> with a, b ∈ 1..5 (ties: smaller a, then smaller b).</summary>
    public static string Ratio(int w, int h)
    {
        var q = w / (double)h;
        (double D, int A, int B) best = (double.PositiveInfinity, 0, 0);
        for (var a = 1; a < 6; a++)
        {
            for (var b = 1; b < 6; b++)
            {
                var d = Math.Abs(q - (a / (double)b));
                if (d < best.D)
                {
                    best = (d, a, b); // iteration order already gives the tuple tie-break
                }
            }
        }

        return string.Create(CultureInfo.InvariantCulture, $"{best.A}:{best.B}");
    }

    public static SurfaceRecipe From(MaterialAnalysis a, double? normalZ)
    {
        ArgumentNullException.ThrowIfNull(a);
        var (ow, oh) = a.Hl2Size ?? throw new InvalidOperationException("Analysis without hl2_rozmer.");
        var r = Math.Max(1, 2048 / Math.Max(ow, oh));
        var (x0, y0, x1, y1) = a.Used;
        var o = new List<string>();
        var inv = CultureInfo.InvariantCulture;
        if (x1 - x0 < ow)
        {
            o.Add(string.Create(inv, $"--sirka={(x1 - x0) * r}"));
        }

        if (y1 - y0 < oh)
        {
            o.Add(string.Create(inv, $"--vyska={(y1 - y0) * r}"));
        }

        if ((x0, y0, x1, y1) != (0, 0, ow, oh))
        {
            o.Add(string.Create(inv, $"--oblast={x0},{y0},{x1},{y1}"));
            o.Add("--stretch=1");
        }

        var mat = a.Material;
        var kat = Category(mat, a.SurfaceProp);
        var floor = normalZ is { } nz && nz > 0.7;
        var planks = kat == "wood" && (floor || PlankNames().IsMatch(mat)) && o.Count == 0;

        string k;
        if (a.GameSize is { } gs)
        {
            var kk = 2048.0 * a.GameScale / gs.W;
            var rounded = Math.Round(kk, MidpointRounding.ToEven);
            k = Math.Abs(kk - rounded) < 0.05 ? PyFormat.D(rounded) : PyFormat.Repr(PyFormat.Round(kk, 2));
        }
        else
        {
            k = r.ToString(inv);
        }

        var bump = !string.IsNullOrEmpty(a.Bump);
        if (planks)
        {
            o.AddRange(["--crop=auto", "--normala=planks", "--relief=0.35"]);
            if (bump)
            {
                o.AddRange(["--meritko=" + k, "--odraz=pbr_surfaces/cube_uvnitr,0.08"]);
            }
        }
        else if (bump && floor && kat != "dirt")
        {
            o.AddRange(["--meritko=" + k, "--odraz=pbr_surfaces/cube_uvnitr,0.06"]);
        }

        var grainy = GrainyNames().IsMatch(mat);
        if (bump && !planks && kat is "dirt" or "stone" or "concrete" or "tile" or null && grainy)
        {
            o.Add("--normala=hladka");
        }

        if ((mat.StartsWith("overlays/", StringComparison.Ordinal) || mat.StartsWith("decals/", StringComparison.Ordinal)) && a.Alpha)
        {
            o.Add("--alfa=hl2");
            if (grainy)
            {
                o.AddRange(["--prolnutx=96", "--prolnuty=96", "--opakovat=2"]);
            }
        }

        // the generator cannot make a seamless image -> blend the tiling direction while processing (13 Nov)
        if (a.SeamlessAxis is { } axis && !planks && !o.Any(x => x.StartsWith("--prolnut", StringComparison.Ordinal)))
        {
            o.Add($"--prolnut{axis}=96");
        }

        return new SurfaceRecipe(o, kat, floor, planks);
    }
}
