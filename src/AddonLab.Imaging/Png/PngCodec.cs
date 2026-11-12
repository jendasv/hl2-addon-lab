using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Hashing;

namespace AddonLab.Imaging.Png;

/// <summary>Decoded PNG: RGB rows and, for grey+alpha / RGBA, the alpha channel (one byte per pixel).</summary>
public sealed record PngImage(RgbImage Rgb, byte[]? Alpha);

/// <summary>
/// Ports of <c>vtf2png.write_png</c>/<c>own_alpha.write_rgba</c> and <c>vtf2png.read_png_any</c> (spec imaging.md §5).
/// Written files are compared by pixels, not bytes (zlib 1.2 vs zlib-ng – approved deviation).
/// </summary>
public static class PngCodec
{
    private static readonly byte[] Signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>RGB 8-bit PNG, filter 0 on every row, one IDAT.</summary>
    public static byte[] EncodeRgb(RgbImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return Encode(image.Width, image.Height, 2, 3, (y, row) => image.Row(y).CopyTo(row));
    }

    /// <summary>RGBA 8-bit PNG (<c>own_alpha.write_rgba</c>).</summary>
    public static byte[] EncodeRgba(RgbImage rgb, byte[] alpha)
    {
        ArgumentNullException.ThrowIfNull(rgb);
        ArgumentNullException.ThrowIfNull(alpha);
        return Encode(rgb.Width, rgb.Height, 6, 4, (y, row) =>
        {
            var src = rgb.Row(y);
            for (var x = 0; x < rgb.Width; x++)
            {
                row[x * 4] = src[x * 3];
                row[(x * 4) + 1] = src[(x * 3) + 1];
                row[(x * 4) + 2] = src[(x * 3) + 2];
                row[(x * 4) + 3] = alpha[(y * rgb.Width) + x];
            }
        });
    }

    private delegate void RowWriter(int y, Span<byte> row);

    private static byte[] Encode(int w, int h, byte colorType, int channels, RowWriter fill)
    {
        var stride = w * channels;
        var raw = new byte[(stride + 1) * h];
        for (var y = 0; y < h; y++)
        {
            raw[y * (stride + 1)] = 0; // filter: none
            fill(y, raw.AsSpan((y * (stride + 1)) + 1, stride));
        }

        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(raw);
        }

        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)w);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)h);
        ihdr[8] = 8;
        ihdr[9] = colorType;

        using var png = new MemoryStream();
        png.Write(Signature);
        Chunk(png, "IHDR"u8, ihdr);
        Chunk(png, "IDAT"u8, compressed.ToArray());
        Chunk(png, "IEND"u8, []);
        return png.ToArray();
    }

    private static void Chunk(Stream s, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        s.Write(len);
        s.Write(type);
        s.Write(data);
        var crc = new Crc32();
        crc.Append(type);
        crc.Append(data);
        Span<byte> c = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(c, crc.GetCurrentHashAsUInt32());
        s.Write(c);
    }

    /// <summary>
    /// <c>read_png_any</c>: 8/16-bit grey, RGB, grey+alpha, RGBA; filters 0–4; no interlacing; 16-bit → high byte.
    /// </summary>
    /// <exception cref="InvalidDataException">Unsupported depth, interlacing or palette image (the oracle raises too).</exception>
    public static PngImage Decode(ReadOnlySpan<byte> data)
    {
        var pos = 8;
        int w = 0, h = 0, depth = 0, ctype = 0;
        using var idat = new MemoryStream();
        while (pos < data.Length)
        {
            var ln = (int)BinaryPrimitives.ReadUInt32BigEndian(data[pos..]);
            var type = data.Slice(pos + 4, 4);
            var d = data.Slice(pos + 8, Math.Min(ln, data.Length - pos - 8));
            if (type.SequenceEqual("IHDR"u8))
            {
                w = (int)BinaryPrimitives.ReadUInt32BigEndian(d);
                h = (int)BinaryPrimitives.ReadUInt32BigEndian(d[4..]);
                depth = d[8];
                ctype = d[9];
                var interlace = d[12];
                if ((depth != 8 && depth != 16) || interlace != 0)
                {
                    throw new InvalidDataException($"nepodporovane PNG (hloubka {depth}, prokladani {interlace})");
                }
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                idat.Write(d);
            }

            pos += 12 + ln;
        }

        var channels = ctype switch
        {
            0 => 1,
            2 => 3,
            4 => 2,
            6 => 4,
            _ => throw new InvalidDataException($"Unsupported PNG colour type {ctype}."),
        };
        var bpp = channels * (depth / 8);
        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        using var rawStream = new MemoryStream();
        z.CopyTo(rawStream);
        var raw = rawStream.GetBuffer().AsSpan(0, (int)rawStream.Length);

        var stride = w * bpp;
        var prev = new byte[stride];
        var line = new byte[stride];
        var rgb = new byte[w * h * 3];
        var alpha = ctype is 4 or 6 ? new byte[w * h] : null;
        var p = 0;
        for (var y = 0; y < h; y++)
        {
            var f = raw[p];
            raw.Slice(p + 1, stride).CopyTo(line);
            p += 1 + stride;
            Unfilter(f, line, prev, bpp);
            (prev, line) = (line, prev);
            var cur = prev; // the unfiltered row
            var step = depth / 8; // 16-bit: take the high (first) byte of each sample
            for (var x = 0; x < w; x++)
            {
                var o = ((y * w) + x) * 3;
                var s = x * bpp;
                switch (ctype)
                {
                    case 2:
                        rgb[o] = cur[s];
                        rgb[o + 1] = cur[s + step];
                        rgb[o + 2] = cur[s + (2 * step)];
                        break;
                    case 6:
                        rgb[o] = cur[s];
                        rgb[o + 1] = cur[s + step];
                        rgb[o + 2] = cur[s + (2 * step)];
                        alpha![(y * w) + x] = cur[s + (3 * step)];
                        break;
                    case 0:
                        rgb[o] = rgb[o + 1] = rgb[o + 2] = cur[s];
                        break;
                    default:
                        rgb[o] = rgb[o + 1] = rgb[o + 2] = cur[s];
                        alpha![(y * w) + x] = cur[s + step];
                        break;
                }
            }
        }

        return new PngImage(new RgbImage(w, h, rgb), alpha);
    }

    private static void Unfilter(byte f, Span<byte> line, ReadOnlySpan<byte> prev, int bpp)
    {
        switch (f)
        {
            case 1:
                for (var i = bpp; i < line.Length; i++)
                {
                    line[i] = (byte)(line[i] + line[i - bpp]);
                }

                break;
            case 2:
                for (var i = 0; i < line.Length; i++)
                {
                    line[i] = (byte)(line[i] + prev[i]);
                }

                break;
            case 3:
                for (var i = 0; i < line.Length; i++)
                {
                    var a = i >= bpp ? line[i - bpp] : 0;
                    line[i] = (byte)(line[i] + ((a + prev[i]) >> 1));
                }

                break;
            case 4:
                for (var i = 0; i < line.Length; i++)
                {
                    int a = i >= bpp ? line[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                    int pa = Math.Abs(b - c), pb = Math.Abs(a - c), pc = Math.Abs(a + b - (2 * c));
                    var pr = pa <= pb && pa <= pc ? a : (pb <= pc ? b : c);
                    line[i] = (byte)(line[i] + pr);
                }

                break;
            default:
                break; // 0 and unknown filters: unchanged, like the oracle
        }
    }
}
