using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AddonLab.Ai.Agents;

/// <summary>
/// Claude Code CLI (default provider, ADR-15/17; the user's subscription, no API key). Headless:
/// <c>claude -p --model &lt;m&gt; --output-format json --json-schema &lt;schema&gt; --allowedTools Read --add-dir …</c>,
/// answer in <c>structured_output</c>. Interactive: <c>claude --model &lt;m&gt; --add-dir …</c> in the workspace.
/// </summary>
public sealed partial class ClaudeCodeProvider(AgentProfile profile) : IAgentProvider
{
    public const string ProviderId = "claude";

    [GeneratedRegex("\"%dp0%\\\\([^\"]+\\.exe)\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ShimExe();

    public string Id => ProviderId;

    public AgentProfile Profile => profile;

    public IReadOnlyList<string> InstructionFiles { get; } = ["CLAUDE.md"];

    public ProcessStartInfo Headless(AgentCall request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var psi = Start(request.WorkDir, redirect: true);
        Add(psi, "-p", "--model", profile.Model, "--output-format", "json", "--json-schema", request.JsonSchema, "--allowedTools", "Read");
        foreach (var d in request.ReadDirs)
        {
            Add(psi, "--add-dir", d);
        }

        Add(psi, [.. profile.ExtraArgs]);
        return psi;
    }

    public JsonObject ParseHeadless(ProcessOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(output.Stdout);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new AgentCliException($"exit {output.ExitCode}: {Tail(output.Stderr.Length > 0 ? output.Stderr : output.Stdout)}");
        }

        if (root is not JsonObject o || (bool?)o["is_error"] == true || o["structured_output"] is not JsonObject so)
        {
            throw new AgentCliException($"exit {output.ExitCode}: {Tail((string?)root?["result"] ?? output.Stdout)}");
        }

        return (JsonObject)so.DeepClone();
    }

    public ProcessStartInfo Interactive(string workDir, IReadOnlyList<string> dirs)
    {
        ArgumentNullException.ThrowIfNull(dirs);
        var psi = Start(workDir, redirect: false);
        Add(psi, "--model", profile.Model);
        foreach (var d in dirs)
        {
            Add(psi, "--add-dir", d);
        }

        Add(psi, [.. profile.ExtraArgs]);
        return psi;
    }

    private ProcessStartInfo Start(string workDir, bool redirect) => new(Resolve(profile.Executable))
    {
        WorkingDirectory = workDir,
        UseShellExecute = false,
        RedirectStandardInput = redirect,
        RedirectStandardOutput = redirect,
        RedirectStandardError = redirect,
        CreateNoWindow = redirect,
        StandardInputEncoding = redirect ? new UTF8Encoding(false) : null,
        StandardOutputEncoding = redirect ? Encoding.UTF8 : null,
        StandardErrorEncoding = redirect ? Encoding.UTF8 : null,
    };

    private static void Add(ProcessStartInfo psi, params string[] args)
    {
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }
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

        throw new AgentCliException($"Agent CLI not found: {cli}");
    }

    private static string Tail(string s) => s.Length > 400 ? s[^400..] : s;
}
