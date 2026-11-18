using System.Text;
using AddonLab.Ai.Agents;
using AddonLab.Core.Prompts;

namespace AddonLab.Ai.Prompts;

/// <summary>
/// Prompt refinement through an agent CLI (ADR-15/17; default Claude Code): a headless call with the request on stdin
/// and the schema <c>{prompt, negativ, poznamka}</c>. Runs in a temp folder so no project instructions are loaded.
/// </summary>
public sealed class AgentPromptRefiner(IAgentProvider provider, ProcessRunner? runner = null) : IPromptRefiner
{
    public const string Schema =
        """{"type":"object","properties":{"prompt":{"type":"string"},"negativ":{"type":"string"},"poznamka":{"type":"string"}},"required":["prompt","negativ","poznamka"],"additionalProperties":false}""";

    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(10);

    private static readonly Lazy<string> Instructions = new(() =>
    {
        using var s = typeof(AgentPromptRefiner).Assembly.GetManifestResourceStream("AddonLab.Ai.Prompts.refine_instructions.txt")
            ?? throw new InvalidOperationException("Refine instructions resource missing.");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    });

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
            .Replace("{negative}", request.CurrentNegative, StringComparison.Ordinal)
            .Replace("{scale}", request.Scale ?? "neznámá – odhadni ji podle hl2 obrázku a screenshotu", StringComparison.Ordinal);
    }

    public static AgentCall Call(RefineRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var dirs = new List<string> { request.TaskFolder };
        if (request.Guidelines is { } g && Path.GetDirectoryName(g) is { } gd)
        {
            dirs.Add(gd);
        }

        return new AgentCall(BuildInput(request), Schema, dirs, Path.Combine(Path.GetTempPath(), "addonlab_agent"));
    }

    public async Task<RefineAnswer> RefineAsync(RefineRequest request, CancellationToken cancellationToken)
    {
        var so = await AgentProviders.RunAsync(provider, Call(request), runner, Timeout, cancellationToken).ConfigureAwait(false);
        return new RefineAnswer((string?)so["prompt"] ?? "", (string?)so["negativ"] ?? "", (string?)so["poznamka"] ?? "");
    }
}
