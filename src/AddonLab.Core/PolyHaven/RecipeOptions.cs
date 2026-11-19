using System.Globalization;
using System.Text.RegularExpressions;

namespace AddonLab.Core.PolyHaven;

/// <summary>
/// Reading and editing one <c>surfaces\recipes.txt</c> line (<c>material asset profile env [key=value ...]  # comment</c>)
/// and <c>surfaces\profiles.txt</c> values – the same rules as surf.py <c>read_recipes</c> / <c>cfg_for</c>.
/// </summary>
public static partial class RecipeOptions
{
    /// <summary>surf.py defaults when neither the recipe nor the profile sets them (<c>build_one</c>).</summary>
    public const double SurfGlossLow = 0.0;
    public const double SurfGlossHigh = 0.45;

    private static string[] Tokens(string line) =>
        line.Split('#', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    public static string? Asset(string line) => Tokens(line) is { Length: > 1 } t ? t[1] : null;

    public static string? Profile(string line) => Tokens(line) is { Length: > 2 } t ? t[2] : null;

    public static string Env(string line) => Tokens(line) is { Length: > 3 } t ? t[3] : "venku";

    /// <summary><c>key=value</c> after the 4 columns, or null.</summary>
    public static string? Option(string line, string key)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Tokens(line).Skip(4).Where(t => t.StartsWith(key + "=", StringComparison.Ordinal)).Select(t => t[(key.Length + 1)..]).LastOrDefault();
    }

    public static double? Number(string line, string key) =>
        Option(line, key) is { } v && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    /// <summary>The line with <c>key=value</c> set (replaced in place or added before the comment; null removes it).</summary>
    public static string With(string line, string key, string? value)
    {
        ArgumentNullException.ThrowIfNull(line);
        var parts = line.Split('#', 2);
        var code = parts[0].TrimEnd();
        var re = new Regex(@"\s+" + Regex.Escape(key) + @"=\S*", RegexOptions.CultureInvariant);
        var has = Tokens(line).Skip(4).Any(t => t.StartsWith(key + "=", StringComparison.Ordinal));
        if (value is null)
        {
            code = re.Replace(code, string.Empty);
        }
        else if (has)
        {
            code = re.Replace(code, "  " + key + "=" + value, 1);
        }
        else
        {
            code += "  " + key + "=" + value;
        }

        return parts.Length > 1 ? code + "  #" + parts[1] : code;
    }

    public static string With(string line, string key, double value) =>
        With(line, key, value.ToString("0.00", CultureInfo.InvariantCulture));

    /// <summary>The line with the environment column (4th) set to <c>uvnitr</c> / <c>venku</c>; padding kept.</summary>
    public static string WithEnv(string line, string env)
    {
        ArgumentNullException.ThrowIfNull(line);
        var m = EnvRe().Match(line);
        if (!m.Success)
        {
            return line;
        }

        var old = m.Groups["env"].Value;
        var pad = m.Groups["pad"].Value;
        var newPad = pad.Length + old.Length - env.Length >= 1 ? new string(' ', pad.Length + old.Length - env.Length) : " ";
        return line[..m.Groups["env"].Index] + env + newPad + line[(m.Groups["pad"].Index + pad.Length)..];
    }

    [GeneratedRegex(@"^\s*\S+\s+\S+\s+\S+\s+(?<env>\S+)(?<pad>\s*)", RegexOptions.CultureInvariant)]
    private static partial Regex EnvRe();

    /// <summary>A <c>profiles.txt</c> value: the profile section over <c>[default]</c>; null when neither has it.</summary>
    public static double? ProfileValue(string text, string profile, string key)
    {
        ArgumentNullException.ThrowIfNull(text);
        double? def = null, own = null;
        string? section = null;
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var l = raw.Split('#', 2)[0].Trim();
            if (l.StartsWith('[') && l.EndsWith(']'))
            {
                section = l[1..^1].Trim();
                continue;
            }

            var kv = l.Split('=', 2);
            if (kv.Length == 2 && kv[0].Trim() == key && double.TryParse(kv[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            {
                if (section == "default")
                {
                    def = v;
                }
                else if (section == profile)
                {
                    own = v;
                }
            }
        }

        return own ?? def;
    }

    /// <summary>Effective gloss mask range of a recipe line (recipe over profile over surf.py defaults).</summary>
    public static (double Low, double High, bool Explicit) GlossRange(string line, string profilesText)
    {
        var profile = Profile(line) ?? "default";
        var lo = Number(line, "gloss_low");
        var hi = Number(line, "gloss_high");
        return (lo ?? ProfileValue(profilesText, profile, "gloss_low") ?? SurfGlossLow,
            hi ?? ProfileValue(profilesText, profile, "gloss_high") ?? SurfGlossHigh, lo is not null || hi is not null);
    }
}
