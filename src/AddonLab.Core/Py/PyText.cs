using System.Text;

namespace AddonLab.Core.Py;

/// <summary>Python text helpers: <c>str.splitlines()</c> and text-mode file writing (spec pyformat.md §1, §6).</summary>
public static class PyText
{
    /// <summary>UTF-8 without BOM (Python <c>encoding="utf-8"</c>).</summary>
    public static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>UTF-8 with BOM (Python <c>encoding="utf-8-sig"</c>).</summary>
    public static readonly Encoding Utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

    /// <summary>latin-1: every byte maps to U+0000–U+00FF and back.</summary>
    public static Encoding Latin1 => Encoding.Latin1;

    /// <summary>
    /// <c>str.splitlines()</c>: splits on <c>\n</c>, <c>\r</c>, <c>\r\n</c>, <c>\v</c>, <c>\f</c>, <c>\x1c</c>–<c>\x1e</c>,
    /// <c>\x85</c>, U+2028, U+2029; a trailing separator does not add an empty line.
    /// </summary>
    public static List<string> SplitLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = new List<string>();
        var start = 0;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (IsLineBreak(c))
            {
                lines.Add(text[start..i]);
                i += c == '\r' && i + 1 < text.Length && text[i + 1] == '\n' ? 2 : 1;
                start = i;
            }
            else
            {
                i++;
            }
        }

        if (start < text.Length)
        {
            lines.Add(text[start..]);
        }

        return lines;
    }

    private static bool IsLineBreak(char c) =>
        c is '\n' or '\r' or '\v' or '\f' or '\x1c' or '\x1d' or '\x1e' or '\x85'
        || c == LineSeparator || c == ParagraphSeparator;

    // U+2028/U+2029 written as numbers: as character literals they would end the C# source line.
    private const char LineSeparator = (char)0x2028;
    private const char ParagraphSeparator = (char)0x2029;

    /// <summary>
    /// Text-mode write: every <c>\n</c> becomes <paramref name="newline"/> (Windows text mode = <c>\r\n</c>),
    /// then encoded with <paramref name="encoding"/> (BOM emitted only by <see cref="Utf8Bom"/>).
    /// </summary>
    public static byte[] Encode(string text, Encoding encoding, string newline = "\r\n")
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(encoding);
        var converted = newline == "\n" ? text : text.Replace("\n", newline, StringComparison.Ordinal);
        var preamble = encoding.GetPreamble();
        var body = encoding.GetBytes(converted);
        if (preamble.Length == 0)
        {
            return body;
        }

        var all = new byte[preamble.Length + body.Length];
        preamble.CopyTo(all, 0);
        body.CopyTo(all, preamble.Length);
        return all;
    }
}
