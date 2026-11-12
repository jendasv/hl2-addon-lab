using System.Text;

namespace AddonLab.Core.GameFs;

/// <summary>Path helpers of <c>srclib</c>.</summary>
public static class GamePath
{
    /// <summary><c>srclib.norm</c>: <c>\</c> → <c>/</c>, trim, lower case, collapse <c>//</c>, no leading <c>/</c>.</summary>
    public static string Norm(string p)
    {
        ArgumentNullException.ThrowIfNull(p);
        p = p.Replace('\\', '/').Trim().ToLowerInvariant();
        while (p.Contains("//", StringComparison.Ordinal))
        {
            p = p.Replace("//", "/", StringComparison.Ordinal);
        }

        return p.TrimStart('/');
    }

    /// <summary>
    /// <c>srclib.decode_text</c>: UTF-16 with BOM, UTF-8 (BOM stripped), otherwise latin-1.
    /// </summary>
    public static string DecodeText(ReadOnlySpan<byte> raw)
    {
        if (raw.Length >= 2 && ((raw[0] == 0xFF && raw[1] == 0xFE) || (raw[0] == 0xFE && raw[1] == 0xFF)))
        {
            var enc = raw[0] == 0xFF ? Encoding.Unicode : Encoding.BigEndianUnicode;
            return enc.GetString(raw[2..]);
        }

        if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
        {
            raw = raw[3..];
        }

        try
        {
            return StrictUtf8.GetString(raw);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(raw);
        }
    }

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
}

/// <summary>Kind of a search path entry.</summary>
public enum SourceKind
{
    Dir,
    Vpk,
}

/// <summary>One search path: a folder or a VPK (port of <c>srclib.Source</c>).</summary>
public sealed class Source
{
    private readonly Vpk? _vpk;

    public Source(string label, SourceKind kind, string path, Func<string, bool>? exclude = null)
    {
        Label = label;
        Kind = kind;
        Path = path;
        var files = new Dictionary<string, long>(StringComparer.Ordinal);
        if (kind == SourceKind.Dir)
        {
            if (Directory.Exists(path))
            {
                foreach (var full in Directory.EnumerateFiles(path, "*", new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = 0,
                }))
                {
                    var rel = GamePath.Norm(System.IO.Path.GetRelativePath(path, full));
                    if (exclude?.Invoke(rel) == true)
                    {
                        continue;
                    }

                    try
                    {
                        files[rel] = new FileInfo(full).Length;
                    }
                    catch (IOException)
                    {
                        // os.path.getsize error -> skipped, like the oracle
                    }
                }
            }
        }
        else if (File.Exists(path))
        {
            _vpk = new Vpk(path);
            foreach (var k in _vpk.Names)
            {
                if (exclude?.Invoke(k) != true)
                {
                    files[k] = _vpk.Size(k);
                }
            }
        }

        Files = files;
    }

    public string Label { get; }

    public SourceKind Kind { get; }

    public string Path { get; }

    /// <summary>Normalized path → size.</summary>
    public IReadOnlyDictionary<string, long> Files { get; }

    public byte[] Read(string rel)
    {
        rel = GamePath.Norm(rel);
        return Kind == SourceKind.Dir ? File.ReadAllBytes(FullPath(rel)) : _vpk!.Read(rel);
    }

    public byte[] ReadHead(string rel, int n)
    {
        rel = GamePath.Norm(rel);
        if (Kind == SourceKind.Vpk)
        {
            return _vpk!.ReadHead(rel, n);
        }

        using var f = File.OpenRead(FullPath(rel));
        var buf = new byte[n];
        var read = f.ReadAtLeast(buf, n, throwOnEndOfStream: false);
        return read == n ? buf : buf[..read];
    }

    /// <summary>Absolute file path (folder) or <c>vpk::path</c>.</summary>
    public string AbsPath(string rel) =>
        Kind == SourceKind.Dir ? FullPath(GamePath.Norm(rel)) : Path + "::" + GamePath.Norm(rel);

    private string FullPath(string rel) => System.IO.Path.Combine(Path, rel.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public override string ToString() => Label;
}

/// <summary>Search path index: first source wins (port of <c>srclib.FileSystem</c>).</summary>
public sealed class GameFileSystem
{
    private readonly Dictionary<string, List<Source>> _index = new(StringComparer.Ordinal);

    public GameFileSystem(IEnumerable<Source> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        Sources = sources.ToList();
        foreach (var s in Sources)
        {
            foreach (var f in s.Files.Keys)
            {
                if (!_index.TryGetValue(f, out var list))
                {
                    _index[f] = list = [];
                }

                list.Add(s);
            }
        }
    }

    public IReadOnlyList<Source> Sources { get; }

    /// <summary>All indexed paths (normalized).</summary>
    public IEnumerable<string> Paths => _index.Keys;

    public bool Exists(string rel) => _index.ContainsKey(GamePath.Norm(rel));

    public Source? Winner(string rel) => _index.TryGetValue(GamePath.Norm(rel), out var l) ? l[0] : null;

    public IReadOnlyList<Source> Providers(string rel) =>
        _index.TryGetValue(GamePath.Norm(rel), out var l) ? l : [];
}
