namespace AddonLab.Imaging;

/// <summary>
/// Structural similarity (Wang et al. 2004) on luma (BT.601), Gaussian window 11×11 σ 1.5, K1 0.01, K2 0.03, L 255;
/// mean over the valid area. Used for upscaler parity (PLAN §8: SSIM ≥ 0.98 against Upscayl).
/// </summary>
public static class Ssim
{
    private const int Radius = 5;
    private const double C1 = 0.01 * 255 * 0.01 * 255;
    private const double C2 = 0.03 * 255 * 0.03 * 255;

    public static double Compute(RgbImage a, RgbImage b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Width != b.Width || a.Height != b.Height)
        {
            throw new ArgumentException($"Size differs: {a.Width}x{a.Height} vs {b.Width}x{b.Height}.");
        }

        int w = a.Width, h = a.Height;
        var x = Luma(a);
        var y = Luma(b);
        var xx = new double[x.Length];
        var yy = new double[x.Length];
        var xy = new double[x.Length];
        for (var i = 0; i < x.Length; i++)
        {
            xx[i] = x[i] * x[i];
            yy[i] = y[i] * y[i];
            xy[i] = x[i] * y[i];
        }

        var k = Kernel();
        var mx = Blur(x, w, h, k);
        var my = Blur(y, w, h, k);
        var sxx = Blur(xx, w, h, k);
        var syy = Blur(yy, w, h, k);
        var sxy = Blur(xy, w, h, k);
        double sum = 0;
        long n = 0;
        for (var j = Radius; j < h - Radius; j++)
        {
            for (var i = Radius; i < w - Radius; i++)
            {
                var p = (j * w) + i;
                double ux = mx[p], uy = my[p];
                double vx = sxx[p] - (ux * ux), vy = syy[p] - (uy * uy), cxy = sxy[p] - (ux * uy);
                sum += ((2 * ux * uy) + C1) * ((2 * cxy) + C2) / (((ux * ux) + (uy * uy) + C1) * (vx + vy + C2));
                n++;
            }
        }

        return n == 0 ? 1.0 : sum / n;
    }

    private static double[] Luma(RgbImage img)
    {
        var d = new double[img.Width * img.Height];
        var rgb = img.Rgb;
        for (var i = 0; i < d.Length; i++)
        {
            d[i] = (0.299 * rgb[i * 3]) + (0.587 * rgb[(i * 3) + 1]) + (0.114 * rgb[(i * 3) + 2]);
        }

        return d;
    }

    private static double[] Kernel()
    {
        var k = new double[(2 * Radius) + 1];
        double s = 0;
        for (var i = -Radius; i <= Radius; i++)
        {
            k[i + Radius] = Math.Exp(-(i * i) / (2 * 1.5 * 1.5));
            s += k[i + Radius];
        }

        for (var i = 0; i < k.Length; i++)
        {
            k[i] /= s;
        }

        return k;
    }

    /// <summary>Separable Gaussian; edges clamped (only the valid interior is averaged anyway).</summary>
    private static double[] Blur(double[] src, int w, int h, double[] k)
    {
        var tmp = new double[src.Length];
        var dst = new double[src.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                double s = 0;
                for (var i = -Radius; i <= Radius; i++)
                {
                    s += k[i + Radius] * src[(y * w) + Math.Clamp(x + i, 0, w - 1)];
                }

                tmp[(y * w) + x] = s;
            }
        }

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                double s = 0;
                for (var i = -Radius; i <= Radius; i++)
                {
                    s += k[i + Radius] * tmp[(Math.Clamp(y + i, 0, h - 1) * w) + x];
                }

                dst[(y * w) + x] = s;
            }
        }

        return dst;
    }
}
