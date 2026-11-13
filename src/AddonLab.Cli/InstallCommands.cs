using System.CommandLine;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.Tasks;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary>
/// <c>al install &lt;material&gt; [--image png] [--process-only] [--upscaler id]</c> and <c>al install list</c> (F6, PLAN §6.2):
/// the "Install" button in the terminal – lock → check_all pred → processing → preview → deploy (game closed).
/// </summary>
internal static class InstallCommands
{
    public static Command Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);

        var material = new Argument<string>("material") { Description = T("cli.install.material") };
        var image = new Option<string?>("--image") { Description = T("cli.install.image") };
        var processOnly = new Option<bool>("--process-only") { Description = T("cli.install.processOnly") };
        var upscaler = new Option<string?>("--upscaler") { Description = T("cli.surface.build.upscaler") };
        var install = new Command("install", T("cli.install.description")) { material, image, processOnly, upscaler };
        install.SetAction(async (parse, ct) =>
        {
            var svc = services.GetRequiredService<InstallService>();
            var mat = parse.GetValue(material)!;
            var task = TaskFile.Discover(svc.Paths.TasksRoot).FirstOrDefault(p => TaskFile.Load(p).Material == mat);
            if (task is null)
            {
                await Console.Error.WriteLineAsync(T("error.task.notFound", mat));
                return 2;
            }

            // a bare file name means surfaces\<name> (as the prompt's "Ulož jako" line names it)
            var png = parse.GetValue(image) is { } i
                ? (Path.GetFileName(i) == i && !File.Exists(i) ? Path.Combine(svc.Paths.Surfaces, i) : Path.GetFullPath(i))
                : svc.Scan().Where(c => c.TaskPath == task).Select(c => c.Image).Order(StringComparer.Ordinal).LastOrDefault();
            if (png is null || !File.Exists(png))
            {
                await Console.Error.WriteLineAsync(T("error.install.noImage", mat, svc.Paths.Surfaces));
                return 2;
            }

            var bus = services.GetRequiredService<IEventBus>();
            using var print = bus.Subscribe<AppEvent>(e => Console.WriteLine(EventText.Format(e, language)));
            var r = await svc.InstallAsync(task, png, parse.GetValue(processOnly), parse.GetValue(upscaler), ct);
            if (r.Preview is { } preview)
            {
                Console.WriteLine(T("cli.install.preview", preview));
            }

            Console.WriteLine(T("cli.install.status." + r.Status.ToString().ToLowerInvariant(), r.Summary));
            return r.Status switch
            {
                InstallStatus.Deployed or InstallStatus.Processed => 0,
                InstallStatus.WaitingForGame or InstallStatus.Locked => 3,
                _ => 1,
            };
        });

        var list = new Command("list", T("cli.install.list.description"));
        list.SetAction(_ =>
        {
            var svc = services.GetRequiredService<InstallService>();
            var found = svc.Scan();
            Console.WriteLine(T("cli.install.list.images", found.Count));
            foreach (var c in found)
            {
                Console.WriteLine($"  {c.Material}  {c.Image}");
            }

            var pending = svc.Pending();
            Console.WriteLine(T("cli.install.list.pending", pending.Count));
            foreach (var p in pending)
            {
                Console.WriteLine($"  {TaskFile.Load(p).Material}  {p}");
            }

            return 0;
        });
        install.Subcommands.Add(list);
        return install;
    }
}
