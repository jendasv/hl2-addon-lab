using AddonLab.Host.Localization;

namespace AddonLab.Host.Tests;

public sealed class LocalizationTests
{
    public static TheoryData<string> OtherLanguages()
    {
        var data = new TheoryData<string>();
        foreach (var code in Languages.Supported.Where(c => c != Languages.Default))
        {
            data.Add(code);
        }

        return data;
    }

    [Fact]
    public void Default_is_english_and_czech_is_supported()
    {
        Languages.Default.Should().Be("en");
        Languages.Supported[0].Should().Be("en");
        Languages.Supported.Should().Contain("cs");
    }

    [Theory]
    [MemberData(nameof(OtherLanguages))]
    public void Every_language_has_the_same_keys_as_english(string code)
    {
        Text.Keys(code).Should().BeEquivalentTo(Text.Keys(Languages.Default));
    }

    [Fact]
    public void Texts_differ_by_language()
    {
        Text.Get("app.alreadyRunning", "en").Should().Be("AddonLab is already running.");
        Text.Get("app.alreadyRunning", "cs").Should().Be("AddonLab už běží.");
    }

    [Fact]
    public void Unknown_language_falls_back_to_english()
    {
        Text.Get("app.alreadyRunning", "xx").Should().Be("AddonLab is already running.");
    }

    [Fact]
    public void Formats_arguments()
    {
        Text.Get("cli.settings.language.current", "cs", "cs").Should().Be("Jazyk: cs");
    }

    [Fact]
    public void Missing_key_throws()
    {
        var act = () => Text.Get("no.such.key", "en");
        act.Should().Throw<KeyNotFoundException>();
    }
}
