using System.CommandLine;
using System.Text.Json.Nodes;
using AddonLab.Ai.Agents;
using AddonLab.Core.Preservation;
using AddonLab.Core.Prompts;
using AddonLab.Core.Py;
using AddonLab.Core.Tasks;
using AddonLab.Host;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary><c>al prompt refine|show|apply &lt;material&gt;</c> (F5, PLAN §7.4) – refinement through the Claude Code CLI, manual trigger.</summary>
internal static class PromptCommands
{
    public static Command Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);

        (string Folder, string Stem)? Find(string material)
        {
            var root = services.GetRequiredService<GameContext>().TaskPaths.TasksRoot;
            (string, string)? found = null;
            foreach (var p in TaskFile.Discover(root))
            {
                var t = TaskFile.Load(p);
                if (t.Material == material)
                {
                    var name = Path.GetFileNameWithoutExtension(p);
                    var stem = (string?)t.Root["soubor"] ?? (name.StartsWith("ukol_", StringComparison.Ordinal) ? name[5..] : TaskMaker.StemOf(material));
                    found = (Path.GetDirectoryName(p)!, stem);
                }
            }

            if (found is null)
            {
                Console.Error.WriteLine(T("error.task.notFound", material, root));
            }

            return found;
        }

        PromptRefinement Refinement() => services.GetRequiredService<AiContext>().CreateRefinement(
            new PreservingWriter(services.GetRequiredService<Preserve>()), services.GetRequiredService<TimeProvider>());

        void Show(JsonObject proposal)
        {
            Console.WriteLine((string?)proposal["blok"]);
            Console.WriteLine(T("cli.prompt.note", (string?)proposal["poznamka"]));
        }

        var material = new Argument<string>("material") { Description = T("cli.prompt.material") };

        var refine = new Command("refine", T("cli.prompt.refine.description")) { material };
        refine.SetAction(async (parse, ct) =>
        {
            var mat = parse.GetValue(material)!;
            if (Find(mat) is not var (folder, stem))
            {
                return 2;
            }

            var ai = services.GetRequiredService<AiContext>();
            Console.WriteLine(T("cli.prompt.refine.running", mat, $"{ai.Settings.Agent.Provider}/{ai.Settings.Agent.Model}"));
            try
            {
                var proposal = await Refinement().RefineAsync(folder, stem, ai.Guidelines, $"{ai.Settings.Agent.Provider}/{ai.Settings.Agent.Model}", ct);
                Show(proposal);
                Console.WriteLine(T("cli.prompt.refine.done", PromptRefinement.ProposalPath(folder, stem), mat));
                return 0;
            }
            catch (AgentCliException ex)
            {
                await Console.Error.WriteLineAsync(T("error.prompt.refine", ex.Message));
                return 1;
            }
        });

        var show = new Command("show", T("cli.prompt.show.description")) { material };
        show.SetAction(parse =>
        {
            var mat = parse.GetValue(material)!;
            if (Find(mat) is not var (folder, stem))
            {
                return 2;
            }

            var path = PromptRefinement.ProposalPath(folder, stem);
            if (!File.Exists(path))
            {
                Console.Error.WriteLine(T("cli.prompt.apply.noProposal", mat));
                return 1;
            }

            Show((JsonObject)PyJson.Parse(File.ReadAllText(path))!);
            return 0;
        });

        var apply = new Command("apply", T("cli.prompt.apply.description")) { material };
        apply.SetAction(parse =>
        {
            var mat = parse.GetValue(material)!;
            if (Find(mat) is not var (folder, stem))
            {
                return 2;
            }

            var outcome = Refinement().Apply(folder, stem);
            var prompt = Path.Combine(folder, "prompt.txt");
            switch (outcome)
            {
                case ApplyOutcome.Applied:
                    Console.WriteLine(T("cli.prompt.apply.applied", prompt));
                    return 0;
                case ApplyOutcome.AlreadyApplied:
                    Console.WriteLine(T("cli.prompt.apply.already", prompt));
                    return 0;
                case ApplyOutcome.Conflict:
                    Console.Error.WriteLine(T("cli.prompt.apply.conflict", mat, PromptRefinement.ProposalPath(folder, stem)));
                    return 1;
                case ApplyOutcome.NoLayer:
                    Console.Error.WriteLine(T("cli.prompt.apply.noLayer", mat));
                    return 1;
                default:
                    Console.Error.WriteLine(T("cli.prompt.apply.noProposal", mat));
                    return 1;
            }
        });

        return new Command("prompt", T("cli.prompt.description")) { refine, show, apply };
    }
}
