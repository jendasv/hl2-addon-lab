using System.Text.RegularExpressions;

namespace AddonLab.Core.Tasks;

/// <summary>Kind of a task state (spec formats.md §3, tasks.md §3).</summary>
public enum TaskStateKind
{
    /// <summary>Value the app does not know (kept as is).</summary>
    Unknown,

    /// <summary><c>ceka na obrazek</c>.</summary>
    WaitingForImage,

    /// <summary><c>CHYBA zpracovani (zpracovani_&lt;stem&gt;.log)</c>.</summary>
    ProcessingError,

    /// <summary><c>zdroj hotov, ceka na nasazeni</c>.</summary>
    SourceReady,

    /// <summary><c>zpracovano, ceka na potvrzeni</c> (app, two-step install).</summary>
    WaitingForConfirmation,

    /// <summary><c>ceka na zavreni hry</c> (app).</summary>
    WaitingForGameExit,

    /// <summary><c>NASAZENO &lt;dd. mm. HH:MM&gt; (&lt;result&gt;)</c>.</summary>
    Deployed,

    /// <summary>
    /// <c>CHYBA nasazeni (&lt;step&gt;: &lt;line&gt;)</c> (app) or the oracle's <c>NASAZENO … (CHYBA …)</c>.
    /// </summary>
    DeployError,
}

/// <summary>Parsed <c>stav</c>. State values are data (Czech without diacritics); the UI localizes <see cref="Kind"/>.</summary>
public sealed partial record TaskState(TaskStateKind Kind, string Text, string? Detail)
{
    public const string WaitingForImageText = "ceka na obrazek";
    public const string SourceReadyText = "zdroj hotov, ceka na nasazeni";
    public const string WaitingForConfirmationText = "zpracovano, ceka na potvrzeni";
    public const string WaitingForGameExitText = "ceka na zavreni hry";

    public static TaskState Parse(string? text)
    {
        var t = text ?? string.Empty;
        switch (t)
        {
            case WaitingForImageText:
                return new(TaskStateKind.WaitingForImage, t, null);
            case SourceReadyText:
                return new(TaskStateKind.SourceReady, t, null);
            case WaitingForConfirmationText:
                return new(TaskStateKind.WaitingForConfirmation, t, null);
            case WaitingForGameExitText:
                return new(TaskStateKind.WaitingForGameExit, t, null);
        }

        if (ProcessingErrorPattern().Match(t) is { Success: true } pe)
        {
            return new(TaskStateKind.ProcessingError, t, pe.Groups[1].Value);
        }

        if (DeployErrorPattern().Match(t) is { Success: true } de)
        {
            return new(TaskStateKind.DeployError, t, de.Groups[1].Value);
        }

        if (DeployedPattern().Match(t) is { Success: true } d)
        {
            var result = d.Groups[2].Value;
            return result.StartsWith("CHYBA", StringComparison.Ordinal)
                ? new(TaskStateKind.DeployError, t, result)
                : new(TaskStateKind.Deployed, t, result);
        }

        return new(TaskStateKind.Unknown, t, null);
    }

    public static string ProcessingError(string stem) => $"CHYBA zpracovani (zpracovani_{stem}.log)";

    [GeneratedRegex(@"^CHYBA zpracovani \((.*)\)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex ProcessingErrorPattern();

    [GeneratedRegex(@"^CHYBA nasazeni \((.*)\)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex DeployErrorPattern();

    [GeneratedRegex(@"^NASAZENO ([0-9]{2}\. [0-9]{2}\. [0-9]{2}:[0-9]{2}) \((.*)\)\z", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex DeployedPattern();
}
