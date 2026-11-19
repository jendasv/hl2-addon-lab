using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AddonLab.Core.Deploy;

/// <summary>Paths of the deploy pipeline (settings): Python of LibreOffice, <c>C:\addonlab</c> (cwd, tools\, measure\), the game log.</summary>
public sealed record PipelineOptions(string Python, string AddonlabRoot, string ConsoleLog, TimeSpan StepTimeout)
{
    public string Tools => Path.Combine(AddonlabRoot, "tools");
}

/// <summary>One finished step: script, exit code, output; <see cref="Last"/> = last non-empty stdout line (oracle <c>last</c>).</summary>
public sealed record StepResult(string Script, IReadOnlyList<string> Args, int ExitCode, string Stdout, string Stderr, TimeSpan Duration)
{
    public string Last => Stdout.Split('\n').Select(l => l.TrimEnd('\r')).LastOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";

    public bool Ok => ExitCode == 0;
}

/// <summary>Runs a process (replaceable in tests).</summary>
public delegate Task<StepResult> StepRunner(ProcessStartInfo start, string script, IReadOnlyList<string> args, CancellationToken cancellationToken);

/// <summary>
/// The Python deploy pipeline (ADR-10, spec deploy.md §2): the scripts in <c>C:\addonlab\tools\</c> run with the Python
/// of LibreOffice, cwd = <c>C:\addonlab</c>, <c>PYTHONIOENCODING=utf-8</c>, the lock token in
/// <see cref="DeployLock.EnvToken"/>. Only stable lines are interpreted: exit code, <c>chybejici textury</c>, <c>lint</c>, <c>lisi se 0</c>.
/// </summary>
public sealed partial class PythonPipeline(PipelineOptions options, StepRunner? runner = null)
{
    [GeneratedRegex(@"kontrola: hra vidi \d+ souboru, custom_src\+zaklad \d+, lisi se 0\b", RegexOptions.CultureInvariant)]
    private static partial Regex DeployOk();

    [GeneratedRegex(@"^== chybejici textury \(sachovnice ve hre\): (\d+) VMT", RegexOptions.CultureInvariant)]
    private static partial Regex MissingHeader();

    [GeneratedRegex(@"^== lint: VMT s problemem: (\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex LintHeader();

    public PipelineOptions Options => options;

    /// <summary>Raised after each step (live output for UI/CLI).</summary>
    public event Action<StepResult>? StepDone;

    /// <summary>Raised when a step starts (script, args) – the UI shows the running step with its time.</summary>
    public event Action<string, IReadOnlyList<string>>? StepStarting;

    public ProcessStartInfo StartInfo(string script, IReadOnlyList<string> args, string? token)
    {
        ArgumentNullException.ThrowIfNull(args);
        var psi = new ProcessStartInfo(options.Python)
        {
            WorkingDirectory = options.AddonlabRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add(Path.Combine("tools", script));
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        if (token is not null)
        {
            psi.Environment[DeployLock.EnvToken] = token;
        }
        else
        {
            psi.Environment.Remove(DeployLock.EnvToken);
        }

        return psi;
    }

    public async Task<StepResult> RunAsync(string script, IReadOnlyList<string> args, string? token, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(options.StepTimeout);
        StepStarting?.Invoke(script, args);
        var r = await (runner ?? RunProcessAsync)(StartInfo(script, args, token), script, args, cts.Token).ConfigureAwait(false);
        StepDone?.Invoke(r);
        return r;
    }

    public static async Task<StepResult> RunProcessAsync(ProcessStartInfo start, string script, IReadOnlyList<string> args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(start);
        var sw = Stopwatch.StartNew();
        using var p = Process.Start(start) ?? throw new InvalidOperationException($"{script} did not start");
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        try
        {
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);
            throw;
        }

        return new StepResult(script, args, p.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false), sw.Elapsed);
    }

    /// <summary>VMTs of <c>check_all po</c> that will show the checkerboard (the listed lines after the header).</summary>
    public static IReadOnlyList<string> MissingTextures(string checkOutput)
    {
        ArgumentNullException.ThrowIfNull(checkOutput);
        var lines = checkOutput.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var i = lines.FindIndex(l => MissingHeader().IsMatch(l));
        if (i < 0)
        {
            return [];
        }

        return lines.Skip(i + 1).TakeWhile(l => l.StartsWith("   ", StringComparison.Ordinal))
            .Select(l => l.Trim().Split(' ', 2)[0]).ToList();
    }

    /// <summary>
    /// Number of active VMTs that <c>lint_vmt.py</c> (run by <c>check_all po</c>) reports as unreadable for the engine
    /// (e.g. no shader name first – 13 Nov, blendrockdirt008d); null when the line is missing.
    /// </summary>
    public static int? InvalidVmtCount(string checkOutput)
    {
        ArgumentNullException.ThrowIfNull(checkOutput);
        foreach (var l in checkOutput.Split('\n'))
        {
            var m = LintHeader().Match(l.TrimEnd('\r'));
            if (m.Success)
            {
                return int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    /// <summary>Material paths listed in <c>out\lint_vmt.txt</c> (entry lines: label, path; details are indented).</summary>
    public IReadOnlyList<string> InvalidVmts()
    {
        var p = Path.Combine(options.AddonlabRoot, "out", "lint_vmt.txt");
        if (!File.Exists(p))
        {
            return [];
        }

        return File.ReadAllLines(p, System.Text.Encoding.UTF8)
            .Where(l => l.Length > 0 && !char.IsWhiteSpace(l[0]))
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } f ? f[1] : l.Trim())
            .ToList();
    }

    /// <summary>Last line of <c>vpk_build.py nasad --ok</c> when nothing changed (it then skips its own kontrola).</summary>
    public const string NothingToPack = "beze zmeny";

    public static bool DeployMatches(string vpkLast) => DeployOk().IsMatch(vpkLast ?? "");

    /// <summary>VMT path of a material as check_all lists it.</summary>
    public static string VmtOf(string material) => "materials/" + material.ToLowerInvariant().Replace('\\', '/') + ".vmt";

    /// <summary>Copies <c>console.log</c> to <c>measure\povrch_MMDD_HHMM.log</c>, verifies the size, then deletes the original (oracle <c>deploy</c>).</summary>
    public string? ArchiveConsoleLog(DateTimeOffset now)
    {
        var log = options.ConsoleLog;
        if (!File.Exists(log))
        {
            return null;
        }

        var dir = Path.Combine(options.AddonlabRoot, "measure");
        Directory.CreateDirectory(dir);
        var stamp = now.ToString("MMdd_HHmm", CultureInfo.InvariantCulture);
        var dst = Path.Combine(dir, $"povrch_{stamp}.log");
        for (var n = 2; File.Exists(dst); n++)
        {
            dst = Path.Combine(dir, $"povrch_{stamp}_{n}.log"); // never overwrite an earlier archive
        }

        File.Copy(log, dst);
        if (new FileInfo(dst).Length != new FileInfo(log).Length)
        {
            throw new IOException($"Archive copy differs in size: {dst}");
        }

        File.Delete(log); // documented project procedure (game closed only), the copy is verified above
        return dst;
    }
}
