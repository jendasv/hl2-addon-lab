using AddonLab.Imaging.Png;

namespace AddonLab.Core.Relief;

/// <summary>
/// The gloss mask surf.py/pbrtool makes from the roughness map: <c>clamp((1 - rough - low) / (high - low))</c>.
/// <see cref="Cover"/> = share of the surface with a visible mask (&gt; 2 %); <see cref="Dead"/> = the gloss slider would do
/// nothing (19. 11.: brick_wall_006 smoothness 0.14–0.28 under the default range 0.3–0.9 → mask 0 everywhere).
/// </summary>
public sealed record GlossMaskStats(double Low, double High, double Cover, double Mean, double SmoothP5, double SmoothP95,
    double SmoothP80 = 0, IReadOnlyList<double>? Histogram = null)
{
    /// <summary>
    /// Mean reflection (mask × gloss) of the fine-shine preset. Measured in game 19 Nov on brick_wall_006: 0.006–0.008 is
    /// not visible at all, 0.067 (mask 0.44 × 0.15) looks like gel → aim at about a third of the gel.
    /// </summary>
    public const double SubtleStrength = 0.02;

    public const double MaxTint = 0.6;

    /// <summary>Gloss for <see cref="Subtle"/> giving <see cref="SubtleStrength"/> (0.05–0.6).</summary>
    public double SubtleTint
    {
        get
        {
            var (lo, hi) = Subtle;
            var mean = GlossMask.MeanOf(Histogram ?? [], lo, hi);
            return mean <= 0 ? MaxTint : Math.Round(Math.Clamp(SubtleStrength / mean, 0.05, MaxTint), 2, MidpointRounding.ToEven);
        }
    }

    /// <summary>
    /// Range for a fine shine: only the smoothest ~20 % of the surface (from the 80th percentile of smoothness) up to a bit
    /// above the 95th – brick_wall_006: 0.22–0.28 → mask on ~24 % of the surface, mortar matte.
    /// </summary>
    public (double Low, double High) Subtle =>
        (Math.Round(SmoothP80, 2, MidpointRounding.ToEven), Math.Round(Math.Min(1, Math.Max(SmoothP95, SmoothP80) + 0.04), 2, MidpointRounding.ToEven));

    public const double DeadCover = 0.05;

    public bool Dead => Cover < DeadCover;

    /// <summary>Range covering the asset's smoothness (5th–95th percentile, 0.05 steps, at least 0.1 wide).</summary>
    public (double Low, double High) Suggested
    {
        get
        {
            var lo = Math.Floor(SmoothP5 * 20) / 20;
            var hi = Math.Ceiling(SmoothP95 * 20) / 20;
            if (hi - lo < 0.1)
            {
                hi = lo + 0.1;
            }

            return (Math.Round(Math.Clamp(lo, 0, 0.9), 2), Math.Round(Math.Clamp(hi, 0.1, 1), 2));
        }
    }
}

public static class GlossMask
{
    /// <summary>Statistics of the mask from a roughness PNG (every 4th pixel of every 4th row, red channel).</summary>
    public static GlossMaskStats Analyze(string roughPng, double low, double high)
    {
        var img = PngCodec.Decode(File.ReadAllBytes(roughPng)).Rgb;
        var smooth = new List<double>(img.Width * img.Height / 16);
        for (var y = 0; y < img.Height; y += 4)
        {
            var row = img.Row(y);
            for (var x = 0; x < img.Width; x += 4)
            {
                smooth.Add(1.0 - (row[x * 3] / 255.0));
            }
        }

        return Stats(smooth, low, high);
    }

    public const int Bins = 101;

    /// <summary>Mean mask of a range from the smoothness histogram (the window computes the same in relief.ts).</summary>
    public static double MeanOf(IReadOnlyList<double> histogram, double low, double high)
    {
        ArgumentNullException.ThrowIfNull(histogram);
        var span = Math.Max(high - low, 1e-6);
        var last = Math.Max(histogram.Count - 1, 1);
        double mean = 0;
        for (var i = 0; i < histogram.Count; i++)
        {
            mean += Math.Clamp(((double)i / last - low) / span, 0, 1) * histogram[i];
        }

        return mean;
    }

    public static GlossMaskStats Stats(IReadOnlyList<double> smooth, double low, double high)
    {
        ArgumentNullException.ThrowIfNull(smooth);
        if (smooth.Count == 0)
        {
            return new GlossMaskStats(low, high, 0, 0, 0, 0, 0, new double[Bins]);
        }

        var span = Math.Max(high - low, 1e-6);
        int cover = 0;
        double sum = 0;
        foreach (var s in smooth)
        {
            var m = Math.Clamp((s - low) / span, 0, 1);
            sum += m;
            cover += m > 0.02 ? 1 : 0;
        }

        var sorted = smooth.Order().ToArray();
        double P(double q) => sorted[Math.Min(sorted.Length - 1, (int)(q * sorted.Length))];
        // share of the surface per smoothness step of 0.01 – the window computes the cover of any range live
        var hist = new double[Bins];
        foreach (var s in smooth)
        {
            hist[(int)Math.Round(Math.Clamp(s, 0, 1) * (Bins - 1), MidpointRounding.ToEven)] += 1.0 / smooth.Count;
        }

        return new GlossMaskStats(low, high, (double)cover / smooth.Count, sum / smooth.Count, P(0.05), P(0.95), P(0.80), hist);
    }

    /// <summary>The asset's roughness PNG downloaded by surf.py (<c>work\pbr\src\&lt;asset&gt;\&lt;asset&gt;_rough_&lt;res&gt;.png</c>), or null.</summary>
    public static string? RoughPath(string addonlabRoot, string asset, string res = "2k")
    {
        var dir = Path.Combine(addonlabRoot, "work", "pbr", "src", asset.Replace(':', '_'));
        var p = Path.Combine(dir, $"{asset}_rough_{res}.png");
        if (File.Exists(p))
        {
            return p;
        }

        return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, $"{asset}_rough_*.png").Order(StringComparer.Ordinal).FirstOrDefault() : null;
    }
}
