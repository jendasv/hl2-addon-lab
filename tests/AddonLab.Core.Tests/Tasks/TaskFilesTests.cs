using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Core.Preservation;
using AddonLab.Core.Tasks;
using AddonLab.Core.Tests.Parity;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests.Tasks;

public sealed class TaskFilesTests : IDisposable
{
    private const string Crlf = "\r\n";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "addonlab_tasks_" + Guid.NewGuid().ToString("N"));

    public TaskFilesTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>All real task folders: corpus and the live data (read only).</summary>
    private static IEnumerable<string> SampleRoots() =>
        new[] { Corpus.PathOf("ukoly/povrchy"), Path.Combine(Corpus.AppRoot, "data", "povrchy") }.Where(Directory.Exists);

    public static TheoryData<string> PromptSamples() => Samples("prompt.txt");

    public static TheoryData<string> TaskSamples() => Samples("ukol*.json");

    private static TheoryData<string> Samples(string pattern)
    {
        var data = new TheoryData<string>();
        foreach (var f in SampleRoots().SelectMany(r => Directory.GetFiles(r, pattern, SearchOption.AllDirectories)).Order(StringComparer.Ordinal))
        {
            data.Add(Path.GetRelativePath(Corpus.AppRoot, f));
        }

        if (data.Count == 0)
        {
            data.Add("(no samples)");
        }

        return data;
    }

    private static byte[] Sample(string rel)
    {
        var p = Path.Combine(Corpus.AppRoot, rel);
        Assert.SkipUnless(File.Exists(p), "Sample missing: " + p);
        return File.ReadAllBytes(p);
    }

    [Theory]
    [Trait(Corpus.Category, Corpus.Parity)]
    [MemberData(nameof(PromptSamples))]
    public void Prompt_file_round_trips_byte_for_byte(string rel)
    {
        var raw = Sample(rel);
        var pf = PromptFile.Parse(raw);

        pf.ToBytes().Should().Equal(raw);
        pf.HasBom.Should().BeTrue();
        pf.Blocks[0].Kind.Should().Be(PromptBlockKind.Header);
        pf.Blocks.Where(b => b.Kind == PromptBlockKind.Layer).Should().NotBeEmpty()
            .And.OnlyContain(b => b.Material != null && b.Number != null && b.PromptText != null);
        if (rel.StartsWith("parity", StringComparison.Ordinal))
        {
            // Oracle output always has a footer; live files may be edited by hand (footer removed – still round-trips).
            pf.Blocks.Should().Contain(b => b.Kind == PromptBlockKind.Footer);
        }
    }

    [Theory]
    [Trait(Corpus.Category, Corpus.Parity)]
    [MemberData(nameof(TaskSamples))]
    public void Task_file_round_trips_byte_for_byte(string rel)
    {
        var raw = Sample(rel);
        var task = TaskFile.Parse(raw);

        task.ToBytes().Should().Equal(raw);
        task.Material.Should().NotBeNullOrEmpty();
        task.State.Kind.Should().NotBe(TaskStateKind.Unknown);
    }

    [Fact]
    public void Layers_and_next_sample_are_split_like_the_spec()
    {
        var pf = PromptFile.Parse(Encoding.UTF8.GetBytes(SampleText(withNextSample: true)));

        pf.Blocks.Select(b => b.Kind).Should().Equal(
            PromptBlockKind.Header, PromptBlockKind.Layer, PromptBlockKind.Layer, PromptBlockKind.Footer,
            PromptBlockKind.NextSample, PromptBlockKind.Layer, PromptBlockKind.Footer);
        pf.Blocks[1].Material.Should().Be("overlays/a");
        pf.Blocks[1].Role.Should().Be("PŘEKRYV (kreslí se přes podklad x/y)");
        pf.Blocks[4].Text.Should().StartWith(Crlf + PromptFile.SampleRule).And.Contain("DALŠÍ VZOREK");
        pf.Blocks[1].PromptText.Should().Be("PROMPT" + Crlf + Crlf + "text a" + Crlf + Crlf + "Negativně: neg a" + Crlf);
        pf.Blocks[1].ReserveRange.Should().NotBeNull();
        pf.Blocks[1].Text[pf.Blocks[1].ReserveRange!.Value].Should().StartWith("REZERVA").And.EndWith(Crlf + Crlf);

        // Repeated layer: the last occurrence wins.
        pf.FindLayer("nature/b")!.Number.Should().Be(3);
    }

    [Fact]
    public void Prompt_is_replaced_only_when_not_edited()
    {
        var pf = PromptFile.Parse(Encoding.UTF8.GetBytes(SampleText(withNextSample: false)));
        var hash = pf.HashOf("overlays/a")!;
        var replacement = "PROMPT (upřesněno Claudem)" + Crlf + Crlf + "nový" + Crlf + Crlf + "Negativně: n" + Crlf;

        pf.TryReplacePrompt("overlays/a", "0000", replacement).Should().BeFalse();
        pf.TryReplacePrompt("overlays/a", hash.Prompt, replacement).Should().BeTrue();

        pf.FindLayer("overlays/a")!.PromptText.Should().Be(replacement);
        pf.Text.Should().Be(SampleText(withNextSample: false).Replace(
            "PROMPT" + Crlf + Crlf + "text a" + Crlf + Crlf + "Negativně: neg a" + Crlf, replacement, StringComparison.Ordinal));
        pf.FindLayer("nature/b")!.Hash.Should().Be(PromptFile.Parse(Encoding.UTF8.GetBytes(SampleText(false))).FindLayer("nature/b")!.Hash);
        pf.TryReplaceLayer("overlays/a", hash.Layer, "x").Should().BeFalse("the layer changed with the prompt");
    }

    [Theory]
    [InlineData(Crlf)]
    [InlineData("")]
    public void Append_matches_the_oracle_join(string ending)
    {
        var old = SampleText(withNextSample: false).TrimEnd('\r', '\n') + ending;
        var pf = PromptFile.Parse([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(old)]);
        string[] add = ["", PromptFile.SampleRule, "DALŠÍ VZOREK 12. 11. 10:00: Pozice", PromptFile.LayerRule, "VRSTVA 3: c/d – povrch", PromptFile.LayerRule, ""];

        pf.AppendLines(add);

        // Oracle: "\n".join(old.rstrip("\n").split("\n") + add) + "\n", BOM, CRLF.
        var oracle = string.Join("\n", old.Replace(Crlf, "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n').Concat(add)) + "\n";
        pf.ToBytes().Should().Equal([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(oracle.Replace("\n", Crlf, StringComparison.Ordinal))]);
        pf.FindLayer("c/d")!.Number.Should().Be(3);
    }

    [Fact]
    public void Invalid_utf8_is_refused() =>
        FluentActions.Invoking(() => PromptFile.Parse([0xEF, 0xBB, 0xBF, 0xC3, 0x28])).Should().Throw<InvalidDataException>();

    [Theory]
    [InlineData("ceka na obrazek", TaskStateKind.WaitingForImage, null)]
    [InlineData("zdroj hotov, ceka na nasazeni", TaskStateKind.SourceReady, null)]
    [InlineData("CHYBA zpracovani (zpracovani_x.log)", TaskStateKind.ProcessingError, "zpracovani_x.log")]
    [InlineData("NASAZENO 12. 11. 10:05 (kontrola: hra vidi 5, lisi se 0)", TaskStateKind.Deployed, "kontrola: hra vidi 5, lisi se 0")]
    [InlineData("NASAZENO 12. 11. 10:05 (CHYBA vpk_build: boom)", TaskStateKind.DeployError, "CHYBA vpk_build: boom")]
    [InlineData("CHYBA nasazeni (vpk_build: boom)", TaskStateKind.DeployError, "vpk_build: boom")]
    [InlineData("ceka na zavreni hry", TaskStateKind.WaitingForGameExit, null)]
    [InlineData("neco noveho", TaskStateKind.Unknown, null)]
    public void States_parse(string text, TaskStateKind kind, string? detail)
    {
        var s = TaskState.Parse(text);
        s.Kind.Should().Be(kind);
        s.Detail.Should().Be(detail);
        s.Text.Should().Be(text);
    }

    [Fact]
    public void Task_keeps_unknown_keys_and_order_and_save_preserves_old_version()
    {
        var path = Path.Combine(_root, "app", "data", "povrchy", "x_y", "ukol_y.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var original = "{\n \"material\": \"x/y\",\n \"pos\": [\n  0,\n  1.5,\n  -0.0\n ],\n \"poznamka\": \"ruční – Claude\",\n \"stav\": \"ceka na obrazek\"\n}".Replace("\n", Crlf, StringComparison.Ordinal);
        File.WriteAllBytes(path, Encoding.UTF8.GetBytes(original));
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 10, 0, 0, TimeSpan.Zero));
        var writer = new PreservingWriter(new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), time));

        var task = TaskFile.Load(path);
        task.Save(path, writer).Written.Should().BeFalse("nothing changed");

        task.StateText = TaskState.SourceReadyText;
        task.Image = "y_01.png";
        task.PromptHash = new PromptHash("aa", "bb");
        var result = task.Save(path, writer);

        result.Written.Should().BeTrue();
        File.ReadAllBytes(result.PreservedTo!).Should().Equal(Encoding.UTF8.GetBytes(original));
        File.ReadAllText(path).Should().Be(
            "{\n \"material\": \"x/y\",\n \"pos\": [\n  0,\n  1.5,\n  -0.0\n ],\n \"poznamka\": \"ruční – Claude\",\n \"stav\": \"zdroj hotov, ceka na nasazeni\",\n \"obrazek\": \"y_01.png\",\n \"prompt_hash\": {\n  \"vrstva\": \"aa\",\n  \"prompt\": \"bb\"\n }\n}"
                .Replace("\n", Crlf, StringComparison.Ordinal));
        Directory.GetFiles(Path.GetDirectoryName(path)!).Should().ContainSingle("no temporary files are left");
    }

    [Fact]
    public void Discovery_orders_like_ntfs_and_sorted()
    {
        foreach (var (dir, file) in new[] { ("b_x", "ukol_z.json"), ("B_a", "ukol.json"), ("b_x", "ukol_a.json"), ("b_x", "jiny.json"), ("a", "ukol_.json") })
        {
            Directory.CreateDirectory(Path.Combine(_root, dir));
            File.WriteAllText(Path.Combine(_root, dir, file), "{}");
        }

        TaskFile.Discover(_root).Select(p => Path.GetRelativePath(_root, p).Replace('\\', '/')).Should().Equal(
            "B_a/ukol.json", "b_x/ukol_a.json", "b_x/ukol_z.json");
    }

    [Fact]
    public void Samples_are_appended()
    {
        var task = TaskFile.Parse("{\"material\": \"a\"}");
        task.AddSample(new JsonObject { ["datum"] = "x" });
        task.AddSample(new JsonObject { ["datum"] = "y" });
        task.Root["vzorky"]!.AsArray().Should().HaveCount(2);
    }

    private static string SampleText(bool withNextSample)
    {
        var eq = PromptFile.LayerRule;
        var l = new List<string>
        {
            "Vzorek: x/y – mapa m, 2 vrstvy", "Pozice: setpos 1 2 3", "Screenshot: C:\\d\\screen.jpg", "",
            eq, "VRSTVA 1: overlays/a – PŘEKRYV (kreslí se přes podklad x/y)", eq, "",
            "REZERVA (pravidlo: nejdřív addony – před generováním zkontrolovat):", "  addon 1: 2x2, LEPSI", "",
            "PROMPT", "", "text a", "", "Negativně: neg a", "", "Přilož do generátoru: a", "Zpracování: own_surface.py", "",
            eq, "VRSTVA 2: nature/b – povrch", eq, "", "PROMPT", "", "text b", "", "Negativně: neg b", "", "Ulož jako: b", "",
            PromptFile.FooterRule, "Zásahy paprsku (od nejbližšího): -", "Jiný povrch: python app\\legacy\\povrch.py ukol x",
        };
        if (withNextSample)
        {
            l.AddRange(["", PromptFile.SampleRule, "DALŠÍ VZOREK 12. 11. 10:00: Pozice: setpos 4 5 6",
                eq, "VRSTVA 3: nature/b – povrch", eq, "", "PROMPT", "", "text b2", "", "Negativně: n", "",
                PromptFile.FooterRule, "Zásahy paprsku (od nejbližšího): -"]);
        }

        return string.Join(Crlf, l) + Crlf;
    }
}
