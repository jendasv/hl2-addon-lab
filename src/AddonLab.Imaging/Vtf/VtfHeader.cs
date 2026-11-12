using System.Buffers.Binary;

namespace AddonLab.Imaging.Vtf;

/// <summary>Result of <c>srclib.vtf_info</c> (spec gamefs.md §7). <see cref="Error"/> set means an invalid signature.</summary>
public sealed record VtfInfo(
    string? Error,
    string Version,
    int W,
    int H,
    int Depth,
    int Frames,
    int Faces,
    string Format,
    int FmtId,
    int Mips,
    uint Flags,
    IReadOnlyList<string> FlagNames,
    long DataBytes,
    long VramBytes,
    bool Pow2);

/// <summary>Mip level location: byte offset of frame 0 / face 0 / slice 0 and the level size.</summary>
public readonly record struct MipLevel(long Offset, int W, int H);

/// <summary>Result of <c>texture_detail.mip_offsets</c>.</summary>
public sealed record MipTable(IReadOnlyDictionary<int, MipLevel> Levels, int Fmt, int Mips, int W, int H);

/// <summary>VTF header parsing (ports of <c>srclib.vtf_info</c> and <c>texture_detail.mip_offsets</c>).</summary>
public static class VtfHeader
{
    public const string BadSignature = "neplatna signatura VTF";

    /// <summary><c>srclib.vtf_info(raw)</c>; the first 96 bytes are enough.</summary>
    public static VtfInfo Info(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < 4 || raw[0] != (byte)'V' || raw[1] != (byte)'T' || raw[2] != (byte)'F' || raw[3] != 0)
        {
            return new VtfInfo(BadSignature, string.Empty, 0, 0, 0, 0, 0, string.Empty, 0, 0, 0, [], 0, 0, false);
        }

        var h = Read(raw);
        var depth = AtLeast(h.Version, 7, 2) ? (BinaryPrimitives.ReadUInt16LittleEndian(raw[63..]) is var d and > 0 ? d : 1) : 1;
        var faces = Faces(h);
        var levels = h.Mips != 0 ? h.Mips : 1;
        var one = VtfFormats.MipBytes(h.W, h.H, depth, h.Fmt, levels);
        var frames = Math.Max((int)h.Frames, 1);
        var total = one * frames * faces;
        var (name, bpp) = VtfFormats.All.TryGetValue(h.Fmt, out var f) ? f : ($"unknown({h.Fmt})", 4);
        var vbppFmt = bpp == 3 ? 12 : h.Fmt; // D3D9 expands 24-bit formats to 32-bit
        var vram = VtfFormats.MipBytes(h.W, h.H, depth, vbppFmt, levels) * frames * faces;
        var flagNames = VtfFormats.FlagNames.Where(x => (h.Flags & x.Bit) != 0).Select(x => x.Name).ToList();
        return new VtfInfo(
            null,
            $"{h.Version.Major}.{h.Version.Minor}",
            h.W,
            h.H,
            depth,
            h.Frames,
            faces,
            name,
            h.Fmt,
            h.Mips,
            h.Flags,
            flagNames,
            total,
            vram,
            (h.W & (h.W - 1)) == 0 && (h.H & (h.H - 1)) == 0);
    }

    /// <summary><c>texture_detail.mip_offsets(raw)</c>; <c>null</c> when a 7.3+ file has no image resource.</summary>
    public static MipTable? MipOffsets(ReadOnlySpan<byte> raw)
    {
        var h = Read(raw);
        var lowFmt = BinaryPrimitives.ReadInt32LittleEndian(raw[57..]);
        int lw = raw[61], lh = raw[62];
        var depth = AtLeast(h.Version, 7, 2) ? (BinaryPrimitives.ReadUInt16LittleEndian(raw[63..]) is var d and > 0 ? d : 1) : 1;
        var faces = Faces(h);
        long start;
        if (AtLeast(h.Version, 7, 3))
        {
            var n = BinaryPrimitives.ReadUInt32LittleEndian(raw[68..]);
            long? found = null;
            for (var i = 0; i < n; i++)
            {
                var entry = raw.Slice(80 + (i * 8), 8);
                if (entry[0] == 0x30 && entry[1] == 0 && entry[2] == 0)
                {
                    found = BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);
                }
            }

            if (found is null)
            {
                return null;
            }

            start = found.Value;
        }
        else
        {
            // lowfmt is signed, so the 0xFFFFFFFF test of the oracle never applies; -1 does.
            start = h.HeaderSize + (lowFmt != -1 && lw != 0 ? VtfFormats.MipBytes(lw, lh, 1, lowFmt, 1) : 0);
        }

        long per = Math.Max((int)h.Frames, 1) * faces * depth;
        var levels = new Dictionary<int, MipLevel>();
        var pos = start;
        for (var m = h.Mips - 1; m >= 0; m--)
        {
            int mw = Math.Max(1, h.W >> m), mh = Math.Max(1, h.H >> m);
            levels[m] = new MipLevel(pos, mw, mh);
            pos += VtfFormats.MipBytes(mw, mh, depth, h.Fmt, 1) / depth * depth * per;
        }

        return new MipTable(levels, h.Fmt, h.Mips, h.W, h.H);
    }

    /// <summary>Python tuple comparison <c>(v0, v1) >= (major, minor)</c>.</summary>
    private static bool AtLeast((uint Major, uint Minor) v, uint major, uint minor) =>
        v.Major > major || (v.Major == major && v.Minor >= minor);

    private static int Faces(Header h)
    {
        if ((h.Flags & 0x4000) == 0)
        {
            return 1;
        }

        return AtLeast(h.Version, 7, 5) || h.First == 0xFFFF ? 6 : 7;
    }

    private static Header Read(ReadOnlySpan<byte> raw) => new(
        (BinaryPrimitives.ReadUInt32LittleEndian(raw[4..]), BinaryPrimitives.ReadUInt32LittleEndian(raw[8..])),
        BinaryPrimitives.ReadUInt32LittleEndian(raw[12..]),
        BinaryPrimitives.ReadUInt16LittleEndian(raw[16..]),
        BinaryPrimitives.ReadUInt16LittleEndian(raw[18..]),
        BinaryPrimitives.ReadUInt32LittleEndian(raw[20..]),
        BinaryPrimitives.ReadUInt16LittleEndian(raw[24..]),
        BinaryPrimitives.ReadUInt16LittleEndian(raw[26..]),
        BinaryPrimitives.ReadInt32LittleEndian(raw[52..]),
        raw[56]);

    private readonly record struct Header(
        (uint Major, uint Minor) Version,
        uint HeaderSize,
        int W,
        int H,
        uint Flags,
        int Frames,
        int First,
        int Fmt,
        int Mips);
}
