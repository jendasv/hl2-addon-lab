using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace AddonLab.Core.Py;

/// <summary>
/// Python <c>str()</c> / <c>repr()</c> of a JSON-decoded value (<c>"%s" % x</c> in the oracle): <c>None</c>,
/// <c>True</c>, int vs float repr, lists as <c>[1, 2]</c>, strings inside containers quoted.
/// </summary>
public static class PyStr
{
    public static string Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : Repr(node);

    public static string Repr(JsonNode? node)
    {
        switch (node)
        {
            case null:
                return "None";
            case JsonArray a:
                return "[" + string.Join(", ", a.Select(Repr)) + "]";
            case JsonObject o:
                return "{" + string.Join(", ", o.Select(kv => QuoteString(kv.Key) + ": " + Repr(kv.Value))) + "}";
            case JsonValue v:
                if (v.TryGetValue<string>(out var s))
                {
                    return QuoteString(s);
                }

                if (v.TryGetValue<bool>(out var b))
                {
                    return b ? "True" : "False";
                }

                if (PyJson.IsFloat(v))
                {
                    return PyFormat.Repr(v.GetValue<double>());
                }

                return PyJson.Dumps(v); // integer text
            default:
                throw new NotSupportedException(node.GetType().Name);
        }
    }

    /// <summary>Python repr of a str: single quotes unless the text contains <c>'</c> and no <c>"</c>.</summary>
    public static string QuoteString(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var q = s.Contains('\'', StringComparison.Ordinal) && !s.Contains('"', StringComparison.Ordinal) ? '"' : '\'';
        var sb = new StringBuilder().Append(q);
        foreach (var c in s)
        {
            switch (c)
            {
                case '\\':
                    sb.Append(@"\\");
                    break;
                case '\n':
                    sb.Append(@"\n");
                    break;
                case '\r':
                    sb.Append(@"\r");
                    break;
                case '\t':
                    sb.Append(@"\t");
                    break;
                default:
                    if (c == q)
                    {
                        sb.Append('\\').Append(c);
                    }
                    else if (c < 0x20 || c == 0x7F)
                    {
                        sb.Append(CultureInfo.InvariantCulture, $"\\x{(int)c:x2}");
                    }
                    else
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        return sb.Append(q).ToString();
    }
}
