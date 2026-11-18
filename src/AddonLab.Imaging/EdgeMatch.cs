using AddonLab.Imaging.Png;

namespace AddonLab.Imaging;

/// <summary>
/// Seamless edges WITHOUT cropping (app addition, 18 Nov – not in <c>tile_prep.py</c>): for a texture with a fixed layout
/// (door, window, cornice – mapped exactly onto the geometry) the crossfade of <see cref="TilePrep.Prep"/> would cut
/// <c>ox</c> pixels and the later fit to the target ratio would scale and shift the whole layout (plasterwall029e: door
/// 10 % wider, top and bottom cut). Here the image keeps its size and every pixel its place; only the low-frequency tone
/// difference across the wrap seam is spread over a band at both edges, half on each side.
/// </summary>
public static class EdgeMatch
{
    /// <summary>Columns / rows averaged on each side of the seam (one pixel is noise).</summary>
    public const int Sample = 4;

    /// <summary>Radius of the box blur along the seam, so the correction follows tone, not single grains.</summary>
    public const int Smooth = 8;

    /// <summary>Matches the left/right edges over <paramref name="bandX"/> px and top/bottom over <paramref name="bandY"/> px (0 = axis untouched).</summary>
    public static (int W, int H) Match(string src, string output, int bandX, int bandY)
    {
        var img = PngCodec.Decode(File.ReadAllBytes(src)).Rgb;
        var (w, h) = (img.Width, img.Height);
        var rgb = img.Rgb.ToArray();
        if (bandX > 0)
        {
            Axis(rgb, w, Math.Min(bandX, w / 2), (i, k) => (k, i), (i, k) => (w - 1 - k, i), h);
        }

        if (bandY > 0)
        {
            Axis(rgb, w, Math.Min(bandY, h / 2), (i, k) => (i, k), (i, k) => (i, h - 1 - k), w);
        }

        File.WriteAllBytes(output, PngCodec.EncodeRgb(new RgbImage(w, h, rgb)));
        return (w, h);
    }

    /// <summary>
    /// One seam: <paramref name="first"/>(i, k) / <paramref name="second"/>(i, k) = pixel k steps from the first / second
    /// edge at position i along the seam (<paramref name="length"/> positions).
    /// </summary>
    private static void Axis(byte[] rgb, int w, int band, Func<int, int, (int X, int Y)> first, Func<int, int, (int X, int Y)> second, int length)
    {
        var diff = new double[length * 3];
        var n = Math.Min(Sample, band);
        for (var i = 0; i < length; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                double a = 0, b = 0;
                for (var k = 0; k < n; k++)
                {
                    a += At(rgb, w, first(i, k), c);
                    b += At(rgb, w, second(i, k), c);
                }

                diff[(i * 3) + c] = (b - a) / n;
            }
        }

        var smooth = new double[diff.Length];
        for (var i = 0; i < length; i++)
        {
            for (var c = 0; c < 3; c++)
            {
                double s = 0;
                var cnt = 0;
                for (var j = Math.Max(0, i - Smooth); j <= Math.Min(length - 1, i + Smooth); j++)
                {
                    s += diff[(j * 3) + c];
                    cnt++;
                }

                smooth[(i * 3) + c] = s / cnt;
            }
        }

        for (var i = 0; i < length; i++)
        {
            for (var k = 0; k < band; k++)
            {
                var f = 0.5 * (1 - ((k + 0.5) / band));
                for (var c = 0; c < 3; c++)
                {
                    var d = smooth[(i * 3) + c] * f;
                    Add(rgb, w, first(i, k), c, d);
                    Add(rgb, w, second(i, k), c, -d);
                }
            }
        }
    }

    private static double At(byte[] rgb, int w, (int X, int Y) p, int c) => rgb[(((p.Y * w) + p.X) * 3) + c];

    private static void Add(byte[] rgb, int w, (int X, int Y) p, int c, double d)
    {
        var i = (((p.Y * w) + p.X) * 3) + c;
        rgb[i] = (byte)Math.Clamp((int)Math.Round(rgb[i] + d, MidpointRounding.ToEven), 0, 255);
    }
}
