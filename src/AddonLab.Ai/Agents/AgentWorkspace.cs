using System.Text;
using AddonLab.Core.Preservation;

namespace AddonLab.Ai.Agents;

/// <summary>Values filled into the workspace instructions.</summary>
public sealed record AgentWorkspaceInfo(string Directory, string AlPath, string Language, string Tasks, string Surfaces, string Custom, string Lessons);

/// <summary>
/// Working directory of the app's agent console (ADR-17): <c>C:\addonlab\out\app_agent\</c> with generated instruction
/// files (CLAUDE.md, AGENTS.md – what the provider reads) describing the app commands and rules. Outside
/// <c>C:\addonlab\app</c>, so the development CLAUDE.md is not loaded; the project rules in <c>C:\addonlab\CLAUDE.md</c> are.
/// Files are rewritten through <see cref="PreservingWriter"/> only when the content changed.
/// </summary>
public static class AgentWorkspace
{
    private static readonly Lazy<string> Template = new(() =>
    {
        using var s = typeof(AgentWorkspace).Assembly.GetManifestResourceStream("AddonLab.Ai.Agents.agent_workspace.md")
            ?? throw new InvalidOperationException("Agent workspace template missing.");
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    });

    public static string Text(AgentWorkspaceInfo info, string file)
    {
        ArgumentNullException.ThrowIfNull(info);
        return Template.Value.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("{file}", Path.Combine(info.Directory, file), StringComparison.Ordinal)
            .Replace("{language}", info.Language, StringComparison.Ordinal)
            .Replace("{al}", info.AlPath, StringComparison.Ordinal)
            .Replace("{tasks}", info.Tasks, StringComparison.Ordinal)
            .Replace("{surfaces}", info.Surfaces, StringComparison.Ordinal)
            .Replace("{custom}", info.Custom, StringComparison.Ordinal)
            .Replace("{lessons}", info.Lessons, StringComparison.Ordinal)
            .Replace("\n", "\r\n", StringComparison.Ordinal);
    }

    /// <summary>Creates the folder and writes the instruction files (CLAUDE.md always + the provider's own names + AGENTS.md).</summary>
    public static IReadOnlyList<string> Ensure(AgentWorkspaceInfo info, IAgentProvider provider, PreservingWriter writer)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(writer);
        Directory.CreateDirectory(info.Directory);
        var files = provider.InstructionFiles.Append("AGENTS.md").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var f in files)
        {
            writer.Write(Path.Combine(info.Directory, f), new UTF8Encoding(false).GetBytes(Text(info, f)));
        }

        return files;
    }
}
