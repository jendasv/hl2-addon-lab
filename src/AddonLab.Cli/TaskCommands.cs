using System.CommandLine;
using AddonLab.Core.Events;
using AddonLab.Core.Preservation;
using AddonLab.Core.Tasks;
using AddonLab.Host;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary><c>al task list</c>, <c>al task create &lt;material&gt; [--map]</c> (F3).</summary>
internal static class TaskCommands
{
    public static Command Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);

        var list = new Command("list", T("cli.task.list.description"));
        list.SetAction(_ =>
        {
            var game = services.GetRequiredService<GameContext>();
            var root = game.TaskPaths.TasksRoot;
            var any = false;
            foreach (var p in TaskFile.Discover(root))
            {
                var t = TaskFile.Load(p);
                Console.WriteLine($"{t.Material,-40} {EventText.StateLabel(t.State, language),-40} {p}");
                any = true;
            }

            if (!any)
            {
                Console.WriteLine(T("cli.task.list.empty", root));
            }

            return 0;
        });

        var material = new Argument<string>("material") { Description = T("cli.task.create.material") };
        var map = new Option<string?>("--map") { Description = T("cli.task.create.map") };
        var format = new Option<string>("--format") { Description = T("cli.option.format"), DefaultValueFactory = _ => "text" };
        var create = new Command("create", T("cli.task.create.description")) { material, map, format };
        create.SetAction(parse =>
        {
            var fmt = parse.GetValue(format);
            if (fmt is not ("text" or "legacy"))
            {
                Console.Error.WriteLine(T("error.formatUnknown", fmt));
                return 2;
            }

            var bus = services.GetRequiredService<IEventBus>();
            using var sub = bus.Subscribe<AppEvent>(e => Console.WriteLine(
                fmt == "legacy" ? LegacyEventText.Line(e) ?? e.Code : EventText.Format(e, language)));
            var maker = services.GetRequiredService<GameContext>().CreateTaskMaker(
                services.GetRequiredService<Preserve>(), services.GetRequiredService<TimeProvider>(), bus);
            var folder = maker.Make(TaskRequest.Manual(parse.GetValue(material)!, parse.GetValue(map)));
            Console.WriteLine(T("cli.task.create.done", folder));
            return 0;
        });

        return new Command("task", T("cli.task.description")) { list, create };
    }
}
