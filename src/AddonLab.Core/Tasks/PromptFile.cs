using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AddonLab.Core.Py;

namespace AddonLab.Core.Tasks;

/// <summary>Kind of a top-level block of <c>prompt.txt</c> (spec prompts.md §5).</summary>
public enum PromptBlockKind
{
    Header,
    Layer,
    NextSample,
    Footer,
}

/// <summary>
/// One block of <c>prompt.txt</c>. <see cref="Text"/> is exactly the file content of the block (newlines as in the
/// file, no BOM), so concatenating all blocks gives the original text.
/// </summary>
public sealed class PromptBlock
{
    internal PromptBlock(PromptBlockKind kind, string text)
    {
        Kind = kind;
        Text = text;
        if (kind == PromptBlockKind.Layer)
        {
            ParseLayerTitle();
        }
    }

    public PromptBlockKind Kind { get; }

    public string Text { get; internal set; }

    /// <summary>Layer number from <c>VRSTVA n:</c> (layers only).</summary>
    public int? Number { get; private set; }

    /// <summary>Layer material from <c>VRSTVA n: &lt;material&gt; – &lt;role&gt;</c> (layers only).</summary>
    public string? Material { get; private set; }

    public string? Role { get; private set; }

    /// <summary>SHA-256 of the block bytes (UTF-8, no BOM), lowercase hex.</summary>
    public string Hash => PromptFile.Sha256(Text);

    /// <summary>
    /// PROMPT sub-block: from the line starting with <c>PROMPT</c> through the <c>Negativně:</c> line (inclusive, with
    /// its newline); to the end of the block when <c>Negativně:</c> is missing. Null when there is no PROMPT line.
    /// </summary>
    public Range? PromptRange => SubRange(PromptFile.PromptPrefix, PromptFile.NegativePrefix, inclusiveEnd: true);

    /// <summary>REZERVA sub-block: from the <c>REZERVA</c> line up to the line before <c>PROMPT</c>.</summary>
    public Range? ReserveRange => SubRange(PromptFile.ReservePrefix, PromptFile.PromptPrefix, inclusiveEnd: false);

    public string? PromptText => PromptRange is { } r ? Text[r] : null;

    public string? PromptHash => PromptText is { } t ? PromptFile.Sha256(t) : null;

    private Range? SubRange(string startPrefix, string endPrefix, bool inclusiveEnd)
    {
        int? start = null;
        foreach (var (s, e, content) in PromptFile.Lines(Text))
        {
            if (start is null)
            {
                if (content.StartsWith(startPrefix, StringComparison.Ordinal))
                {
                    start = s;
                }

                continue;
            }

            if (content.StartsWith(endPrefix, StringComparison.Ordinal))
            {
                return new Range(start.Value, inclusiveEnd ? e : s);
            }
        }

        return start is { } st ? new Range(st, Text.Length) : null;
    }

    private void ParseLayerTitle()
    {
        foreach (var (_, _, content) in PromptFile.Lines(Text))
        {
            if (!content.StartsWith(PromptFile.LayerPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var rest = content[PromptFile.LayerPrefix.Length..];
            var colon = rest.IndexOf(": ", StringComparison.Ordinal);
            if (colon < 0)
            {
                return;
            }

            if (int.TryParse(rest.AsSpan(0, colon), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n))
            {
                Number = n;
            }

            var title = rest[(colon + 2)..];
            var dash = title.IndexOf(PromptFile.TitleSeparator, StringComparison.Ordinal);
            Material = dash < 0 ? title : title[..dash];
            Role = dash < 0 ? null : title[(dash + PromptFile.TitleSeparator.Length)..];
            return;
        }
    }
}

/// <summary>
/// <c>prompt.txt</c> split into blocks (spec prompts.md §5, PLAN §7.3). Parse → <see cref="ToBytes"/> returns the
/// original bytes. The app changes a block only when its hash equals the stored one and adds text only by appending.
/// </summary>
public sealed class PromptFile
{
    public const string LayerPrefix = "VRSTVA ";
    public const string PromptPrefix = "PROMPT";
    public const string NegativePrefix = "Negativně:";
    public const string ReservePrefix = "REZERVA";
    public const string NextSamplePrefix = "DALŠÍ VZOREK";
    public const string TitleSeparator = " – ";

    public static readonly string LayerRule = new('=', 70);
    public static readonly string FooterRule = new('-', 70);
    public static readonly string SampleRule = new('#', 70);

    private PromptFile(bool hasBom, List<PromptBlock> blocks)
    {
        HasBom = hasBom;
        Blocks = blocks;
    }

    public bool HasBom { get; }

    public IReadOnlyList<PromptBlock> Blocks { get; private set; }

    public string Text => string.Concat(Blocks.Select(b => b.Text));

    /// <summary>Parses the file bytes. Invalid UTF-8 → <see cref="InvalidDataException"/> (the app then leaves the file alone).</summary>
    public static PromptFile Parse(ReadOnlySpan<byte> raw)
    {
        var bom = raw.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]);
        string text;
        try
        {
            text = PyText.Utf8.GetString(bom ? raw[3..] : raw);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("prompt.txt is not valid UTF-8.", ex);
        }

        return new PromptFile(bom, Split(text));
    }

    public static PromptFile Load(string path) => Parse(File.ReadAllBytes(path));

    public byte[] ToBytes()
    {
        var body = PyText.Utf8.GetBytes(Text);
        return HasBom ? [0xEF, 0xBB, 0xBF, .. body] : body;
    }

    /// <summary>The last layer block with this material (repeated <c>ukol</c> → the last one wins).</summary>
    public PromptBlock? FindLayer(string material) =>
        Blocks.LastOrDefault(b => b.Kind == PromptBlockKind.Layer && string.Equals(b.Material, material, StringComparison.Ordinal));

    /// <summary>Current hashes of a layer for <c>prompt_hash</c>.</summary>
    public PromptHash? HashOf(string material) =>
        FindLayer(material) is { } b ? new PromptHash(b.Hash, b.PromptHash ?? Sha256(string.Empty)) : null;

    /// <summary>
    /// Replaces the PROMPT sub-block of a layer when nobody edited it (its hash equals <paramref name="expectedHash"/>).
    /// <paramref name="newText"/> must use the file's newlines. Returns false and changes nothing otherwise.
    /// </summary>
    public bool TryReplacePrompt(string material, string expectedHash, string newText)
    {
        ArgumentNullException.ThrowIfNull(newText);
        if (FindLayer(material) is not { PromptRange: { } r } b || b.PromptHash != expectedHash)
        {
            return false;
        }

        var (offset, length) = r.GetOffsetAndLength(b.Text.Length);
        b.Text = string.Concat(b.Text.AsSpan(0, offset), newText, b.Text.AsSpan(offset + length));
        Blocks = Split(Text);
        return true;
    }

    public const string SaveAsPrefix = "Ulož jako: ";
    public const string LastImagePrefix = "Poslední obrázek: ";
    public const string ProcessingPrefix = "Zpracování (spustí se samo";

    /// <summary>
    /// After an image was installed (13 Nov): in the layer of <paramref name="material"/> the <c>Ulož jako</c> line and the
    /// processing command point to the next free file <paramref name="nextImage"/> and a line <c>Poslední obrázek: …</c>
    /// (replaced on each install) is put right before <c>Ulož jako</c>. Only these lines change – the PROMPT sub-block and
    /// any hand edits stay. Returns false when the layer or its <c>Ulož jako</c> line is missing.
    /// </summary>
    public bool TrySetImageLines(string material, string stem, string nextImage, string lastImageText)
    {
        ArgumentNullException.ThrowIfNull(stem);
        if (FindLayer(material) is not { } b)
        {
            return false;
        }

        var file = new Regex(Regex.Escape(stem) + @"_\d+\.png", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var sb = new StringBuilder();
        var done = false;
        foreach (var (start, end, content) in Lines(b.Text))
        {
            var newline = b.Text[(start + content.Length)..end];
            if (content.StartsWith(LastImagePrefix, StringComparison.Ordinal))
            {
                continue; // replaced below
            }

            if (content.StartsWith(SaveAsPrefix, StringComparison.Ordinal) && !done)
            {
                sb.Append(LastImagePrefix).Append(lastImageText).Append(newline.Length > 0 ? newline : "\r\n");
                sb.Append(file.Replace(content, nextImage, 1)).Append(newline);
                done = true;
                continue;
            }

            sb.Append(content.StartsWith(ProcessingPrefix, StringComparison.Ordinal) ? file.Replace(content, nextImage, 1) : content).Append(newline);
        }

        if (!done)
        {
            return false;
        }

        b.Text = sb.ToString();
        Blocks = Split(Text);
        return true;
    }

    /// <summary>Replaces a whole layer block when its hash equals <paramref name="expectedHash"/>.</summary>
    public bool TryReplaceLayer(string material, string expectedHash, string newText)
    {
        ArgumentNullException.ThrowIfNull(newText);
        if (FindLayer(material) is not { } b || b.Hash != expectedHash)
        {
            return false;
        }

        b.Text = newText;
        Blocks = Split(Text);
        return true;
    }

    /// <summary>
    /// Appends lines at the end (CRLF after each). A file that does not end with a newline gets one first – the same
    /// result as the oracle's <c>"\n".join(old + add)</c>. Existing text is never touched (trailing empty lines stay).
    /// </summary>
    public void AppendLines(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var sb = new StringBuilder(Text);
        if (sb.Length > 0 && sb[^1] is not ('\n' or '\r'))
        {
            sb.Append("\r\n");
        }

        foreach (var l in lines)
        {
            sb.Append(l).Append("\r\n");
        }

        Blocks = Split(sb.ToString());
    }

    public static string Sha256(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(PyText.Utf8.GetBytes(text)));

    /// <summary>Lines with their start, end (after the newline) and content (without the newline: CRLF, LF or CR).</summary>
    internal static IEnumerable<(int Start, int End, string Content)> Lines(string text)
    {
        var i = 0;
        while (i < text.Length)
        {
            var j = text.IndexOfAny(['\r', '\n'], i);
            if (j < 0)
            {
                yield return (i, text.Length, text[i..]);
                yield break;
            }

            var end = text[j] == '\r' && j + 1 < text.Length && text[j + 1] == '\n' ? j + 2 : j + 1;
            yield return (i, end, text[i..j]);
            i = end;
        }
    }

    private static List<PromptBlock> Split(string text)
    {
        var lines = Lines(text).ToList();
        var starts = new SortedSet<int>();
        for (var k = 0; k < lines.Count; k++)
        {
            var c = lines[k].Content;
            if (c == LayerRule && k + 1 < lines.Count && lines[k + 1].Content.StartsWith(LayerPrefix, StringComparison.Ordinal))
            {
                starts.Add(k);
            }
            else if (c == FooterRule)
            {
                starts.Add(k);
            }
            else if (c == SampleRule)
            {
                // The empty line before ###### belongs to the DALŠÍ VZOREK block.
                starts.Add(k > 0 && lines[k - 1].Content.Length == 0 && !starts.Contains(k - 1) ? k - 1 : k);
            }
        }

        var blocks = new List<PromptBlock>();
        var bounds = starts.Prepend(0).Distinct().Append(lines.Count).ToList();
        for (var b = 0; b + 1 < bounds.Count; b++)
        {
            var (from, to) = (bounds[b], bounds[b + 1]);
            if (from == to)
            {
                continue;
            }

            var chunk = text[lines[from].Start..lines[to - 1].End];
            var first = lines[from].Content;
            var kind = first == LayerRule ? PromptBlockKind.Layer
                : first == FooterRule ? PromptBlockKind.Footer
                : first == SampleRule || (first.Length == 0 && from + 1 < lines.Count && lines[from + 1].Content == SampleRule && starts.Contains(from))
                    ? PromptBlockKind.NextSample
                : PromptBlockKind.Header;
            blocks.Add(new PromptBlock(kind, chunk));
        }

        return blocks;
    }
}
