using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AddonLab.Core.Py;

namespace AddonLab.Core.Watch;

/// <summary>
/// One F7 sample from <c>console.log</c> (the oracle's <c>ev</c> dict). <see cref="KeyOrder"/> keeps the order in
/// which keys were found (<c>line</c>, <c>maps</c>, then <c>pos</c>/<c>ang</c>/<c>material</c>/<c>shot</c>).
/// </summary>
public sealed class F7Sample
{
    public required int Line { get; init; }

    /// <summary>Unique maps seen up to the marker, newest first.</summary>
    public required IReadOnlyList<string> Maps { get; init; }

    public IReadOnlyList<double>? Pos { get; set; }

    public IReadOnlyList<double>? Ang { get; set; }

    public string? Material { get; set; }

    /// <summary>Screenshot file name (no folder).</summary>
    public string? Shot { get; set; }

    public List<string> KeyOrder { get; } = ["line", "maps"];
}

/// <summary>
/// Port of <c>povrch.read_log</c>, <c>samples_from</c>, <c>base_material</c>, <c>pick_map</c> (spec console-log.md).
/// </summary>
public static partial class ConsoleLogParser
{
    public const string Marker = "##POVRCH##";

    /// <summary>Lines searched for the sample data after the marker.</summary>
    public const int DataWindow = 12;

    // Python's \s also covers \x1c-\x1f; \d is ASCII for latin-1 text.
    private const string Ws = @"[\s\x1c-\x1f]";

    [GeneratedRegex(@"Loading game from //MOD/save/(\w+)\.HL1", RegexOptions.CultureInvariant)]
    private static partial Regex MapFromSave();

    [GeneratedRegex(@"^" + Ws + @"*map" + Ws + @"+(\w+)" + Ws + @"*$", RegexOptions.CultureInvariant)]
    private static partial Regex MapCommand();

    [GeneratedRegex(@"^Map:" + Ws + @"*(\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex MapStatus();

    [GeneratedRegex(@"setpos (-?[0-9.]+) (-?[0-9.]+) (-?[0-9.]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SetPos();

    [GeneratedRegex(@"setang (-?[0-9.]+) (-?[0-9.]+) (-?[0-9.]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SetAng();

    [GeneratedRegex("hit material \"([^\"]+)\"", RegexOptions.CultureInvariant)]
    private static partial Regex HitMaterial();

    [GeneratedRegex(@"Wrote '?([^' ]+\.jpg)", RegexOptions.CultureInvariant)]
    private static partial Regex ShotWrote();

    [GeneratedRegex(@"screenshots[/\\]([^\s\x1c-\x1f]+\.jpg)", RegexOptions.CultureInvariant)]
    private static partial Regex ShotPath();

    [GeneratedRegex(@"^maps/([^/]+)/(.+?)(_-?[0-9]+_-?[0-9]+_-?[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex PatchMaterial();

    /// <summary><c>read_log()</c>: whole file as latin-1, split like <c>str.splitlines</c>; unreadable → empty.</summary>
    public static List<string> ReadLog(string path)
    {
        try
        {
            using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var ms = new MemoryStream();
            f.CopyTo(ms);
            return PyText.SplitLines(Encoding.Latin1.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// <c>samples_from(lines, start)</c>: valid samples (position and material) with marker line ≥ <paramref name="start"/>.
    /// </summary>
    /// <exception cref="FormatException">A coordinate like <c>1.2.3</c> – the oracle's <c>float()</c> raises too.</exception>
    public static List<F7Sample> SamplesFrom(IReadOnlyList<string> lines, int start)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var maps = new List<string>();
        var result = new List<F7Sample>();
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            var m = MapFromSave().Match(l);
            if (!m.Success)
            {
                m = MapCommand().Match(l);
            }

            if (!m.Success)
            {
                m = MapStatus().Match(l);
            }

            if (m.Success)
            {
                maps.Add(m.Groups[1].Value.ToLowerInvariant());
            }

            if (i < start || !l.Contains(Marker, StringComparison.Ordinal))
            {
                continue;
            }

            var ev = new F7Sample { Line = i, Maps = Enumerable.Reverse(maps).Distinct(StringComparer.Ordinal).ToList() };
            // the marker line itself too: the game sometimes writes setpos right after the marker on the same line (13 Nov)
            for (var j = i; j < Math.Min(lines.Count, i + 1 + DataWindow); j++)
            {
                var l2 = lines[j];
                if (SetPos().Match(l2) is { Success: true } p && ev.Pos is null)
                {
                    ev.Pos = Floats(p);
                    ev.KeyOrder.Add("pos");
                }

                if (SetAng().Match(l2) is { Success: true } a && ev.Ang is null)
                {
                    ev.Ang = Floats(a);
                    ev.KeyOrder.Add("ang");
                }

                if (HitMaterial().Match(l2) is { Success: true } h && ev.Material is null)
                {
                    ev.Material = h.Groups[1].Value;
                    ev.KeyOrder.Add("material");
                }

                var s = ShotWrote().Match(l2);
                if (!s.Success)
                {
                    s = ShotPath().Match(l2);
                }

                if (s.Success && ev.Shot is null)
                {
                    ev.Shot = BaseName(s.Groups[1].Value);
                    ev.KeyOrder.Add("shot");
                }
            }

            if (ev.Pos is not null && ev.Material is not null)
            {
                result.Add(ev);
            }
        }

        return result;
    }

    /// <summary>
    /// <c>base_material(mat)</c>: cubemap patch <c>maps/&lt;map&gt;/&lt;mat&gt;_x_y_z</c> → (<c>mat</c>, <c>map</c>);
    /// otherwise (<c>mat</c> lower-cased, null).
    /// </summary>
    public static (string Material, string? Map) BaseMaterial(string mat)
    {
        ArgumentNullException.ThrowIfNull(mat);
        var lower = mat.ToLowerInvariant();
        var m = PatchMaterial().Match(lower);
        return m.Success ? (m.Groups[2].Value, m.Groups[1].Value) : (lower, null);
    }

    /// <summary>
    /// <c>pick_map(ev)</c>: map of a patch material, else the newest map whose BSP contains the material name
    /// (case-insensitive over the whole file), else the newest map, else null.
    /// </summary>
    public static string? PickMap(F7Sample ev, Func<string, byte[]?> loadMapLowercase)
    {
        ArgumentNullException.ThrowIfNull(ev);
        ArgumentNullException.ThrowIfNull(loadMapLowercase);
        var (mat, mp) = BaseMaterial(ev.Material ?? string.Empty);
        if (mp is not null)
        {
            return mp;
        }

        var needle = Encoding.Latin1.GetBytes(mat);
        foreach (var c in ev.Maps)
        {
            var raw = loadMapLowercase(c);
            if (raw is not null && raw.AsSpan().IndexOf(needle) >= 0)
            {
                return c;
            }
        }

        return ev.Maps.Count > 0 ? ev.Maps[0] : null;
    }

    /// <summary>Python <c>bytes.lower()</c>: ASCII A–Z only.</summary>
    public static byte[] AsciiLower(ReadOnlySpan<byte> raw)
    {
        var copy = raw.ToArray();
        for (var i = 0; i < copy.Length; i++)
        {
            if (copy[i] is >= (byte)'A' and <= (byte)'Z')
            {
                copy[i] += 32;
            }
        }

        return copy;
    }

    private static double[] Floats(Match m) =>
    [
        PyFloat(m.Groups[1].Value),
        PyFloat(m.Groups[2].Value),
        PyFloat(m.Groups[3].Value),
    ];

    /// <summary>Python <c>float()</c> of <c>-?[0-9.]+</c> (accepts <c>.5</c>, <c>1.</c>, <c>-0</c>; rejects <c>.</c>, <c>1.2.3</c>).</summary>
    private static double PyFloat(string s)
    {
        if (s.Count(c => c == '.') > 1 || !s.Any(char.IsAsciiDigit))
        {
            throw new FormatException($"could not convert string to float: '{s}'");
        }

        return double.Parse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
    }

    /// <summary><c>os.path.basename</c> on Windows: after the last <c>/</c> or <c>\</c> (and a drive prefix).</summary>
    private static string BaseName(string p)
    {
        var i = p.LastIndexOfAny(['/', '\\']);
        var name = i >= 0 ? p[(i + 1)..] : p;
        return name.Length >= 2 && name[1] == ':' && i < 0 ? name[2..] : name;
    }
}
