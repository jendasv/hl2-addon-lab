using System.Text.Json.Nodes;
using AddonLab.Core.Preservation;
using AddonLab.Core.Py;
using AddonLab.Core.Surface;
using AddonLab.Imaging.Png;
using Microsoft.Extensions.Time.Testing;

namespace AddonLab.Core.Tests.Parity;

/// <summary>
/// Corpus <c>own\&lt;tex&gt;\</c> (spec own-surface.md): the whole own_surface run per recipe with the oracle's
/// <c>up2.png</c> injected instead of the upscaler (§5). VTF/VMT/memory byte-identical, work PNGs by pixels,
/// output text identical (paths normalized), scale_fix removals as in the corpus.
/// </summary>
[Trait(Corpus.Category, Corpus.Parity)]
public sealed class OwnSurfaceParityTests : IDisposable
{
    private const string OracleRoot = @"C:\addonlab\app\parity\overeni_a\own";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "addonlab_own_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        var path = Corpus.PathOf("own/prehled.json");
        if (File.Exists(path))
        {
            foreach (var n in JsonNode.Parse(File.ReadAllText(path))!.AsArray())
            {
                data.Add((string)n!["material"]!);
            }
        }
        else
        {
            data.Add("(corpus missing)");
        }

        return data;
    }

    private sealed class InjectedUpscaler(string up2) : IUpscaler
    {
        public bool Called { get; private set; }

        public Task UpscaleAsync(string input, string output, CancellationToken cancellationToken)
        {
            Called = true;
            File.Copy(up2, output, overwrite: true);
            return Task.CompletedTask;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task OwnSurface_matches_oracle(string material)
    {
        var expected = Corpus.Json("own/prehled.json").AsArray().First(n => (string)n!["material"]! == material)!;
        CorpusFingerprint.RequireFresh();
        var caseName = material.Replace("/", "__", StringComparison.Ordinal);
        var corpusRoot = Corpus.PathOf($"own/{caseName}/root");
        var name = material.Split('/')[^1];
        var workRel = Path.Combine("work", "own_" + name);

        // case root: input, live state files (the oracle copied them from C:\addonlab\out at generation)
        var root = Path.Combine(_dir, caseName, "root");
        var vstup = (string)expected["vstup"]!;
        var src = Path.Combine(root, vstup.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(src)!);
        File.Copy(Corpus.Require($"own/{caseName}/root/{vstup}"), src);
        Directory.CreateDirectory(Path.Combine(root, "out"));
        var liveScale = Path.Combine(Corpus.Lab, "out", "scale_fix.json");
        Corpus.Input(liveScale);
        File.Copy(liveScale, Path.Combine(root, "out", "scale_fix.json"));
        File.Copy(Path.Combine(Corpus.Lab, "out", "phase4_keep.txt"), Path.Combine(root, "out", "phase4_keep.txt"));

        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 12, 11, 0, 0, TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.FindSystemTimeZoneById("Central Europe Standard Time"));
        var custom = Path.Combine(root, "custom_src");
        var paths = OwnSurfacePaths.Oracle(root, custom);
        var up2 = Path.Combine(corpusRoot, workRel, "up2.png");
        var upscaler = new InjectedUpscaler(up2);
        var own = new OwnSurface(paths, AnalysisParityTests.Fs.Value.Base, File.Exists(up2) ? upscaler : null,
            new Preserve(new PreserveOptions(_dir, custom), time), time);

        var args = ((JsonArray)expected["volby"]!).Select(v => (string)v!).ToList();
        var result = await own.RunAsync(src, material, args, TestContext.Current.CancellationToken);

        // printed text
        var oracleText = File.ReadAllText(Corpus.Require($"own/{caseName}/vystup.txt"))
            .Replace(Path.Combine(OracleRoot, caseName, "root"), root, StringComparison.Ordinal);
        result.Log.Should().Be(oracleText, "vystup.txt");
        upscaler.Called.Should().Be((bool)expected["upscayl"]!, "upscale step");

        // custom_src outputs and memory: bytes
        foreach (var f in Directory.EnumerateFiles(Path.Combine(corpusRoot, "custom_src"), "*", SearchOption.AllDirectories)
                     .Append(Path.Combine(corpusRoot, "out", "own_surfaces.json")))
        {
            var rel = Path.GetRelativePath(corpusRoot, f);
            var mine = Path.Combine(root, rel);
            File.Exists(mine).Should().BeTrue(rel);
            Corpus.Sha256(File.ReadAllBytes(mine)).Should().Be(Corpus.Sha256(File.ReadAllBytes(f)), $"{rel} must be byte-identical");
        }

        Directory.EnumerateFiles(custom, "*", SearchOption.AllDirectories).Count()
            .Should().Be(Directory.EnumerateFiles(Path.Combine(corpusRoot, "custom_src"), "*", SearchOption.AllDirectories).Count(), "no extra outputs");

        // work images: pixels (zlib differs, spec imaging.md §5); up2.png is the injected input
        foreach (var f in Directory.EnumerateFiles(Path.Combine(corpusRoot, workRel), "*.png"))
        {
            if (Path.GetFileName(f) == "up2.png")
            {
                continue;
            }

            var mine = Path.Combine(root, workRel, Path.GetFileName(f));
            File.Exists(mine).Should().BeTrue(Path.GetFileName(f));
            var a = PngCodec.Decode(File.ReadAllBytes(mine));
            var e = PngCodec.Decode(File.ReadAllBytes(f));
            a.Rgb.RowsSha256().Should().Be(e.Rgb.RowsSha256(), Path.GetFileName(f));
            (a.Alpha is null ? null : Corpus.Sha256(a.Alpha)).Should().Be(e.Alpha is null ? null : Corpus.Sha256(e.Alpha), Path.GetFileName(f) + " alpha");
        }

        // scale_fix: removed materials as in the corpus (when the live file still has them)
        var before = Materials(liveScale);
        var after = Materials(paths.ScaleFix);
        var removed = before.Except(after).Order(StringComparer.Ordinal).ToList();
        var expRemoved = ((JsonArray)expected["scale_fix_odebrano"]!).Select(v => (string)v!).ToList();
        removed.Should().BeEquivalentTo(expRemoved.Where(before.Contains));

        // phase4_keep: both textures present afterwards
        var keep = File.ReadAllText(paths.Phase4Keep);
        keep.Should().Contain($"materials/{material}.vtf");
    }

    private static HashSet<string> Materials(string scaleFix) =>
        [.. PyJson.Parse(File.ReadAllText(scaleFix))!.AsArray().Select(x => (string)x!["material"]!)];
}
