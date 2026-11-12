using AddonLab.Core.Preservation;
using AddonLab.Host.Contract;
using AddonLab.Host.Settings;

namespace AddonLab.Host.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "addonlab_settings_" + Guid.NewGuid().ToString("N"));
    private readonly SettingsStore _store;

    public SettingsStoreTests()
    {
        Directory.CreateDirectory(_root);
        var preserve = new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), TimeProvider.System);
        _store = new SettingsStore(Path.Combine(_root, "out", "app_settings.json"), preserve);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Missing_file_gives_defaults_with_english()
    {
        var s = _store.Load();

        s.Language.Should().Be("en");
        s.Paths.AddonlabRoot.Should().Be(@"C:\addonlab");
        File.Exists(_store.Path).Should().BeFalse("loading must not create the file");
    }

    [Fact]
    public void Language_round_trips_and_raises_saved()
    {
        AppSettings? saved = null;
        _store.Saved += (_, s) => saved = s;

        _store.SetLanguage("cs").Should().BeTrue();

        _store.Load().Language.Should().Be("cs");
        saved!.Language.Should().Be("cs");
    }

    [Fact]
    public void Unsupported_language_is_rejected_without_writing()
    {
        _store.SetLanguage("xx").Should().BeFalse();
        File.Exists(_store.Path).Should().BeFalse();
    }

    [Fact]
    public void Invalid_stored_language_falls_back_to_english()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_store.Path)!);
        File.WriteAllText(_store.Path, """{ "language": "xx" }""");

        _store.Load().Language.Should().Be("en");
    }

    [Fact]
    public void Previous_version_is_preserved_not_overwritten()
    {
        _store.SetLanguage("cs");
        _store.SetLanguage("en");

        var backups = Directory.GetFiles(Path.Combine(_root, "removed", "prepsano"), "app_settings.json*", SearchOption.AllDirectories);
        backups.Should().ContainSingle();
        File.ReadAllText(backups[0]).Should().Contain("\"cs\"");
    }

    [Fact]
    public void Unknown_keys_survive_a_save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_store.Path)!);
        File.WriteAllText(_store.Path, """{ "language": "en", "future": { "a": 1 }, "paths": { "custom": "x" } }""");

        _store.SetLanguage("cs");

        var text = File.ReadAllText(_store.Path);
        text.Should().Contain("\"future\"").And.Contain("\"custom\"");
    }

    [Fact]
    public void Secrets_are_stored_encrypted()
    {
        var s = _store.Load();
        s.SetSecret("anthropic", "sk-test-123");
        _store.Save(s);

        File.ReadAllText(_store.Path).Should().NotContain("sk-test-123");
        _store.Load().GetSecret("anthropic").Should().Be("sk-test-123");
    }

    [Fact]
    public void Host_message_round_trip_matches_ui_contract()
    {
        var json = HostMessage.Create(MessageTypes.SettingsLanguage, new LanguagePayload("cs")).ToJson();
        json.Should().Be("""{"type":"settings.language","payload":{"language":"cs"}}""");

        var parsed = HostMessage.Parse("""{"type":"settings.setLanguage","payload":{"language":"en"}}""");
        parsed!.Type.Should().Be(MessageTypes.SettingsSetLanguage);
        parsed.PayloadAs<LanguagePayload>()!.Language.Should().Be("en");

        HostMessage.Parse("not json").Should().BeNull();
        HostMessage.Parse("""{"payload":1}""").Should().BeNull();
    }
}
