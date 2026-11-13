using AddonLab.Ai.Upscaling;
using AddonLab.Imaging.Png;
using FluentAssertions;

namespace AddonLab.Core.Tests.Parity;

/// <summary>
/// UltraSharp V1 through the installed Upscayl = the same call as <c>own_surface.py</c> → the result must be
/// pixel-identical to the corpus <c>up2.png</c> (skipped when Upscayl is not installed).
/// </summary>
[Trait(Corpus.Category, Corpus.Parity)]
[Trait(Corpus.Category, "Slow")]
public sealed class UpscaylParityTests
{
    private const string Resources = @"C:\Program Files\Upscayl\resources";

    [Theory]
    [MemberData(nameof(UpscalerParityTests.Cases), MemberType = typeof(UpscalerParityTests))]
    public async Task Upscayl_matches_the_corpus_pixel_for_pixel(string material)
    {
        var up = new UpscaylUpscaler(Resources, "ultrasharp-4x");
        Assert.SkipUnless(up.Available, $"Upscayl not installed: {up.Exe}");

        var expected = Corpus.Json("own/prehled.json").AsArray().First(n => (string)n!["material"]! == material)!;
        var caseName = material.Replace("/", "__", StringComparison.Ordinal);
        var src = Corpus.Require($"own/{caseName}/root/{(string)expected["vstup"]!}");
        var up2 = Corpus.Require($"own/{caseName}/root/work/own_{material.Split('/')[^1]}/up2.png");
        var dir = Directory.CreateTempSubdirectory("al_upscayl_");
        try
        {
            var output = Path.Combine(dir.FullName, "up2.png");
            await up.UpscaleAsync(src, output, TestContext.Current.CancellationToken);

            var mine = PngCodec.Decode(await File.ReadAllBytesAsync(output, TestContext.Current.CancellationToken)).Rgb;
            var theirs = PngCodec.Decode(await File.ReadAllBytesAsync(up2, TestContext.Current.CancellationToken)).Rgb;
            (mine.Width, mine.Height).Should().Be((theirs.Width, theirs.Height));
            mine.Rgb.AsSpan().SequenceEqual(theirs.Rgb).Should().BeTrue("same upscayl-bin call as own_surface.py");
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
