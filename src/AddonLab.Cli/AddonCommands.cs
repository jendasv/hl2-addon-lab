using System.CommandLine;
using System.Globalization;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.Reserve;
using AddonLab.Core.Tasks;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary>
/// <c>al addons candidates &lt;material&gt;</c> and <c>al addons install &lt;material&gt; --id &lt;workshop id&gt;</c> – the dialog
/// "Install from addon" of the layer detail in the terminal.
/// </summary>
internal static class AddonCommands
{
    public static Command Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);

        var install = services.GetRequiredService<InstallService>();
        string? TaskOf(string mat) => TaskFile.Discover(install.Paths.TasksRoot)
            .Where(p => TaskFile.Load(p).Material == mat).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

        var material = new Argument<string>("material") { Description = T("cli.install.material") };
        var list = new Command("candidates", T("cli.addons.candidates.description")) { material };
        list.SetAction(async (parse, _) =>
        {
            var mat = parse.GetValue(material)!;
            if (TaskOf(mat) is not { } task)
            {
                await Console.Error.WriteLineAsync(T("error.task.notFound", mat));
                return 2;
            }

            var items = services.GetRequiredService<AddonCandidates>().List(task);
            if (items.Count == 0)
            {
                Console.WriteLine(T("cli.addons.none", mat));
                return 0;
            }

            foreach (var c in items)
            {
                var flags = new List<string>();
                if (c.Deployed)
                {
                    flags.Add(T("cli.addons.deployed"));
                }

                if (!c.Complete)
                {
                    flags.Add(T("cli.addons.incomplete", string.Join(", ", c.Missing)));
                }

                Console.WriteLine(T("cli.addons.row", c.Id, c.Title ?? "-", $"{c.W}x{c.H}",
                    c.Corr?.ToString("0.00", CultureInfo.InvariantCulture) ?? "-", EventText.VerdictLabel(c.Verdict, language), string.Join("; ", flags)));
            }

            return 0;
        });

        var id = new Option<string>("--id") { Description = T("cli.addons.id"), Required = true };
        var run = new Command("install", T("cli.addons.install.description")) { material, id };
        run.SetAction(async (parse, ct) =>
        {
            var mat = parse.GetValue(material)!;
            if (TaskOf(mat) is not { } task)
            {
                await Console.Error.WriteLineAsync(T("error.task.notFound", mat));
                return 2;
            }

            var bus = services.GetRequiredService<IEventBus>();
            using var print = bus.Subscribe<AppEvent>(e => Console.WriteLine(EventText.Format(e, language)));
            var r = await services.GetRequiredService<SurfaceSwitch>().InstallFromWorkshopAsync(task, services.GetRequiredService<AddonCandidates>(),
                parse.GetValue(id)!, ct);
            Console.WriteLine(T("cli.install.status." + r.Status.ToString().ToLowerInvariant(), r.Summary));
            return r.Status switch
            {
                InstallStatus.Deployed => 0,
                InstallStatus.WaitingForGame or InstallStatus.Locked => 3,
                _ => 1,
            };
        });

        return new Command("addons", T("cli.addons.description")) { list, run };
    }
}
