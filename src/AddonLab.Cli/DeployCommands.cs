using System.CommandLine;
using System.Globalization;
using AddonLab.Core.Deploy;
using AddonLab.Core.Install;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary>
/// <c>al deploy [materials…] [--full-scale] [--dry]</c>, <c>al deploy unlock [--yes]</c>, <c>al check pred|po</c>
/// (F6, spec deploy.md §4): the Python pipeline under the deploy lock, game closed only.
/// </summary>
internal static class DeployCommands
{
    public const string Holder = "app";

    public static Command[] Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);
        static string Sec(TimeSpan t) => t.TotalSeconds.ToString("0", CultureInfo.InvariantCulture);

        string LockText(DeployService d) => d.Lock.Read() is { } info
            ? T(d.Lock.IsAlive(info) ? "cli.deploy.lock.held" : "cli.deploy.lock.dead", info.Holder, info.Since, info.Material ?? "-", info.Pid)
            : T("cli.deploy.lock.free");

        var materials = new Argument<string[]>("materials") { Description = T("cli.deploy.materials"), Arity = ArgumentArity.ZeroOrMore };
        var fullScale = new Option<bool>("--full-scale") { Description = T("cli.deploy.fullScale") };
        var dry = new Option<bool>("--dry") { Description = T("cli.deploy.dry") };
        var pending = new Option<bool>("--pending") { Description = T("cli.deploy.pending") };
        var deploy = new Command("deploy", T("cli.deploy.description")) { materials, fullScale, dry, pending };
        deploy.SetAction(async (parse, ct) =>
        {
            var d = services.GetRequiredService<DeployService>();
            var mats = parse.GetValue(materials) ?? [];
            var full = parse.GetValue(fullScale);
            Console.WriteLine(T("cli.deploy.state", T(d.Game.IsRunning() ? "cli.deploy.game.running" : "cli.deploy.game.closed"), LockText(d)));
            if (parse.GetValue(dry))
            {
                Console.WriteLine(T("cli.deploy.steps", string.Join(" → ",
                    "mask_audit.py", full ? "scale_fix_update.py" : "make_fixes.py", "check_all.py po", "vpk_build.py nasad --ok", "console.log → measure")));
                return 0;
            }

            d.Pipeline.StepDone += r => Console.WriteLine(T("cli.deploy.step", r.Script, Sec(r.Duration), r.ExitCode, r.Last));
            var outcome = parse.GetValue(pending)
                ? await services.GetRequiredService<InstallService>().DeployPendingAsync(ct)
                : await d.DeployAsync(Holder, mats, full, ct);
            if (outcome.Ok)
            {
                Console.WriteLine(T("cli.deploy.done", outcome.Summary));
                if (outcome.ArchivedLog is { } a)
                {
                    Console.WriteLine(T("cli.deploy.archived", a));
                }

                return 0;
            }

            if (outcome.Status == DeployStatus.StepFailed && outcome.Steps.Count > 0)
            {
                await Console.Error.WriteLineAsync(outcome.Steps[^1].Stdout + outcome.Steps[^1].Stderr);
            }

            await Console.Error.WriteLineAsync(T("error.deploy." + outcome.Status.ToString().ToLowerInvariant(), outcome.Summary));
            return outcome.Status is DeployStatus.GameRunning or DeployStatus.Locked ? 3 : 1;
        });

        var yes = new Option<bool>("--yes") { Description = T("cli.deploy.unlock.yes") };
        var unlock = new Command("unlock", T("cli.deploy.unlock.description")) { yes };
        unlock.SetAction(parse =>
        {
            var d = services.GetRequiredService<DeployService>();
            if (d.Lock.Read() is not { } info)
            {
                Console.WriteLine(T("cli.deploy.lock.free"));
                return 0;
            }

            Console.WriteLine(LockText(d));
            if (d.Lock.IsAlive(info))
            {
                Console.Error.WriteLine(T("cli.deploy.unlock.alive"));
                return 3;
            }

            if (!parse.GetValue(yes))
            {
                Console.WriteLine(T("cli.deploy.unlock.confirm"));
                return 3;
            }

            if (!d.Lock.Unlock(out _, out var to))
            {
                Console.Error.WriteLine(T("cli.deploy.unlock.alive"));
                return 3;
            }

            Console.WriteLine(T("cli.deploy.unlock.done", to));
            return 0;
        });
        deploy.Subcommands.Add(unlock);

        var phase = new Argument<string>("phase") { Description = T("cli.check.phase") };
        phase.AcceptOnlyFromAmong("pred", "po");
        var check = new Command("check", T("cli.check.description")) { phase };
        check.SetAction(async (parse, ct) =>
        {
            var d = services.GetRequiredService<DeployService>();
            var r = await d.Pipeline.RunAsync("check_all.py", [parse.GetValue(phase)!], null, ct);
            Console.Write(r.Stdout);
            Console.Error.Write(r.Stderr);
            return r.ExitCode;
        });

        return [deploy, check];
    }
}
