using System.Globalization;
using AddonLab.Imaging.Png;

namespace AddonLab.Imaging;

/// <summary>Result of <see cref="TilePrep.AutoCrop"/>: crop rectangle, joint axis and the oracle's printed line.</summary>
public sealed record AutoCropResult(int[] Crop, string Axis, string Message);

/// <summary>Port of <c>tools\tile_prep.py</c> (spec imaging.md §6): crop + edge blending, n×n repeat, automatic crop.</summary>
public static class TilePrep
{
    /// <summary><c>prep(src, out, crop, ox, oy)</c> → (w, h).</summary>
    public static (int W, int H) Prep(string src, string output, int[]? crop, int ox, int oy)
    {
        var img = PngCodec.Decode(File.ReadAllBytes(src)).Rgb;
        var (w, h) = (img.Width, img.Height);
        var (x0, y0, x1, y1) = crop is null ? (0, 0, w, h) : (crop[0], crop[1], crop[2], crop[3]);
        var rows = new List<byte[]>();
        for (var y = y0; y < y1; y++)
        {
            var row = img.Row(PyIndex(y, h));
            rows.Add(PySlice(row, x0 * 3, x1 * 3));
        }

        (w, h) = (x1 - x0, y1 - y0);
        if (ox != 0)
        {
            var nw = w - ox;
            for (var i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                for (var x = 0; x < ox; x++)
                {
                    var a = (x + 0.5) / ox;
                    for (var c = 0; c < 3; c++)
                    {
                        r[(x * 3) + c] = (byte)(int)Math.Round((a * r[(x * 3) + c]) + ((1 - a) * r[((nw + x) * 3) + c]), MidpointRounding.ToEven);
                    }
                }

                rows[i] = PySlice(r, 0, nw * 3);
            }

            w = nw;
        }

        if (oy != 0)
        {
            var nh = h - oy;
            for (var y = 0; y < oy; y++)
            {
                var a = (y + 0.5) / oy;
                byte[] t = rows[y], b = rows[nh + y];
                var mixed = new byte[t.Length];
                for (var i = 0; i < t.Length; i++)
                {
                    mixed[i] = (byte)(int)Math.Round((a * t[i]) + ((1 - a) * b[i]), MidpointRounding.ToEven);
                }

                rows[y] = mixed;
            }

            rows = rows[..Math.Max(0, Math.Min(nh, rows.Count))];
            h = nh;
        }

        WritePng(output, w, h, rows);
        return (w, h);
    }

    /// <summary><c>repeat(src, out, n)</c> → (w·n, h·n).</summary>
    public static (int W, int H) Repeat(string src, string output, int n)
    {
        var img = PngCodec.Decode(File.ReadAllBytes(src)).Rgb;
        var rows = new List<byte[]>();
        for (var k = 0; k < n; k++)
        {
            for (var y = 0; y < img.Height; y++)
            {
                var r = img.Row(y);
                var row = new byte[r.Length * n];
                for (var j = 0; j < n; j++)
                {
                    r.CopyTo(row.AsSpan(j * r.Length));
                }

                rows.Add(row);
            }
        }

        WritePng(output, img.Width * n, img.Height * n, rows);
        return (img.Width * n, img.Height * n);
    }

    /// <summary><c>auto_crop(src, ov)</c>; no joints → <see cref="InvalidOperationException"/> ("tile_prep: spary nenalezeny").</summary>
    public static AutoCropResult AutoCrop(string src, int ov = 96)
    {
        var img = PngCodec.Decode(File.ReadAllBytes(src)).Rgb;
        int w = img.Width, h = img.Height;
        var col = new double[w];
        for (var y = 0; y < h; y += 2)
        {
            var r = img.Row(y);
            for (var x = 0; x < w; x++)
            {
                col[x] += r[x * 3] + r[(x * 3) + 1] + r[(x * 3) + 2];
            }
        }

        var (gx, dx) = Gaps(col, w);
        var rowProfile = new double[h];
        for (var y = 0; y < h; y++)
        {
            var r = img.Row(y);
            long s = 0;
            for (var i = 0; i < r.Length; i += 6)
            {
                s += r[i];
            }

            rowProfile[y] = s;
        }

        var (gy, dy) = Gaps(rowProfile, h);
        var axis = dx >= dy ? "x" : "y";
        var (g, n, m) = axis == "x" ? (gx, w, h) : (gy, h, w);
        if (g.Count == 0)
        {
            throw new InvalidOperationException("tile_prep: spary nenalezeny");
        }

        var a0 = g[0];
        int a1;
        if (n - a0 + ov <= m)
        {
            a1 = n;
        }
        else
        {
            var fit = g.Where(x => x - a0 + ov <= m).ToList();
            a1 = fit.Count > 0 ? fit.Max() : a0 + m - ov;
        }

        var need = a1 - a0 + ov;
        var b0 = FloorDiv(m - need + 1, 2);
        int[] crop = axis == "x" ? [a0, b0, a1, b0 + need] : [b0, a0, b0 + need, a1];
        var msg = $"auto vyrez: spary {axis} {PyList(g)} -> {PyList(crop)}";
        return new AutoCropResult(crop, axis, msg);
    }

    private static (List<int> Gaps, double Depth) Gaps(double[] pr, int n)
    {
        var m = Sum(pr, 0, pr.Length) / n;
        var sm = new double[n];
        for (var i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - 2), b = Math.Min(pr.Length, i + 3);
            sm[i] = Sum(pr, a, b) / (b - a);
        }

        var g = new List<int>();
        for (var i = 2; i < n - 2; i++)
        {
            int a = Math.Max(0, i - 12), b = Math.Min(n, i + 13);
            var min = double.PositiveInfinity;
            for (var j = a; j < b; j++)
            {
                min = Math.Min(min, sm[j]);
            }

            if (sm[i] <= min && sm[i] < 0.8 * m)
            {
                g.Add(i);
            }
        }

        var depth = 0.0;
        foreach (var i in g)
        {
            depth += 1 - (sm[i] / m);
        }

        return (g, depth);
    }

    /// <summary>Python <c>sum()</c> of floats: sequential from 0.</summary>
    private static double Sum(double[] v, int from, int to)
    {
        var s = 0.0;
        for (var i = from; i < to; i++)
        {
            s += v[i];
        }

        return s;
    }

    private static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);

    private static string PyList(IEnumerable<int> v) => "[" + string.Join(", ", v.Select(x => x.ToString(CultureInfo.InvariantCulture))) + "]";

    /// <summary>Python index (negative = from the end).</summary>
    private static int PyIndex(int i, int len) => i < 0 ? i + len : i;

    /// <summary>Python slice <c>s[a:b]</c> with negative indices and clipping.</summary>
    private static byte[] PySlice(ReadOnlySpan<byte> s, int a, int b)
    {
        int start = SliceIndex(a, s.Length), stop = SliceIndex(b, s.Length);
        return stop > start ? s[start..stop].ToArray() : [];
    }

    private static int SliceIndex(int i, int len) => i < 0 ? Math.Max(0, i + len) : Math.Min(i, len);

    private static void WritePng(string path, int w, int h, List<byte[]> rows)
    {
        var rgb = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            rows[y].AsSpan(0, Math.Min(rows[y].Length, w * 3)).CopyTo(rgb.AsSpan(y * w * 3));
        }

        File.WriteAllBytes(path, PngCodec.EncodeRgb(new RgbImage(w, h, rgb)));
    }

    /// <summary>For messages: Python repr of an int list.</summary>
    public static string ListRepr(IReadOnlyList<int>? v) => v is null ? "None" : PyList(v);
}
