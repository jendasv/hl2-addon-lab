using System.Diagnostics;
using System.Text;
using AddonLab.Ai.Agents;
using AddonLab.Ai.Prompts;
using AddonLab.Core.Preservation;
using AddonLab.Core.Prompts;
using AddonLab.Core.Tasks;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests.Ai;

public sealed class PromptRefinementTests : IDisposable
{
    private const string Material = "wood/woodfloor007a";
    private const string Stem = "woodfloor007a";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "addonlab_refine_" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 12, 11, 0, 0, TimeSpan.Zero));
    private readonly string _folder;

    public PromptRefinementTests()
    {
        _time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Central Europe Standard Time"));
        var src = Path.Combine(Parity.Corpus.AppRoot, "data", "povrchy", "wood_woodfloor007a");
        Assert.SkipUnless(File.Exists(Path.Combine(src, "prompt.txt")), $"Sample task missing: {src}");
        _folder = Path.Combine(_root, "povrchy", "wood_woodfloor007a");
        Directory.CreateDirectory(_folder);
        foreach (var f in new[] { "prompt.txt", $"ukol_{Stem}.json", $"hl2_{Stem}.png", "screen.jpg" })
        {
            if (File.Exists(Path.Combine(src, f)))
            {
                File.Copy(Path.Combine(src, f), Path.Combine(_folder, f));
            }
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class FakeRefiner : IPromptRefiner
    {
        public RefineRequest? Seen { get; private set; }

        public Task<RefineAnswer> RefineAsync(RefineRequest request, CancellationToken cancellationToken)
        {
            Seen = request;
            return Task.FromResult(new RefineAnswer("První odstavec.\n\nDruhý\nodstavec.", "lesk,\nstíny", "Zkráceno."));
        }
    }

    private PromptRefinement Refinement(IPromptRefiner refiner) =>
        new(refiner, new PreservingWriter(new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), _time)), _time);

    [Fact]
    public async Task Refine_stores_proposal_and_apply_replaces_only_the_prompt_block()
    {
        var promptPath = Path.Combine(_folder, "prompt.txt");
        var before = File.ReadAllBytes(promptPath);
        var refiner = new FakeRefiner();
        var r = Refinement(refiner);

        var proposal = await r.RefineAsync(_folder, Stem, null, "opus", CancellationToken.None);

        File.ReadAllBytes(promptPath).Should().Equal(before, "refine only proposes");
        refiner.Seen!.Material.Should().Be(Material);
        refiner.Seen.CurrentPrompt.Should().Contain("Fotorealistická bezešvá textura");
        refiner.Seen.CurrentNegative.Should().StartWith("široká prkna");
        refiner.Seen.Images.Select(Path.GetFileName).Should().Contain(["screen.jpg", $"hl2_{Stem}.png"]);
        ((string)proposal["blok"]!).Should().Be(
            "PROMPT (upřesněno Claudem 12. 11. podle screen.jpg, hl2_woodfloor007a.png)\r\n\r\nPrvní odstavec.\r\n\r\nDruhý odstavec.\r\n\r\nNegativně: lesk, stíny\r\n");

        r.Apply(_folder, Stem).Should().Be(ApplyOutcome.Applied);
        r.Apply(_folder, Stem).Should().Be(ApplyOutcome.AlreadyApplied);

        var oldFile = PromptFile.Parse(before);
        var newFile = PromptFile.Load(promptPath);
        newFile.HasBom.Should().Be(oldFile.HasBom);
        newFile.FindLayer(Material)!.PromptText.Should().Be((string)proposal["blok"]!);
        newFile.Blocks.Where(b => b.Kind != PromptBlockKind.Layer).Select(b => b.Text)
            .Should().Equal(oldFile.Blocks.Where(b => b.Kind != PromptBlockKind.Layer).Select(b => b.Text), "other blocks untouched");
        var task = TaskFile.Load(Path.Combine(_folder, $"ukol_{Stem}.json"));
        task.PromptHash.Should().Be(newFile.HashOf(Material));
        Directory.EnumerateFiles(Path.Combine(_root, "removed"), "prompt.txt", SearchOption.AllDirectories).Should().ContainSingle("old prompt.txt preserved");
    }

    [Fact]
    public async Task Apply_refuses_when_the_block_was_edited_after_the_proposal()
    {
        var promptPath = Path.Combine(_folder, "prompt.txt");
        var r = Refinement(new FakeRefiner());
        await r.RefineAsync(_folder, Stem, null, "opus", CancellationToken.None);
        var edited = File.ReadAllText(promptPath, Encoding.UTF8).Replace("Fotorealistická", "Ručně upravená", StringComparison.Ordinal);
        File.WriteAllText(promptPath, edited, new UTF8Encoding(true));
        var snapshot = File.ReadAllBytes(promptPath);

        r.Apply(_folder, Stem).Should().Be(ApplyOutcome.Conflict);

        File.ReadAllBytes(promptPath).Should().Equal(snapshot);
    }

    [Fact]
    public void Apply_without_proposal() => Refinement(new FakeRefiner()).Apply(_folder, Stem).Should().Be(ApplyOutcome.NoProposal);

    private static AgentProfile Profile(string exe) => new("claude", exe, "opus", []);

    [Fact]
    public async Task Claude_cli_arguments_input_and_parsing()
    {
        var req = PromptRefinement.Request(_folder, Stem, @"C:\addonlab\lessons\surfaces.md");
        ProcessStartInfo? seen = null;
        string? stdin = null;
        var exe = Path.Combine(_root, "bin", "claude.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllBytes(exe, []);
        var refiner = new AgentPromptRefiner(AgentProviders.Create(Profile(exe)), (psi, input, _) =>
        {
            (seen, stdin) = (psi, input);
            return Task.FromResult(new ProcessOutput(0,
                """{"type":"result","is_error":false,"result":"x","structured_output":{"prompt":"P","negativ":"N","poznamka":"Q"}}""", ""));
        });

        var answer = await refiner.RefineAsync(req, CancellationToken.None);

        answer.Should().Be(new RefineAnswer("P", "N", "Q"));
        seen!.FileName.Should().Be(exe);
        seen.ArgumentList.Should().ContainInOrder("-p", "--model", "opus", "--output-format", "json", "--json-schema", AgentPromptRefiner.Schema);
        seen.ArgumentList.Should().ContainInOrder("--allowedTools", "Read", "--add-dir", _folder);
        seen.WorkingDirectory.Should().NotStartWith(@"C:\addonlab", "no project CLAUDE.md");
        stdin.Should().Contain(Material).And.Contain("hl2_woodfloor007a.png").And.Contain("Fotorealistická").And.Contain("surfaces.md")
            .And.NotContain("{prompt}").And.NotContain("{scale}");
        // no near_area → estimated 128 units = 3,25 m per texture width
        req.Scale.Should().StartWith("3,25 × ").And.Contain("odhad");
        stdin.Should().Contain("Měřítko ve hře – jedno opakování textury pokrývá plochu: 3,25 × ");
    }

    [Fact]
    public void Scale_comes_from_the_maps_statistics_and_the_note_states_the_area()
    {
        var near = Path.Combine(_root, "near_area.json");
        File.WriteAllText(near, """{"wood/woodfloor007a": [100.0, 3, 256.0, 512], "concrete/wall": [1.0, 1, 128.0, 512]}""");

        var floor = PromptScale.Tile(near, Material, 512, 512);
        (floor.Estimated, PromptScale.SizeText(floor)).Should().Be((false, "6,5 × 6,5 m"));
        var wall = PromptScale.Tile(near, "concrete/wall", 512, 256);
        PromptScale.SizeText(wall).Should().Be("3,25 × 1,63 m");
        PromptScale.Tile(near, "other/x", 512, 512).Estimated.Should().BeTrue();
        PromptScale.Note(wall, perHalf: true).Should().StartWith("Měřítko: každá polovina zachycuje plochu povrchu asi 3,25 × 1,63 m")
            .And.Contain("ne detailní záběr zblízka");
        var note = PromptScale.Note(floor, perHalf: false);
        note.Should().StartWith("Měřítko: obrázek zachycuje plochu povrchu asi 6,5 × 6,5 m").And.Contain("bez rovných hran, obdélníků");
        // words that made Gemini draw a checkerboard (18 Nov) must not be in the note
        note.Should().NotContainAny("dlaždic", "mřížk", "mozaik");

        PromptScale.LayerTexture("x\r\nHL2 textura 512x256, využito 0,0–512,256, není bezešvá").Should().Be((512, 256, 0, 0, 512, 256));
        PromptScale.LayerTexture("bez řádku").Should().BeNull();
        PromptScale.FullySeamless("HL2 textura 512x512, využito 0,0–512,512, bezešvá, struktura svisla").Should().BeTrue();
        PromptScale.FullySeamless("HL2 textura 512x512, využito 0,0–512,512, bezešvá jen vodorovně (L/P), struktura bez smeru").Should().BeFalse();
        PromptScale.FullySeamless("HL2 textura 512x256, využito 0,0–512,256, není bezešvá, struktura vodorovna").Should().BeFalse();
        PromptScale.ForRefiner(floor, fullySeamless: false).Should().Contain("PEVNÉ ROZVRŽENÍ");
        // "bezešvá" by the analysis, but a window in the middle (plasterwall029c) → fixed layout; a floor stays a surface
        const string seamless = "HL2 textura 512x512, využito 0,0–512,512, bezešvá, struktura bez smeru";
        PromptScale.FixedLayout(seamless, "Uprostřed je jedno malé dřevěné okno se zeleným rámem, nahoře římsa.").Should().BeTrue();
        PromptScale.FixedLayout(seamless, "Starý beton bez spár, dlaždic, obrubníků a hran.").Should().BeFalse();
        PromptScale.FixedLayout("HL2 textura 512x512, využito 0,0–512,512, bezešvá jen vodorovně (L/P), struktura svisla", "omítka").Should().BeTrue();
        PromptScale.MentionsArea("Obrázek zachycuje výřez asi 2,4 × 2,4 m, takže").Should().BeTrue();
        PromptScale.MentionsArea("cihla 25 cm, poměr 2:1").Should().BeFalse();

        PromptRefinement.Request(_folder, Stem, null, near).Scale.Should().Be("6,5 × 6,5 m (změřeno z map)");
    }

    [Fact]
    public void Claude_cli_error_shim_resolution_and_unknown_provider()
    {
        var exe0 = Path.Combine(_root, "bin0", "claude.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe0)!);
        File.WriteAllBytes(exe0, []);
        var provider = AgentProviders.Create(Profile(exe0));
        var bad = () => provider.ParseHeadless(new ProcessOutput(1, """{"is_error":true,"result":"limit reached"}""", ""));
        bad.Should().Throw<AgentCliException>().WithMessage("*limit reached*");
        var garbage = () => provider.ParseHeadless(new ProcessOutput(1, "not json", "boom"));
        garbage.Should().Throw<AgentCliException>().WithMessage("*boom*");
        var unknown = () => AgentProviders.Create(new AgentProfile("other", "x", "m", []));
        unknown.Should().Throw<AgentCliException>().WithMessage("*claude*");

        var npm = Path.Combine(_root, "npm");
        var exe = Path.Combine(npm, "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllBytes(exe, []);
        File.WriteAllText(Path.Combine(npm, "claude.cmd"), "@ECHO off\r\n\"%dp0%\\node_modules\\@anthropic-ai\\claude-code\\bin\\claude.exe\"   %*\r\n");
        ClaudeCodeProvider.Resolve(Path.Combine(npm, "claude")).Should().Be(exe);

        var interactive = provider.Interactive(@"C:\w", [@"C:\t"]);
        interactive.RedirectStandardInput.Should().BeFalse("the user types into the session");
        interactive.ArgumentList.Should().Equal("--model", "opus", "--add-dir", @"C:\t");
    }

    [Fact]
    public void Workspace_instructions_are_written_once_and_preserved_on_change()
    {
        var exe = Path.Combine(_root, "bin1", "claude.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllBytes(exe, []);
        var writer = new PreservingWriter(new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), _time));
        var info = new AgentWorkspaceInfo(Path.Combine(_root, "out", "app_agent"), @"C:\x\al.exe", "cs", @"C:\t", @"C:\s", @"C:\c", @"C:\l\surfaces.md");

        AgentWorkspace.Ensure(info, AgentProviders.Create(Profile(exe)), writer).Should().Equal("CLAUDE.md", "AGENTS.md");
        var text = File.ReadAllText(Path.Combine(info.Directory, "CLAUDE.md"));
        text.Should().Contain(@"""C:\x\al.exe"" …").And.Contain("`cs`").And.Contain(@"C:\t").And.NotContain("{al}").And.Contain("\r\n");
        AgentWorkspace.Ensure(info, AgentProviders.Create(Profile(exe)), writer);
        Directory.Exists(Path.Combine(_root, "removed")).Should().BeFalse("unchanged content is not rewritten");
        AgentWorkspace.Ensure(info with { Language = "en" }, AgentProviders.Create(Profile(exe)), writer);
        Directory.EnumerateFiles(Path.Combine(_root, "removed"), "CLAUDE.md", SearchOption.AllDirectories).Should().ContainSingle();
    }
}
