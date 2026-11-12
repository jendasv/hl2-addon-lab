using System.Globalization;

namespace AddonLab.Imaging.Pbr;

/// <summary>Result of one pbrtool command: exit code (0 ok, 1 error, 2 unknown command) and captured output.</summary>
public sealed record PbrResult(int ExitCode, string Output, string Error);

/// <summary>
/// The taken-over pbrtool (<c>PbrToolLegacy.cs</c>, spec imaging.md §8) with the same command line as
/// <c>pbrtool.exe</c>. Output is captured per call and formatted as <c>cs-CZ</c> (the oracle's log on this PC);
/// parsing inside pbrtool is invariant. Calls are serialized – the legacy code is not designed for concurrency.
/// </summary>
public static class PbrTool
{
    private static readonly Lock Gate = new();
    private static readonly CultureInfo OutputCulture = CultureInfo.GetCultureInfo("cs-CZ");

    public static PbrResult Run(params string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        lock (Gate)
        {
            var output = new StringWriter(OutputCulture) { NewLine = "\n" };
            var error = new StringWriter(OutputCulture) { NewLine = "\n" };
            var culture = CultureInfo.CurrentCulture;
            var uiCulture = CultureInfo.CurrentUICulture;
            PbrConsole.Out = output;
            PbrConsole.Error = error;
            try
            {
                CultureInfo.CurrentCulture = OutputCulture;
                var code = P.Execute(args);
                return new PbrResult(code, output.ToString(), error.ToString());
            }
            finally
            {
                CultureInfo.CurrentCulture = culture;
                CultureInfo.CurrentUICulture = uiCulture;
                PbrConsole.Out = TextWriter.Null;
                PbrConsole.Error = TextWriter.Null;
            }
        }
    }
}

/// <summary>Stand-in for <see cref="System.Console"/> inside the taken-over code.</summary>
internal static class PbrConsole
{
    public static TextWriter Out { get; set; } = TextWriter.Null;

    public static TextWriter Error { get; set; } = TextWriter.Null;

    public static void WriteLine() => Out.WriteLine();

    public static void WriteLine(string? value) => Out.WriteLine(value);

    public static void Write(string? value) => Out.Write(value);
}
