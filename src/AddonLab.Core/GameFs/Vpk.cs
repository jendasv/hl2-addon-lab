using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace AddonLab.Core.GameFs;

/// <summary>
/// VPK directory (v1 and v2), port of <c>srclib.VPK</c> (spec gamefs.md §3). Keys are <see cref="GamePath.Norm"/> paths.
/// The directory file is kept in memory (data of archive <c>0x7FFF</c> lives inside it).
/// </summary>
public sealed class Vpk
{
    private const uint Signature = 0x55AA1234;
    private const int DirArchive = 0x7FFF;

    private readonly byte[] _dir;
    private readonly long _dataBase;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public Vpk(string path)
    {
        Path = path;
        _dir = File.ReadAllBytes(path);
        var data = _dir.AsSpan();
        var sig = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (sig != Signature)
        {
            throw new InvalidDataException("not a VPK: " + path);
        }

        var ver = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        var tree = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
        var hdr = ver == 1 ? 12 : 28;
        _dataBase = hdr + (long)tree;
        var pos = hdr;

        string CStr()
        {
            var end = Array.IndexOf(_dir, (byte)0, pos);
            if (end < 0)
            {
                throw new InvalidDataException("Unterminated string in VPK tree: " + path);
            }

            var s = Encoding.Latin1.GetString(_dir, pos, end - pos);
            pos = end + 1;
            return s;
        }

        while (true)
        {
            var ext = CStr();
            if (ext.Length == 0)
            {
                break;
            }

            while (true)
            {
                var d = CStr();
                if (d.Length == 0)
                {
                    break;
                }

                while (true)
                {
                    var name = CStr();
                    if (name.Length == 0)
                    {
                        break;
                    }

                    var e = _dir.AsSpan(pos);
                    int pre = BinaryPrimitives.ReadUInt16LittleEndian(e[4..]);
                    int arc = BinaryPrimitives.ReadUInt16LittleEndian(e[6..]);
                    long off = BinaryPrimitives.ReadUInt32LittleEndian(e[8..]);
                    long ln = BinaryPrimitives.ReadUInt32LittleEndian(e[12..]);
                    pos += 18;
                    var preload = _dir.AsSpan(pos, Math.Min(pre, _dir.Length - pos)).ToArray();
                    pos += pre;
                    var full = new StringBuilder();
                    if (d.Trim().Length > 0)
                    {
                        full.Append(d).Append('/');
                    }

                    full.Append(name);
                    if (ext.Trim().Length > 0)
                    {
                        full.Append('.').Append(ext);
                    }

                    _entries[GamePath.Norm(full.ToString())] = new Entry(arc, off, ln, preload);
                }
            }
        }
    }

    public string Path { get; }

    public IReadOnlyCollection<string> Names => _entries.Keys;

    public bool Contains(string name) => _entries.ContainsKey(GamePath.Norm(name));

    public long Size(string name)
    {
        var e = _entries[GamePath.Norm(name)];
        return e.Length + e.Preload.Length;
    }

    public byte[] Read(string name) => ReadCore(name, null);

    /// <summary>First <paramref name="n"/> bytes (header) without reading the whole entry.</summary>
    public byte[] ReadHead(string name, int n) => ReadCore(name, n);

    private byte[] ReadCore(string name, int? head)
    {
        var e = _entries[GamePath.Norm(name)];
        if (head is { } h && (e.Preload.Length >= h || e.Length == 0))
        {
            return e.Preload[..Math.Min(h, e.Preload.Length)];
        }

        if (e.Length == 0)
        {
            return e.Preload;
        }

        var want = head is { } hh ? Math.Min(e.Length, hh) : e.Length;
        byte[] body;
        if (e.Archive == DirArchive)
        {
            var start = _dataBase + e.Offset;
            var len = (int)Math.Max(0, Math.Min(e.Length, _dir.Length - start));
            body = _dir.AsSpan((int)start, len).ToArray();
        }
        else
        {
            var basePath = Path.EndsWith("_dir.vpk", StringComparison.Ordinal) ? Path[..^"_dir.vpk".Length] : Path[..^4];
            var archive = string.Create(CultureInfo.InvariantCulture, $"{basePath}_{e.Archive:000}.vpk");
            using var f = File.OpenRead(archive);
            f.Seek(e.Offset, SeekOrigin.Begin);
            body = new byte[want];
            var read = f.ReadAtLeast(body, body.Length, throwOnEndOfStream: false);
            if (read < body.Length)
            {
                Array.Resize(ref body, read);
            }
        }

        var all = new byte[e.Preload.Length + body.Length];
        e.Preload.CopyTo(all, 0);
        body.CopyTo(all, e.Preload.Length);
        return head is { } n2 && all.Length > n2 ? all[..n2] : all;
    }

    private sealed record Entry(int Archive, long Offset, long Length, byte[] Preload);
}
