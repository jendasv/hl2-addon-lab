using System.CommandLine.Parsing;
using System.Globalization;

namespace AddonLab.Cli;

/// <summary>
/// Numbers on the command line are always invariant („0.33“) – the default parser of System.CommandLine uses the current
/// culture, so under cs-CZ „0.33“ failed (19. 11.). A comma is accepted too.
/// </summary>
internal static class CliNumber
{
    public static double? Parse(ArgumentResult r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var text = r.Tokens.Count > 0 ? r.Tokens[0].Value.Replace(',', '.') : string.Empty;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
        {
            return v;
        }

        r.AddError(text);
        return null;
    }
}
