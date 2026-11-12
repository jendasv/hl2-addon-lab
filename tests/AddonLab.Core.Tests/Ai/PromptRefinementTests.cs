using System.Diagnostics;
using System.Text;
using AddonLab.Ai.Claude;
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

    [Fact]
    public async Task Claude_cli_arguments_input_and_parsing()
    {
        var req = PromptRefinement.Request(_folder, Stem, @"C:\addonlab\lessons\surfaces.md");
        ProcessStartInfo? seen = null;
        string? stdin = null;
        var exe = Path.Combine(_root, "bin", "claude.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllBytes(exe, []);
        var refiner = new ClaudeCliRefiner(exe, "opus", (psi, input, _) =>
        {
            (seen, stdin) = (psi, input);
            return Task.FromResult(new ProcessOutput(0,
                """{"type":"result","is_error":false,"result":"x","structured_output":{"prompt":"P","negativ":"N","poznamka":"Q"}}""", ""));
        });

        var answer = await refiner.RefineAsync(req, CancellationToken.None);

        answer.Should().Be(new RefineAnswer("P", "N", "Q"));
        seen!.FileName.Should().Be(exe);
        seen.ArgumentList.Should().ContainInOrder("-p", "--model", "opus", "--output-format", "json", "--json-schema", ClaudeCliRefiner.Schema);
        seen.ArgumentList.Should().ContainInOrder("--allowedTools", "Read", "--add-dir", _folder);
        seen.WorkingDirectory.Should().NotStartWith(@"C:\addonlab", "no project CLAUDE.md");
        stdin.Should().Contain(Material).And.Contain("hl2_woodfloor007a.png").And.Contain("Fotorealistická").And.Contain("surfaces.md")
            .And.NotContain("{prompt}");
    }

    [Fact]
    public void Claude_cli_error_and_shim_resolution()
    {
        var bad = () => ClaudeCliRefiner.Parse(new ProcessOutput(1, """{"is_error":true,"result":"limit reached"}""", ""));
        bad.Should().Throw<ClaudeCliException>().WithMessage("*limit reached*");
        var garbage = () => ClaudeCliRefiner.Parse(new ProcessOutput(1, "not json", "boom"));
        garbage.Should().Throw<ClaudeCliException>().WithMessage("*boom*");

        var npm = Path.Combine(_root, "npm");
        var exe = Path.Combine(npm, "node_modules", "@anthropic-ai", "claude-code", "bin", "claude.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllBytes(exe, []);
        File.WriteAllText(Path.Combine(npm, "claude.cmd"), "@ECHO off\r\n\"%dp0%\\node_modules\\@anthropic-ai\\claude-code\\bin\\claude.exe\"   %*\r\n");
        ClaudeCliRefiner.Resolve(Path.Combine(npm, "claude")).Should().Be(exe);
    }
}
