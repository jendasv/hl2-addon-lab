using System.Buffers.Binary;
using System.Globalization;

namespace AddonLab.Imaging.Vtf;

/// <summary>Decoded preview: image and the oracle's description <c>"WxH FMT (nahled mip L: wxh)"</c>.</summary>
public sealed record VtfPreview(RgbImage Image, string Info);

/// <summary>
/// Ports of <c>vtf2png.decode</c>, <c>texture_detail.dxt_color_block</c> and <c>ai_package.decode_alpha</c>
/// (spec imaging.md §2–§4). Quirks are kept on purpose: non-RGB formats decode as "first byte ×3",
/// DXT channel expansion uses integer <c>*255//31</c>, truncated data throws where Python raises.
/// </summary>
public static class VtfDecoder
{
    /// <summary><c>vtf2png.decode(raw, maxw)</c>: first mip level with width ≤ <paramref name="maxWidth"/>.</summary>
    /// <exception cref="InvalidDataException">The oracle would raise (missing image resource, unknown format, no mips).</exception>
    public static VtfPreview Decode(ReadOnlySpan<byte> raw, int maxWidth)
    {
        var table = VtfHeader.MipOffsets(raw) ?? throw new InvalidDataException("VTF without image data resource.");
        var lvl = 0;
        while (lvl + 1 < table.Mips && Level(table, lvl).W > maxWidth)
        {
            lvl++;
        }

        var (off, mw, mh) = Level(table, lvl);
        if (!VtfFormats.All.TryGetValue(table.Fmt, out var format))
        {
            throw new InvalidDataException($"Unknown VTF format {table.Fmt}.");
        }

        var rgb = new byte[mw * mh * 3];
        if (VtfFormats.IsDxt(table.Fmt))
        {
            var bsz = table.Fmt is 13 or 20 ? 8 : 16;
            var cofs = bsz == 8 ? 0 : 8;
            var bw = Math.Max(1, (mw + 3) / 4);
            Span<byte> px = stackalloc byte[48];
            for (var by = 0; by < (mh + 3) / 4; by++)
            {
                for (var bx = 0; bx < bw; bx++)
                {
                    ColorBlock(raw, checked((int)(off + (((by * bw) + bx) * bsz) + cofs)), bsz == 16, px);
                    for (var i = 0; i < 16; i++)
                    {
                        int y = (by * 4) + (i / 4), x = (bx * 4) + (i % 4);
                        if (y < mh && x < mw)
                        {
                            px.Slice(i * 3, 3).CopyTo(rgb.AsSpan(((y * mw) + x) * 3));
                        }
                    }
                }
            }
        }
        else
        {
            int[]? order = format.Name switch
            {
                "BGRA8888" or "BGRX8888" or "BGR888" => [2, 1, 0],
                "RGBA8888" or "RGB888" => [0, 1, 2],
                "ABGR8888" => [3, 2, 1],
                "ARGB8888" => [1, 2, 3],
                _ => null,
            };
            var bpp = (int)format.Bpp;
            for (var y = 0; y < mh; y++)
            {
                for (var x = 0; x < mw; x++)
                {
                    var p = checked((int)(off + ((((long)y * mw) + x) * bpp)));
                    var o = ((y * mw) + x) * 3;
                    if (order is null)
                    {
                        rgb[o] = rgb[o + 1] = rgb[o + 2] = raw[p];
                    }
                    else
                    {
                        rgb[o] = raw[p + order[0]];
                        rgb[o + 1] = raw[p + order[1]];
                        rgb[o + 2] = raw[p + order[2]];
                    }
                }
            }
        }

        var info = string.Create(
            CultureInfo.InvariantCulture,
            $"{table.W}x{table.H} {format.Name} (nahled mip {lvl}: {mw}x{mh})");
        return new VtfPreview(new RgbImage(mw, mh, rgb), info);
    }

    /// <summary>
    /// <c>ai_package.decode_alpha(raw)</c>: alpha of mip 0 as grey RGB, or <c>null</c> for formats without alpha.
    /// Note: the oracle treats any non-null result as "has alpha" (even all 255).
    /// </summary>
    public static RgbImage? DecodeAlpha(ReadOnlySpan<byte> raw)
    {
        var table = VtfHeader.MipOffsets(raw) ?? throw new InvalidDataException("VTF without image data resource.");
        var (off, mw, mh) = Level(table, 0);
        if (!VtfFormats.All.TryGetValue(table.Fmt, out var format))
        {
            throw new InvalidDataException($"Unknown VTF format {table.Fmt}.");
        }

        var rgb = new byte[mw * mh * 3];
        if (format.Name is "DXT5" or "DXT3")
        {
            var bw = Math.Max(1, (mw + 3) / 4);
            Span<byte> vals = stackalloc byte[16];
            Span<int> pal = stackalloc int[8];
            for (var by = 0; by < (mh + 3) / 4; by++)
            {
                for (var bx = 0; bx < bw; bx++)
                {
                    var b = checked((int)(off + (((by * bw) + bx) * 16)));
                    if (format.Name == "DXT5")
                    {
                        int a0 = raw[b], a1 = raw[b + 1];
                        var bits = LittleEndianSlice(raw, b + 2, 6);
                        pal[0] = a0;
                        pal[1] = a1;
                        if (a0 > a1)
                        {
                            for (var i = 0; i < 6; i++)
                            {
                                pal[2 + i] = (((6 - i) * a0) + ((i + 1) * a1)) / 7;
                            }
                        }
                        else
                        {
                            for (var i = 0; i < 4; i++)
                            {
                                pal[2 + i] = (((4 - i) * a0) + ((i + 1) * a1)) / 5;
                            }

                            pal[6] = 0;
                            pal[7] = 255;
                        }

                        for (var i = 0; i < 16; i++)
                        {
                            vals[i] = (byte)pal[(int)((bits >> (3 * i)) & 7)];
                        }
                    }
                    else
                    {
                        var bits = LittleEndianSlice(raw, b, 8);
                        for (var i = 0; i < 16; i++)
                        {
                            vals[i] = (byte)(((bits >> (4 * i)) & 15) * 17);
                        }
                    }

                    for (var i = 0; i < 16; i++)
                    {
                        int y = (by * 4) + (i / 4), x = (bx * 4) + (i % 4);
                        if (y < mh && x < mw)
                        {
                            var o = ((y * mw) + x) * 3;
                            rgb[o] = rgb[o + 1] = rgb[o + 2] = vals[i];
                        }
                    }
                }
            }

            return new RgbImage(mw, mh, rgb);
        }

        int? ai = format.Name switch
        {
            "BGRA8888" or "RGBA8888" => 3,
            "ARGB8888" or "ABGR8888" => 0,
            _ => null,
        };
        if (ai is null)
        {
            return null;
        }

        for (var y = 0; y < mh; y++)
        {
            for (var x = 0; x < mw; x++)
            {
                var a = raw[checked((int)(off + ((((long)y * mw) + x) * 4) + ai.Value))];
                var o = ((y * mw) + x) * 3;
                rgb[o] = rgb[o + 1] = rgb[o + 2] = a;
            }
        }

        return new RgbImage(mw, mh, rgb);
    }

    /// <summary><c>dxt_color_block</c>: 16 RGB pixels of the colour part of a DXT block at <paramref name="off"/>.</summary>
    internal static void ColorBlock(ReadOnlySpan<byte> b, int off, bool fourColor, Span<byte> outRgb)
    {
        if (off < 0 || off + 8 > b.Length)
        {
            throw new InvalidDataException("DXT block outside the data."); // struct.error in the oracle
        }

        int c0 = BinaryPrimitives.ReadUInt16LittleEndian(b[off..]);
        int c1 = BinaryPrimitives.ReadUInt16LittleEndian(b[(off + 2)..]);
        var idx = BinaryPrimitives.ReadUInt32LittleEndian(b[(off + 4)..]);
        Span<int> pal = stackalloc int[12];
        C565(c0, pal[..3]);
        C565(c1, pal.Slice(3, 3));
        for (var k = 0; k < 3; k++)
        {
            int v0 = pal[k], v1 = pal[3 + k];
            if (fourColor || c0 > c1)
            {
                pal[6 + k] = ((2 * v0) + v1) / 3;
                pal[9 + k] = (v0 + (2 * v1)) / 3;
            }
            else
            {
                pal[6 + k] = (v0 + v1) / 2;
                pal[9 + k] = 0;
            }
        }

        for (var i = 0; i < 16; i++)
        {
            var e = (int)((idx >> (2 * i)) & 3);
            outRgb[i * 3] = (byte)pal[e * 3];
            outRgb[(i * 3) + 1] = (byte)pal[(e * 3) + 1];
            outRgb[(i * 3) + 2] = (byte)pal[(e * 3) + 2];
        }
    }

    private static void C565(int c, Span<int> rgb)
    {
        rgb[0] = ((c >> 11) & 31) * 255 / 31;
        rgb[1] = ((c >> 5) & 63) * 255 / 63;
        rgb[2] = (c & 31) * 255 / 31;
    }

    /// <summary>Python <c>int.from_bytes(raw[start:start+n], "little")</c>: a slice past the end is shorter, not an error.</summary>
    private static ulong LittleEndianSlice(ReadOnlySpan<byte> raw, int start, int n)
    {
        ulong v = 0;
        var end = Math.Min(raw.Length, start + n);
        for (var i = end - 1; i >= start; i--)
        {
            v = (v << 8) | raw[i];
        }

        return v;
    }

    private static MipLevel Level(MipTable table, int level) =>
        table.Levels.TryGetValue(level, out var l) ? l : throw new InvalidDataException($"VTF has no mip level {level}.");
}
