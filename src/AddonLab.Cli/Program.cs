using System.CommandLine;
using AddonLab.Host;
using AddonLab.Host.Localization;
using AddonLab.Host.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary>Entry point of <c>al.exe</c>. Every app feature gets an <c>al …</c> command (CLAUDE.md work rules).</summary>
public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        using var services = HostServices.BuildAddonLab();
        var store = services.GetRequiredService<SettingsStore>();

        // Help texts are localized too, so the language must be known before the command tree is built.
        var language = LanguageFromArgs(args) ?? store.Load().Language;
        if (!Languages.IsSupported(language))
        {
            Console.Error.WriteLine(Text.Get("error.unsupportedLanguage", Languages.Default, language, string.Join(", ", Languages.Supported)));
            return 2;
        }

        // Built-in System.CommandLine texts (usage, --help, --version) follow the UI culture.
        System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(language);
        return BuildRoot(store, language, services).Parse(args).Invoke();
    }

    internal static RootCommand BuildRoot(SettingsStore store, string language, IServiceProvider services)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);

        var langOption = new Option<string>("--lang") { Description = T("cli.option.lang"), Recursive = true };

        var codeArgument = new Argument<string?>("code")
        {
            Description = T("cli.settings.language.argument"),
            Arity = ArgumentArity.ZeroOrOne,
        };
        var languageCommand = new Command("language", T("cli.settings.language.description")) { codeArgument };
        languageCommand.SetAction(parse =>
        {
            var code = parse.GetValue(codeArgument);
            if (code is null)
            {
                Console.WriteLine(T("cli.settings.language.current", store.Load().Language));
                return 0;
            }

            if (!store.SetLanguage(code))
            {
                Console.Error.WriteLine(T("error.unsupportedLanguage", code, string.Join(", ", Languages.Supported)));
                return 2;
            }

            Console.WriteLine(Text.Get("cli.settings.language.changed", code, code));
            return 0;
        });

        var settingsCommand = new Command("settings", T("cli.settings.description")) { languageCommand };
        settingsCommand.SetAction(_ =>
        {
            Console.WriteLine(T("cli.settings.path", store.Path));
            Console.WriteLine(T("cli.settings.language.current", store.Load().Language));
            return 0;
        });

        var root = new RootCommand(T("cli.description")) { langOption, settingsCommand, TaskCommands.Build(services, language), SurfaceCommands.Build(services, language), PromptCommands.Build(services, language), AgentCommands.Build(services, language) };
        root.Subcommands.Add(WatchCommands.Build(services, language));
        root.Subcommands.Add(InstallCommands.Build(services, language));
        root.Subcommands.Add(PolyHavenCommands.Build(services, language));
        root.Subcommands.Add(InstalledCommands.Build(services, language));
        root.Subcommands.Add(AddonCommands.Build(services, language));
        root.Subcommands.Add(ReliefCommands.Build(services, language));
        foreach (var c in DeployCommands.Build(services, language))
        {
            root.Subcommands.Add(c);
        }

        foreach (var c in ModelCommands.Build(services, language))
        {
            root.Subcommands.Add(c);
        }

        return root;
    }

    /// <summary>Reads <c>--lang=xx</c> or <c>--lang xx</c> from raw arguments.</summary>
    internal static string? LanguageFromArgs(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i].StartsWith("--lang=", StringComparison.Ordinal))
            {
                return args[i]["--lang=".Length..];
            }

            if (args[i] == "--lang" && i + 1 < args.Count)
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
