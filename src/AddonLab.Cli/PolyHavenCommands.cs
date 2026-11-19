using System.CommandLine;
using System.Globalization;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.PolyHaven;
using AddonLab.Core.Tasks;
using AddonLab.Host.Localization;
using AddonLab.Host.Ui;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary>
/// <c>al polyhaven search &lt;material&gt; [--query]</c> and <c>al polyhaven apply &lt;material&gt; &lt;asset&gt; [--rotate] [--outside]</c>
/// (ADR-20) – the Poly Haven dialog in the terminal.
/// </summary>
internal static class PolyHavenCommands
{
    public static Command Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);

        string? TaskOf(string mat) => TaskFile.Discover(services.GetRequiredService<InstallService>().Paths.TasksRoot)
            .FirstOrDefault(p => TaskFile.Load(p).Material == mat);

        var material = new Argument<string>("material") { Description = T("cli.install.material") };
        var query = new Option<string?>("--query") { Description = T("cli.polyhaven.query") };
        var search = new Command("search", T("cli.polyhaven.search.description")) { material, query };
        search.SetAction(async (parse, ct) =>
        {
            var mat = parse.GetValue(material)!;
            if (TaskOf(mat) is not { } task)
            {
                await Console.Error.WriteLineAsync(T("error.task.notFound", mat));
                return 2;
            }

            var catalog = await PolyHavenMethods.LoadCatalogAsync(services, ct);
            var r = PolyHavenMethods.Search(services.GetRequiredService<PolyHavenInstall>(), catalog, task, parse.GetValue(query), 20);
            Console.WriteLine(T("cli.polyhaven.kind", r.Family, r.Floor, r.Profile, r.TileM.ToString("0.00", CultureInfo.InvariantCulture),
                r.TileEstimated, r.Supported, string.Join(", ", r.Conflicts), r.Current ?? "-"));
            Console.WriteLine(T("cli.polyhaven.glossInfo", r.Gloss.Current?.ToString("0.00", CultureInfo.InvariantCulture) ?? "-",
                r.Gloss.Default.ToString("0.00", CultureInfo.InvariantCulture), r.Gloss.Original?.ToString() ?? "?"));
            foreach (var a in r.Assets)
            {
                Console.WriteLine($"  {a.Id,-32} {a.SizeM.ToString("0.0", CultureInfo.InvariantCulture),5} m  {a.Page}");
            }

            return catalog is null ? 1 : 0;
        });

        var asset = new Argument<string>("asset") { Description = T("cli.polyhaven.asset") };
        var rotate = new Option<bool>("--rotate") { Description = T("cli.polyhaven.rotate") };
        var outside = new Option<bool>("--outside") { Description = T("cli.polyhaven.outside") };
        var tintOpt = new Option<double?>("--gloss") { CustomParser = CliNumber.Parse, Description = T("cli.polyhaven.gloss") };
        var apply = new Command("apply", T("cli.polyhaven.apply.description")) { material, asset, rotate, outside, tintOpt };
        apply.SetAction(async (parse, ct) =>
        {
            var mat = parse.GetValue(material)!;
            if (TaskOf(mat) is not { } task)
            {
                await Console.Error.WriteLineAsync(T("error.task.notFound", mat));
                return 2;
            }

            var catalog = await PolyHavenMethods.LoadCatalogAsync(services, ct);
            if (catalog?.Find(parse.GetValue(asset)!) is not { } a)
            {
                await Console.Error.WriteLineAsync(T("cli.polyhaven.noAsset", parse.GetValue(asset)));
                return 2;
            }

            var bus = services.GetRequiredService<IEventBus>();
            using var print = bus.Subscribe<AppEvent>(e => Console.WriteLine(EventText.Format(e, language)));
            var r = await services.GetRequiredService<PolyHavenInstall>().ApplyAsync(task, a, catalog, parse.GetValue(rotate),
                parse.GetValue(outside) ? "venku" : "uvnitr", parse.GetValue(tintOpt), ct);
            Console.WriteLine(T("cli.install.status." + r.Status.ToString().ToLowerInvariant(), r.Summary));
            return r.Status switch
            {
                InstallStatus.Deployed => 0,
                InstallStatus.WaitingForGame or InstallStatus.Locked => 3,
                _ => 1,
            };
        });

        var tintArg = new Argument<double>("gloss") { Description = T("cli.polyhaven.gloss") };
        var gloss = new Command("gloss", T("cli.polyhaven.gloss.description")) { material, tintArg };
        gloss.SetAction(async (parse, ct) =>
        {
            var mat = parse.GetValue(material)!;
            if (TaskOf(mat) is not { } task)
            {
                await Console.Error.WriteLineAsync(T("error.task.notFound", mat));
                return 2;
            }

            var bus = services.GetRequiredService<IEventBus>();
            using var print = bus.Subscribe<AppEvent>(e => Console.WriteLine(EventText.Format(e, language)));
            var r = await services.GetRequiredService<PolyHavenInstall>().SetGlossAsync(task, parse.GetValue(tintArg), ct);
            Console.WriteLine(T("cli.install.status." + r.Status.ToString().ToLowerInvariant(), r.Summary));
            return r.Status switch
            {
                InstallStatus.Deployed => 0,
                InstallStatus.WaitingForGame or InstallStatus.Locked => 3,
                _ => 1,
            };
        });

        var preview = new Command("preview", T("cli.polyhaven.preview.description")) { material };
        preview.SetAction(async (parse, ct) =>
        {
            var mat = parse.GetValue(material)!;
            if (TaskOf(mat) is not { } task)
            {
                await Console.Error.WriteLineAsync(T("error.task.notFound", mat));
                return 2;
            }

            var png = await PolyHavenMethods.RefreshPreviewAsync(services.GetRequiredService<PolyHavenInstall>(), task, services, ct);
            Console.WriteLine(png ?? T("cli.polyhaven.noPreview", mat));
            return png is null ? 1 : 0;
        });

        var revert = new Command("revert", T("cli.polyhaven.revert.description")) { material };
        revert.SetAction(async (parse, ct) =>
        {
            var mat = parse.GetValue(material)!;
            if (TaskOf(mat) is not { } task)
            {
                await Console.Error.WriteLineAsync(T("error.task.notFound", mat));
                return 2;
            }

            var bus = services.GetRequiredService<IEventBus>();
            using var print = bus.Subscribe<AppEvent>(e => Console.WriteLine(EventText.Format(e, language)));
            var r = await services.GetRequiredService<PolyHavenInstall>().RevertAsync(task, ct);
            await PolyHavenMethods.RefreshPreviewAsync(services.GetRequiredService<PolyHavenInstall>(), task, services, ct);
            Console.WriteLine(T("cli.install.status." + r.Status.ToString().ToLowerInvariant(), r.Summary));
            return r.Status switch
            {
                InstallStatus.Deployed => 0,
                InstallStatus.WaitingForGame or InstallStatus.Locked => 3,
                _ => 1,
            };
        });

        return new Command("polyhaven", T("cli.polyhaven.description")) { search, apply, gloss, preview, revert };
    }
}
