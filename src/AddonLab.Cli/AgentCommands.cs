using System.CommandLine;
using System.Diagnostics;
using AddonLab.Ai.Agents;
using AddonLab.Core.Preservation;
using AddonLab.Host;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary>
/// <c>al agent [--prepare]</c> (ADR-17): the app's agent console in the terminal – prepares the workspace
/// <c>out\app_agent</c> (instruction files) and starts the interactive agent CLI there. The GUI console (F7) runs the
/// same process in a pseudo console.
/// </summary>
internal static class AgentCommands
{
    public static Command Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);

        var prepare = new Option<bool>("--prepare") { Description = T("cli.agent.prepare") };
        var agent = new Command("agent", T("cli.agent.description")) { prepare };
        agent.SetAction(async (parse, ct) =>
        {
            var ai = services.GetRequiredService<AiContext>();
            try
            {
                var provider = ai.Agent;
                var info = ai.Workspace(Environment.ProcessPath ?? "al", language);
                var files = AgentWorkspace.Ensure(info, provider, new PreservingWriter(services.GetRequiredService<Preserve>()));
                Console.WriteLine(T("cli.agent.workspace", info.Directory, string.Join(", ", files)));
                if (parse.GetValue(prepare))
                {
                    return 0;
                }

                var psi = provider.Interactive(info.Directory, [info.Tasks, info.Surfaces]);
                Console.WriteLine(T("cli.agent.starting", $"{provider.Id}/{provider.Profile.Model}"));
                using var p = Process.Start(psi) ?? throw new AgentCliException("Process did not start.");
                await p.WaitForExitAsync(ct);
                return p.ExitCode;
            }
            catch (AgentCliException ex)
            {
                await Console.Error.WriteLineAsync(T("error.agent", ex.Message));
                return 1;
            }
        });
        return agent;
    }
}
