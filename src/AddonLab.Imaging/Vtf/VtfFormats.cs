namespace AddonLab.Imaging.Vtf;

/// <summary>VTF image formats and mip sizes (port of <c>srclib.VTF_FORMATS</c>, <c>DXT</c>, <c>mip_bytes</c>; spec imaging.md §1).</summary>
public static class VtfFormats
{
    /// <summary>Format id → (name, bytes per pixel). DXT formats use 0.5 or 1.</summary>
    public static IReadOnlyDictionary<int, (string Name, double Bpp)> All { get; } = new Dictionary<int, (string, double)>
    {
        [0] = ("RGBA8888", 4),
        [1] = ("ABGR8888", 4),
        [2] = ("RGB888", 3),
        [3] = ("BGR888", 3),
        [4] = ("RGB565", 2),
        [5] = ("I8", 1),
        [6] = ("IA88", 2),
        [7] = ("P8", 1),
        [8] = ("A8", 1),
        [9] = ("RGB888_BLUESCREEN", 3),
        [10] = ("BGR888_BLUESCREEN", 3),
        [11] = ("ARGB8888", 4),
        [12] = ("BGRA8888", 4),
        [13] = ("DXT1", 0.5),
        [14] = ("DXT3", 1),
        [15] = ("DXT5", 1),
        [16] = ("BGRX8888", 4),
        [17] = ("BGR565", 2),
        [18] = ("BGRX5551", 2),
        [19] = ("BGRA4444", 2),
        [20] = ("DXT1_ONEBITALPHA", 0.5),
        [21] = ("BGRA5551", 2),
        [22] = ("UV88", 2),
        [23] = ("UVWQ8888", 4),
        [24] = ("RGBA16161616F", 8),
        [25] = ("RGBA16161616", 8),
        [26] = ("UVLX8888", 4),
    };

    /// <summary>Flag bit → name, in <c>srclib.VTF_FLAGS</c> order (NORMAL is wrongly 0x800000 there – display only).</summary>
    public static IReadOnlyList<(uint Bit, string Name)> FlagNames { get; } =
    [
        (0x4, "CLAMPS"), (0x8, "CLAMPT"), (0x100, "NOMIP"), (0x200, "NOLOD"), (0x4000, "ENVMAP"),
        (0x800000, "NORMAL"), (0x2000, "EIGHTBITALPHA"), (0x1000, "ONEBITALPHA"),
    ];

    public static bool IsDxt(int fmt) => fmt is 13 or 14 or 15 or 20;

    /// <summary>Bytes per pixel; unknown formats count as 4 (like <c>VTF_FORMATS.get(fmt, ("?", 4))</c>).</summary>
    public static double Bpp(int fmt) => All.TryGetValue(fmt, out var f) ? f.Bpp : 4;

    /// <summary>Size of <paramref name="levels"/> mip levels starting at the full size.</summary>
    public static long MipBytes(int w, int h, int d, int fmt, int levels)
    {
        long total = 0;
        var bpp = Bpp(fmt);
        for (var i = 0; i < levels; i++)
        {
            long mw = Math.Max(1, w >> i), mh = Math.Max(1, h >> i), md = Math.Max(1, d >> i);
            if (IsDxt(fmt))
            {
                total += ((mw + 3) / 4) * ((mh + 3) / 4) * (bpp == 0.5 ? 8 : 16) * md;
            }
            else
            {
                total += (long)(mw * mh * md * bpp); // Python int() truncates
            }
        }

        return total;
    }
}
