namespace AddonLab.Imaging;

/// <summary>Port of <c>own_alpha.bilinear</c> (spec imaging.md §7): single channel w×h → W×H, pixel centres, wrapping edges.</summary>
public static class OwnAlpha
{
    public static double[][] Bilinear(double[][] grid, int w, int h, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var output = new double[height][];
        for (var yy = 0; yy < height; yy++)
        {
            var fy = ((yy + 0.5) * h / height) - 0.5;
            var y0 = (int)Math.Floor(fy);
            var ty = fy - y0;
            double[] r0 = grid[Mod(y0, h)], r1 = grid[Mod(y0 + 1, h)];
            var row = new double[width];
            for (var xx = 0; xx < width; xx++)
            {
                var fx = ((xx + 0.5) * w / width) - 0.5;
                var x0 = (int)Math.Floor(fx);
                var tx = fx - x0;
                int a = Mod(x0, w), b = Mod(x0 + 1, w);
                row[xx] = (((r0[a] * (1 - tx)) + (r0[b] * tx)) * (1 - ty)) + (((r1[a] * (1 - tx)) + (r1[b] * tx)) * ty);
            }

            output[yy] = row;
        }

        return output;
    }

    /// <summary>Python <c>%</c> (sign of the divisor).</summary>
    private static int Mod(int a, int n) => ((a % n) + n) % n;
}
