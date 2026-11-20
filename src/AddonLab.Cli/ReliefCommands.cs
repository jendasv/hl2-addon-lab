using System.CommandLine;
using System.Globalization;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.Relief;
using AddonLab.Core.Tasks;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary>
/// <c>al relief info &lt;material&gt;</c> and <c>al relief apply &lt;material&gt; [--map m]... [--none] [--gloss x] [--env e]
/// [--gloss-low a --gloss-high b] [--reflect r] [--ao on|off]</c> and <c>al relief list</c> – the „deployed material“ window and
/// the „Poly Haven materials“ list in the terminal (a material without an F7 task works too).
/// </summary>
internal static class ReliefCommands
{
    public static Command Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);
        static string F(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

        string? TaskOf(string mat) => TaskFile.Discover(services.GetRequiredService<InstallService>().Paths.TasksRoot)
            .FirstOrDefault(p => string.Equals(TaskFile.Load(p).Material, mat, StringComparison.OrdinalIgnoreCase));

        var material = new Argument<string>("material") { Description = T("cli.install.material") };
        var info = new Command("info", T("cli.relief.info.description")) { material };
        info.SetAction(async (parse, ct) =>
        {
            var mat = parse.GetValue(material)!;
            var task = TaskOf(mat);
            var i = task is null ? services.GetRequiredService<ReliefService>().InfoFor(mat, null, false, ct)
                : services.GetRequiredService<ReliefService>().Info(task, ct);
            if (!i.Supported)
            {
                Console.WriteLine(T("cli.relief.reason." + i.Reason, i.Material));
            }

            Console.WriteLine(T("cli.relief.head", i.Material, i.Asset ?? "-", i.Env, F(i.Tint), F(i.GlossLow), F(i.GlossHigh),
                i.GlossExplicit ? T("cli.relief.explicit") : string.Empty, i.Variant ?? "-", i.SampleMap ?? "-"));
            if (i.Deployed is { } dg)
            {
                Console.WriteLine(T("cli.relief.deployed", dg.MaskMean.ToString("0.000", CultureInfo.InvariantCulture), F(dg.Tint),
                    dg.Strength.ToString("0.000", CultureInfo.InvariantCulture), dg.Envmap ?? "-", i.State is { } st ? T("cli.relief.gloss." + st) : "-"));
            }

            Console.WriteLine(i.Mask is { } m
                ? T("cli.relief.mask", Math.Round(m.Cover * 100).ToString(CultureInfo.InvariantCulture), F(m.SmoothP5), F(m.SmoothP95),
                    F(m.Suggested.Low), F(m.Suggested.High), m.Dead ? T("cli.relief.maskDead") : string.Empty)
                : T("cli.relief.noMask"));
            foreach (var x in i.Maps)
            {
                var state = x.Native ? "native" : x.Built ? "built" : x.Selected ? "selected" : "none";
                Console.WriteLine(T("cli.relief.mapLine", x.Selected ? "x" : " ", x.Map, x.Faces,
                    T("cli.relief.state." + state) + (x.Sample ? T("cli.relief.state.sample") : string.Empty)));
            }

            return i.Supported ? 0 : 1;
        });

        var maps = new Option<string[]>("--map") { Description = T("cli.relief.map"), AllowMultipleArgumentsPerToken = true };
        var none = new Option<bool>("--none") { Description = T("cli.relief.none") };
        var gloss = new Option<double?>("--gloss") { CustomParser = CliNumber.Parse, Description = T("cli.polyhaven.gloss") };
        var env = new Option<string?>("--env") { Description = T("cli.relief.env") };
        var low = new Option<double?>("--gloss-low") { CustomParser = CliNumber.Parse, Description = T("cli.relief.glossLow") };
        var high = new Option<double?>("--gloss-high") { CustomParser = CliNumber.Parse, Description = T("cli.relief.glossHigh") };
        var strength = new Option<double?>("--strength") { CustomParser = CliNumber.Parse, Description = T("cli.relief.strength") };
        var reflect = new Option<string?>("--reflect") { Description = T("cli.relief.reflect") };
        reflect.AcceptOnlyFromAmong("uvnitr", "venku", "mapa");
        var ao = new Option<string?>("--ao") { Description = T("cli.relief.ao") };
        ao.AcceptOnlyFromAmong("on", "off");
        var apply = new Command("apply", T("cli.relief.apply.description")) { material, maps, none, gloss, env, low, high, strength, reflect, ao };
        apply.SetAction(async (parse, ct) =>
        {
            var mat = parse.GetValue(material)!;
            var task = TaskOf(mat);
            var relief = services.GetRequiredService<ReliefService>();
            var cur = task is null ? relief.InfoFor(mat, null, false, ct) : relief.Info(task, ct);
            if (!cur.Supported)
            {
                Console.WriteLine(T("cli.relief.reason." + cur.Reason, cur.Material));
                return 1;
            }

            var chosen = parse.GetValue(none) ? []
                : parse.GetValue(maps) is { Length: > 0 } m ? m.SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries)).ToList()
                : cur.Maps.Where(x => x.Selected).Select(x => x.Map).ToList();
            var rf = parse.GetValue(reflect);
            var req = new ReliefRequest(chosen, parse.GetValue(gloss) ?? cur.Tint, rf is "uvnitr" or "venku" ? rf : parse.GetValue(env) ?? cur.Env,
                parse.GetValue(low), parse.GetValue(high), parse.GetValue(strength), rf is null ? null : rf == "mapa",
                parse.GetValue(ao) is { } a ? a == "on" : null);
            var bus = services.GetRequiredService<IEventBus>();
            using var print = bus.Subscribe<AppEvent>(e => Console.WriteLine(EventText.Format(e, language)));
            var r = await relief.ApplyMaterialAsync(mat, task, req, ct);
            Console.WriteLine(T("cli.install.status." + r.Status.ToString().ToLowerInvariant(), r.Summary));
            return r.Status switch
            {
                InstallStatus.Deployed => 0,
                InstallStatus.WaitingForGame or InstallStatus.Locked => 3,
                _ => 1,
            };
        });

        var list = new Command("list", T("cli.relief.list.description"));
        list.SetAction((_, ct) =>
        {
            foreach (var r in services.GetRequiredService<ReliefService>().Survey(ct))
            {
                Console.WriteLine(T("cli.relief.listLine", r.Material.PadRight(34), r.Asset.PadRight(26),
                    r.Deployed.MaskMean.ToString("0.000", CultureInfo.InvariantCulture), F(r.Deployed.Tint),
                    r.Deployed.Strength.ToString("0.000", CultureInfo.InvariantCulture), (r.Deployed.LocalCubemap ? "env_cubemap" : T("cli.relief.reflectFixed")).PadRight(11),
                    T("cli.relief.gloss." + r.State), r.Area.ToString("0.0", CultureInfo.InvariantCulture).PadLeft(8), r.Maps));
            }

            return Task.FromResult(0);
        });

        return new Command("relief", T("cli.relief.description")) { info, apply, list };
    }
}
