using AddonLab.Host.Settings;
using AddonLab.Host.Ui;
using FluentAssertions;

namespace AddonLab.Host.Tests;

public sealed class SettingsMethodsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("al_settings_ui_").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Apply_changes_only_editable_values_keeps_language_and_unknown_keys_and_protects_secrets()
    {
        var s = SettingsStore.LoadFile(WriteSettings("""{"version": 1, "language": "cs", "future": 5, "paths": {"python": "p.exe", "later": "x"}}"""));
        var v = SettingsMethods.View(s);
        var edited = v with
        {
            Paths = v.Paths with { Game = "  D:\\game  " },
            Ai = v.Ai with { Gpu = false, Agent = v.Ai.Agent with { Model = "sonnet", ExtraArgs = ["--a", " ", ""] } },
        };

        SettingsMethods.Apply(s, edited, new Dictionary<string, string?> { ["openai"] = " sk-test " });

        (s.Language, s.Paths.Game, s.Ai.Gpu, s.Ai.Agent.Model).Should().Be(("cs", @"D:\game", false, "sonnet"));
        s.Ai.Agent.ExtraArgs.Should().Equal("--a");
        s.Extra!.Keys.Should().Contain("future");
        s.Paths.Extra!.Keys.Should().Contain("later");
        s.Secrets["openai"].Should().NotContain("sk-test", "stored only DPAPI-protected");
        s.GetSecret("openai").Should().Be("sk-test");

        SettingsMethods.Apply(s, edited, new Dictionary<string, string?> { ["openai"] = null });
        s.GetSecret("openai").Should().Be("sk-test", "null = keep");
        SettingsMethods.Apply(s, edited, new Dictionary<string, string?> { ["openai"] = "" });
        s.Secrets.Should().NotContainKey("openai", "empty = remove");
    }

    [Fact]
    public void Unknown_model_or_secret_is_refused_and_missing_paths_are_reported()
    {
        var s = new AppSettings();
        var v = SettingsMethods.View(s);
        var badModel = () => SettingsMethods.Apply(s, v with { Ai = v.Ai with { UpscalerModel = "nope" } }, null);
        badModel.Should().Throw<RpcException>().Which.Code.Should().Be("badRequest");
        var badSecret = () => SettingsMethods.Apply(s, v, new Dictionary<string, string?> { ["github"] = "x" });
        badSecret.Should().Throw<RpcException>();

        var view = v with { Paths = v.Paths with { Game = Path.Combine(_root, "none"), Tasks = _root, Python = Path.Combine(_root, "py.exe") } };
        SettingsMethods.MissingPaths(view).Should().Contain(["paths.game", "paths.python"]).And.NotContain("paths.tasks");
    }

    private string WriteSettings(string json)
    {
        var p = Path.Combine(_root, "app_settings.json");
        File.WriteAllText(p, json);
        return p;
    }
}
