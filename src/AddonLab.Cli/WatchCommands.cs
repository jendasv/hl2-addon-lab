using System.CommandLine;
using AddonLab.Core.Events;
using AddonLab.Host;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary>
/// <c>al watch [--once] [--format text|legacy]</c> – the F7 watcher in the terminal (until Ctrl+C), only creates tasks
/// (ADR-12); <c>al watch status</c>. The GUI runs the same watcher with a start/stop switch (F7).
/// </summary>
internal static class WatchCommands
{
    public static Command Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);

        var once = new Option<bool>("--once") { Description = T("cli.watch.once") };
        var format = new Option<string>("--format") { Description = T("cli.option.format"), DefaultValueFactory = _ => "text" };
        var watch = new Command("watch", T("cli.watch.description")) { once, format };
        watch.SetAction(async (parse, ct) =>
        {
            var fmt = parse.GetValue(format);
            if (fmt is not ("text" or "legacy"))
            {
                await Console.Error.WriteLineAsync(T("error.formatUnknown", fmt));
                return 2;
            }

            var ctx = services.GetRequiredService<WatchContext>();
            using var claim = ctx.TryClaim(out var block);
            if (claim is null)
            {
                await Console.Error.WriteLineAsync(T("cli.watch.blocked." + block.ToString().ToLowerInvariant(), ctx.ClaimFile));
                return 3;
            }

            var bus = services.GetRequiredService<IEventBus>();
            using var print = bus.Subscribe<AppEvent>(e => Console.WriteLine(
                fmt == "legacy" ? LegacyEventText.Line(e) ?? e.Code : EventText.Format(e, language)));
            using var log = ctx.WriteLegacyLog();
            var watcher = ctx.Create();
            if (parse.GetValue(once))
            {
                var state = watcher.LoadState();
                watcher.Step(state);
                return 0;
            }

            await watcher.RunAsync(ct);
            return 0;
        });

        var status = new Command("status", T("cli.watch.status.description"));
        status.SetAction(_ =>
        {
            var ctx = services.GetRequiredService<WatchContext>();
            Console.WriteLine(T("cli.watch.status." + ctx.Status().ToString().ToLowerInvariant(), ctx.Paths.ConsoleLog, ctx.Paths.StateFile));
            return 0;
        });
        watch.Subcommands.Add(status);
        return watch;
    }
}
