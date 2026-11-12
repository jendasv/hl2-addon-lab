using System.Globalization;
using System.Resources;

namespace AddonLab.Host.Localization;

/// <summary>
/// Languages of the UI and CLI (ADR-14). English is the neutral resource (<c>Strings.resx</c>), other languages are
/// satellite resources (<c>Strings.&lt;code&gt;.resx</c>). Adding a language = a new .resx, a new UI locale file and
/// a new entry in <see cref="Supported"/>.
/// </summary>
public static class Languages
{
    public const string Default = "en";

    /// <summary>Supported codes, default first.</summary>
    public static IReadOnlyList<string> Supported { get; } = [Default, "cs"];

    public static bool IsSupported(string? code) =>
        code is not null && Supported.Contains(code, StringComparer.Ordinal);
}

/// <summary>Localized texts for .NET edges (CLI, errors, notifications). Core never formats user texts.</summary>
public static class Text
{
    private static readonly ResourceManager Resources =
        new("AddonLab.Host.Localization.Strings", typeof(Text).Assembly);

    /// <summary>Returns the text for <paramref name="key"/> in <paramref name="language"/> (falls back to English).</summary>
    /// <exception cref="KeyNotFoundException">The key does not exist even in English.</exception>
    public static string Get(string key, string language, params object?[] args)
    {
        var culture = CultureInfo.GetCultureInfo(Languages.IsSupported(language) ? language : Languages.Default);
        var format = Resources.GetString(key, culture)
            ?? throw new KeyNotFoundException($"Missing localized text '{key}'.");
        // Numbers in messages follow the UI language (display only, never data – data is always invariant).
        return args.Length == 0 ? format : string.Format(culture, format, args);
    }

    /// <summary>All keys of one language, without fallback (for key-parity tests).</summary>
    internal static IReadOnlySet<string> Keys(string language)
    {
        var culture = language == Languages.Default ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(language);
        var set = Resources.GetResourceSet(culture, createIfNotExists: true, tryParents: false)
            ?? throw new InvalidOperationException($"No resources for '{language}'.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in set)
        {
            keys.Add((string)entry.Key);
        }

        return keys;
    }
}
