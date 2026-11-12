using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AddonLab.Core.Prompts;

namespace AddonLab.Ai.Claude;

/// <summary>Output of one process run.</summary>
public sealed record ProcessOutput(int ExitCode, string Stdout, string Stderr);

/// <summary>Runs a process with stdin text (replaceable in tests).</summary>
public delegate Task<ProcessOutput> ProcessRunner(ProcessStartInfo start, string stdin, CancellationToken cancellationToken);

/// <summary>The refiner failed (CLI missing, error result, no structured output).</summary>
public sealed class ClaudeCliException(string message) : Exception(message);

/// <summary>
/// Prompt refinement through the user's Claude Code CLI (decision 12 Nov: subscription, no API key):
/// <c>claude -p --model &lt;m&gt; --output-format json --json-schema &lt;schema&gt; --allowedTools Read --add-dir …</c>,
/// the request on stdin, the answer in <c>structured_output</c>. Runs in a temp folder so no project CLAUDE.md is loaded.
/// </summary>
public sealed partial class ClaudeCliRefiner(string cli, string model, ProcessRunner? runner = null) : IPromptRefiner
{
    public const string Schema =
        """{"type":"object","properties":{"prompt":{"type":"string"},"negativ":{"type":"string"},"poznamka":{"type":"string"}},"required":["prompt","negativ","poznamka"],"additionalProperties":false}""";

    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    private static readonly Lazy<string> Instructions = new(() =>
    {
        using var s = typeof(ClaudeCliRefiner).Assembly.GetManifestResourceStream("AddonLab.Ai.Claude.refine_instructions.txt")
            ?? throw new InvalidOperationException("Refine instructions resource missing.");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    });

    [GeneratedRegex("\"%dp0%\\\\([^\"]+\\.exe)\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ShimExe();

    /// <summary>The text sent on stdin.</summary>
    public static string BuildInput(RefineRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string Label(string path)
        {
            var f = Path.GetFileName(path);
            return f.StartsWith("screen", StringComparison.OrdinalIgnoreCase) ? "screenshot ze hry, kde je povrch vidět"
                : f.StartsWith("hl2_", StringComparison.OrdinalIgnoreCase) ? "původní HL2 textura (rozvržení, které má nový obrázek zachovat)"
                : f.StartsWith("hra_", StringComparison.OrdinalIgnoreCase) ? "co hra na tom místě ukazuje teď"
                : "obrázek";
        }

        var images = string.Join("\n", request.Images.Select(i => $"- {i} – {Label(i)}"));
        var guidelines = request.Guidelines is null ? "" : $"- {request.Guidelines} – zásady pro povrchy (recepty, prompty, pasti)\n";
        return Instructions.Value.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("{material}", request.Material, StringComparison.Ordinal)
            .Replace("{role}", request.Role ?? "povrch", StringComparison.Ordinal)
            .Replace("{images}", images, StringComparison.Ordinal)
            .Replace("{guidelines}", guidelines, StringComparison.Ordinal)
            .Replace("{analysis}", request.Analysis, StringComparison.Ordinal)
            .Replace("{prompt}", request.CurrentPrompt, StringComparison.Ordinal)
            .Replace("{negative}", request.CurrentNegative, StringComparison.Ordinal);
    }

    public ProcessStartInfo StartInfo(RefineRequest request, string workDir)
    {
        ArgumentNullException.ThrowIfNull(request);
        var psi = new ProcessStartInfo(Resolve(cli))
        {
            WorkingDirectory = workDir,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-p", "--model", model, "--output-format", "json", "--json-schema", Schema, "--allowedTools", "Read", "--add-dir", request.TaskFolder })
        {
            psi.ArgumentList.Add(a);
        }

        if (request.Guidelines is { } g && Path.GetDirectoryName(g) is { } gd)
        {
            psi.ArgumentList.Add("--add-dir");
            psi.ArgumentList.Add(gd);
        }

        return psi;
    }

    public async Task<RefineAnswer> RefineAsync(RefineRequest request, CancellationToken cancellationToken)
    {
        var work = Path.Combine(Path.GetTempPath(), "addonlab_claude");
        Directory.CreateDirectory(work);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        var output = await (runner ?? RunAsync)(StartInfo(request, work), BuildInput(request), timeout.Token).ConfigureAwait(false);
        return Parse(output);
    }

    public static RefineAnswer Parse(ProcessOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(output.Stdout);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new ClaudeCliException($"exit {output.ExitCode}: {Tail(output.Stderr.Length > 0 ? output.Stderr : output.Stdout)}");
        }

        if (root is not JsonObject o || (bool?)o["is_error"] == true || o["structured_output"] is not JsonObject so)
        {
            throw new ClaudeCliException($"exit {output.ExitCode}: {Tail((string?)root?["result"] ?? output.Stdout)}");
        }

        return new RefineAnswer((string?)so["prompt"] ?? "", (string?)so["negativ"] ?? "", (string?)so["poznamka"] ?? "");
    }

    /// <summary>Finds the executable: a full path, or PATH with .exe; an npm <c>.cmd</c> shim → the exe it calls.</summary>
    public static string Resolve(string cli)
    {
        ArgumentException.ThrowIfNullOrEmpty(cli);
        if (Path.IsPathRooted(cli) && File.Exists(cli) && cli.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return cli;
        }

        var dirs = Path.IsPathRooted(cli)
            ? [Path.GetDirectoryName(cli)!]
            : (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var name = Path.GetFileNameWithoutExtension(cli);
        foreach (var d in dirs)
        {
            var exe = Path.Combine(d, name + ".exe");
            if (File.Exists(exe))
            {
                return exe;
            }

            var cmd = Path.Combine(d, name + ".cmd");
            if (File.Exists(cmd) && ShimExe().Match(File.ReadAllText(cmd)) is { Success: true } m)
            {
                var target = Path.Combine(d, m.Groups[1].Value);
                if (File.Exists(target))
                {
                    return target;
                }
            }
        }

        throw new ClaudeCliException($"Claude Code CLI not found: {cli}");
    }

    private static async Task<ProcessOutput> RunAsync(ProcessStartInfo start, string stdin, CancellationToken ct)
    {
        using var p = Process.Start(start) ?? throw new ClaudeCliException("Process did not start.");
        var stdout = p.StandardOutput.ReadToEndAsync(ct);
        var stderr = p.StandardError.ReadToEndAsync(ct);
        await p.StandardInput.WriteAsync(stdin.AsMemory(), ct).ConfigureAwait(false);
        p.StandardInput.Close();
        try
        {
            await p.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);
            throw;
        }

        return new ProcessOutput(p.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }

    private static string Tail(string s) => s.Length > 400 ? s[^400..] : s;
}
