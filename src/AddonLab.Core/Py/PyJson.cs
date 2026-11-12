using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AddonLab.Core.Py;

/// <summary>
/// Python <c>json.dumps</c> / <c>json.loads</c> over <see cref="JsonNode"/> (spec pyformat.md §2).
/// Key order is insertion order. Numbers keep Python's int/float distinction:
/// a parsed token with <c>.</c>/<c>e</c> is a float (written with <see cref="PyFormat.Repr"/>), otherwise an int;
/// created values: <see cref="double"/>/<see cref="float"/> are floats, integer types are ints.
/// </summary>
public static class PyJson
{
    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = false };

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 256,
    };

    /// <summary>Parses JSON text like <c>json.loads</c> (numbers keep their original token).</summary>
    public static JsonNode? Parse(string text) => JsonNode.Parse(text, NodeOptions, DocumentOptions);

    /// <summary>
    /// <c>json.dumps(node, indent=indent, ensure_ascii=ensureAscii)</c>. With <paramref name="indent"/> null the
    /// separators are <c>", "</c> and <c>": "</c> (Python default).
    /// </summary>
    public static string Dumps(JsonNode? node, int? indent = null, bool ensureAscii = true)
    {
        var sb = new StringBuilder();
        Write(sb, node, indent, ensureAscii, 0);
        return sb.ToString();
    }

    /// <summary>True when the value is a Python float (see class remarks).</summary>
    public static bool IsFloat(JsonValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.TryGetValue<JsonElement>(out var element))
        {
            var raw = element.GetRawText();
            return raw.AsSpan().IndexOfAny(".eE") >= 0;
        }

        return value.TryGetValue<double>(out _) || value.TryGetValue<float>(out _) || value.TryGetValue<decimal>(out _);
    }

    private static void Write(StringBuilder sb, JsonNode? node, int? indent, bool ascii, int level)
    {
        switch (node)
        {
            case null:
                sb.Append("null");
                break;
            case JsonObject obj:
                WriteObject(sb, obj, indent, ascii, level);
                break;
            case JsonArray arr:
                WriteArray(sb, arr, indent, ascii, level);
                break;
            case JsonValue value:
                WriteValue(sb, value, ascii);
                break;
            default:
                throw new NotSupportedException(node.GetType().Name);
        }
    }

    private static void WriteObject(StringBuilder sb, JsonObject obj, int? indent, bool ascii, int level)
    {
        if (obj.Count == 0)
        {
            sb.Append("{}");
            return;
        }

        sb.Append('{');
        var first = true;
        foreach (var (key, value) in obj)
        {
            if (!first)
            {
                sb.Append(indent is null ? ", " : ",");
            }

            first = false;
            NewLine(sb, indent, level + 1);
            WriteString(sb, key, ascii);
            sb.Append(": ");
            Write(sb, value, indent, ascii, level + 1);
        }

        NewLine(sb, indent, level);
        sb.Append('}');
    }

    private static void WriteArray(StringBuilder sb, JsonArray arr, int? indent, bool ascii, int level)
    {
        if (arr.Count == 0)
        {
            sb.Append("[]");
            return;
        }

        sb.Append('[');
        for (var i = 0; i < arr.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(indent is null ? ", " : ",");
            }

            NewLine(sb, indent, level + 1);
            Write(sb, arr[i], indent, ascii, level + 1);
        }

        NewLine(sb, indent, level);
        sb.Append(']');
    }

    private static void NewLine(StringBuilder sb, int? indent, int level)
    {
        if (indent is { } n)
        {
            sb.Append('\n').Append(' ', n * level);
        }
    }

    private static void WriteValue(StringBuilder sb, JsonValue value, bool ascii)
    {
        if (value.TryGetValue<JsonElement>(out var element))
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    WriteString(sb, element.GetString()!, ascii);
                    return;
                case JsonValueKind.True:
                    sb.Append("true");
                    return;
                case JsonValueKind.False:
                    sb.Append("false");
                    return;
                case JsonValueKind.Null:
                    sb.Append("null");
                    return;
                case JsonValueKind.Number:
                    var raw = element.GetRawText();
                    if (raw.AsSpan().IndexOfAny(".eE") >= 0)
                    {
                        WriteFloat(sb, double.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(BigInteger.Parse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
                    }

                    return;
                default:
                    throw new NotSupportedException(element.ValueKind.ToString());
            }
        }

        if (value.TryGetValue<string>(out var s))
        {
            WriteString(sb, s, ascii);
        }
        else if (value.TryGetValue<bool>(out var b))
        {
            sb.Append(b ? "true" : "false");
        }
        else if (value.TryGetValue<double>(out var d))
        {
            WriteFloat(sb, d);
        }
        else if (value.TryGetValue<float>(out var f))
        {
            WriteFloat(sb, f);
        }
        else if (value.TryGetValue<long>(out var l))
        {
            sb.Append(l.ToString(CultureInfo.InvariantCulture));
        }
        else if (value.TryGetValue<int>(out var i))
        {
            sb.Append(i.ToString(CultureInfo.InvariantCulture));
        }
        else if (value.TryGetValue<uint>(out var ui))
        {
            sb.Append(ui.ToString(CultureInfo.InvariantCulture));
        }
        else if (value.TryGetValue<ulong>(out var ul))
        {
            sb.Append(ul.ToString(CultureInfo.InvariantCulture));
        }
        else if (value.TryGetValue<short>(out var sh))
        {
            sb.Append(sh.ToString(CultureInfo.InvariantCulture));
        }
        else if (value.TryGetValue<ushort>(out var us))
        {
            sb.Append(us.ToString(CultureInfo.InvariantCulture));
        }
        else if (value.TryGetValue<byte>(out var by))
        {
            sb.Append(by.ToString(CultureInfo.InvariantCulture));
        }
        else if (value.TryGetValue<BigInteger>(out var bi))
        {
            sb.Append(bi.ToString(CultureInfo.InvariantCulture));
        }
        else
        {
            throw new NotSupportedException("Unsupported JSON value: " + value.GetValueKind());
        }
    }

    private static void WriteFloat(StringBuilder sb, double d)
    {
        if (double.IsNaN(d))
        {
            sb.Append("NaN");
        }
        else if (double.IsInfinity(d))
        {
            sb.Append(d > 0 ? "Infinity" : "-Infinity");
        }
        else
        {
            sb.Append(PyFormat.Repr(d));
        }
    }

    /// <summary>Python's <c>py_encode_basestring(_ascii)</c>.</summary>
    public static void WriteString(StringBuilder sb, string s, bool ascii)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(s);
        sb.Append('"');
        foreach (var c in s)
        {
            switch (c)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                case '\b':
                    sb.Append("\\b");
                    break;
                case '\f':
                    sb.Append("\\f");
                    break;
                default:
                    if (c < 0x20 || (ascii && c > 0x7E))
                    {
                        // UTF-16 code units = Python's surrogate pairs above the BMP.
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        sb.Append('"');
    }
}
