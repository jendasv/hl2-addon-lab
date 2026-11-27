using System.CommandLine;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.Tasks;
using AddonLab.Host.Localization;
using AddonLab.Host.Ui;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary>
/// <c>al installed list &lt;material&gt;</c> and <c>al installed reinstall &lt;material&gt; --addon &lt;folder&gt;</c> – the card
/// "Installed surfaces" of the layer detail in the terminal (images: <c>al install --image</c>, Poly Haven:
/// <c>al polyhaven apply</c>).
/// </summary>
internal static class InstalledCommands
{
    public static Command Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);

        var install = services.GetRequiredService<InstallService>();
        string? TaskOf(string mat) => TaskFile.Discover(install.Paths.TasksRoot)
            .Where(p => TaskFile.Load(p).Material == mat).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

        var material = new Argument<string>("material") { Description = T("cli.install.material") };
        var list = new Command("list", T("cli.installed.list.description")) { material };
        list.SetAction(async (parse, _) =>
        {
            var mat = parse.GetValue(material)!;
            if (TaskOf(mat) is not { } task)
            {
                await Console.Error.WriteLineAsync(T("error.task.notFound", mat));
                return 2;
            }

            var queries = new TaskQueries(install.Paths.TasksRoot, install.Paths.Surfaces, () => [], null,
                services.GetRequiredService<SurfaceSwitch>().Sources);
            var detail = queries.Detail(Path.GetFileName(Path.GetDirectoryName(task)!), mat, language);
            var tiles = detail?.Installed ?? [];
            if (tiles.Count == 0)
            {
                Console.WriteLine(T("cli.installed.none", mat));
                return 0;
            }

            foreach (var s in tiles)
            {
                Console.WriteLine(T("cli.installed.row", T("cli.installed.state." + s.State), T("cli.installed.kind." + s.Kind), s.Name, s.Date ?? "-"));
            }

            return 0;
        });

        var addon = new Option<string>("--addon") { Description = T("cli.installed.addon"), Required = true };
        var reinstall = new Command("reinstall", T("cli.installed.reinstall.description")) { material, addon };
        reinstall.SetAction(async (parse, ct) =>
        {
            var mat = parse.GetValue(material)!;
            if (TaskOf(mat) is not { } task)
            {
                await Console.Error.WriteLineAsync(T("error.task.notFound", mat));
                return 2;
            }

            var bus = services.GetRequiredService<IEventBus>();
            using var print = bus.Subscribe<AppEvent>(e => Console.WriteLine(EventText.Format(e, language)));
            var r = await services.GetRequiredService<SurfaceSwitch>().ReinstallAddonAsync(task, parse.GetValue(addon)!, ct);
            Console.WriteLine(T("cli.install.status." + r.Status.ToString().ToLowerInvariant(), r.Summary));
            return r.Status switch
            {
                InstallStatus.Deployed => 0,
                InstallStatus.WaitingForGame or InstallStatus.Locked => 3,
                _ => 1,
            };
        });

        return new Command("installed", T("cli.installed.description")) { list, reinstall };
    }
}
