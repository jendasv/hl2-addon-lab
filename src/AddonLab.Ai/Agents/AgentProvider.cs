using System.Diagnostics;
using System.Text.Json.Nodes;

namespace AddonLab.Ai.Agents;

/// <summary>Output of one process run.</summary>
public sealed record ProcessOutput(int ExitCode, string Stdout, string Stderr);

/// <summary>Runs a process with stdin text (replaceable in tests).</summary>
public delegate Task<ProcessOutput> ProcessRunner(ProcessStartInfo start, string stdin, CancellationToken cancellationToken);

/// <summary>A one-shot (headless) agent call: request on stdin, structured JSON answer, read-only access to folders.</summary>
public sealed record AgentCall(string Input, string JsonSchema, IReadOnlyList<string> ReadDirs, string WorkDir);

/// <summary>The agent CLI failed (not found, error result, no structured output).</summary>
public sealed class AgentCliException(string message) : Exception(message);

/// <summary>Settings of the agent CLI (ADR-17): provider id, executable, model, extra arguments.</summary>
public sealed record AgentProfile(string Provider, string Executable, string Model, IReadOnlyList<string> ExtraArgs);

/// <summary>
/// One AI CLI (ADR-17). The app uses agents only where judgement over images/text is needed (ADR-18); everything
/// else is a programmed feature. Adding another CLI = another implementation registered in <see cref="AgentProviders"/>.
/// </summary>
public interface IAgentProvider
{
    string Id { get; }

    AgentProfile Profile { get; }

    /// <summary>Process for a headless call (request on stdin).</summary>
    ProcessStartInfo Headless(AgentCall request);

    /// <summary>The structured answer of a headless call.</summary>
    JsonObject ParseHeadless(ProcessOutput output);

    /// <summary>Process for an interactive session (the app console / <c>al agent</c>) in <paramref name="workDir"/>.</summary>
    ProcessStartInfo Interactive(string workDir, IReadOnlyList<string> dirs);

    /// <summary>Instruction file names the CLI reads from the working directory (e.g. CLAUDE.md).</summary>
    IReadOnlyList<string> InstructionFiles { get; }
}

public static class AgentProviders
{
    public const string Default = "claude";

    public static IReadOnlyList<string> Supported { get; } = [ClaudeCodeProvider.ProviderId];

    public static IAgentProvider Create(AgentProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.Provider switch
        {
            ClaudeCodeProvider.ProviderId => new ClaudeCodeProvider(profile),
            _ => throw new AgentCliException($"Unknown agent provider '{profile.Provider}' (supported: {string.Join(", ", Supported)})."),
        };
    }

    /// <summary>Runs a headless call and returns the structured answer.</summary>
    public static async Task<JsonObject> RunAsync(IAgentProvider provider, AgentCall call, ProcessRunner? runner, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(call);
        Directory.CreateDirectory(call.WorkDir);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        var output = await (runner ?? RunProcessAsync)(provider.Headless(call), call.Input, cts.Token).ConfigureAwait(false);
        return provider.ParseHeadless(output);
    }

    public static async Task<ProcessOutput> RunProcessAsync(ProcessStartInfo start, string stdin, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(start);
        using var p = Process.Start(start) ?? throw new AgentCliException("Process did not start.");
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
}
