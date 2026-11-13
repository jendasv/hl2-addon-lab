using System.Text.Json.Nodes;
using AddonLab.Ai.Models;
using AddonLab.Ai.Upscaling;
using AddonLab.Imaging;
using AddonLab.Imaging.Png;

namespace AddonLab.Core.Tests.Parity;

/// <summary>
/// ONNX upscaler against Upscayl (corpus <c>own\*\work\…\up2.png</c>, spec own-surface.md §5): SSIM metric, not bytes.
/// Skipped until the model is in <c>C:\addonlab\out\app_models\</c> (<c>al model download --yes</c> / <c>al model import</c>).
/// The default model is UltraSharpV2 (user decision 12 Nov) while Upscayl used UltraSharp V1 – see PLAN F5 for the threshold.
/// </summary>
[Trait(Corpus.Category, Corpus.Parity)]
[Trait(Corpus.Category, "Slow")]
public sealed class UpscalerParityTests
{
    public const double Threshold = 0.98;

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        var path = Corpus.PathOf("own/prehled.json");
        if (File.Exists(path))
        {
            foreach (var n in JsonNode.Parse(File.ReadAllText(path))!.AsArray())
            {
                var volby = n!["volby"]!.AsArray().Select(v => (string)v!).ToList();
                if ((bool?)n["upscayl"] == true && !volby.Any(v => v.StartsWith("--prolnut", StringComparison.Ordinal) || v.StartsWith("--opakovat", StringComparison.Ordinal)))
                {
                    data.Add((string)n["material"]!);
                }
            }
        }

        if (data.Count == 0)
        {
            data.Add("(corpus missing)");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Upscale_is_similar_to_upscayl(string material)
    {
        var expected = Corpus.Json("own/prehled.json").AsArray().First(n => (string)n!["material"]! == material)!;
        var model = ModelCatalog.Find(ModelCatalog.OnnxUpscaler)!;
        var modelPath = Path.Combine(Corpus.Lab, "out", "app_models", model.File);
        Assert.SkipUnless(File.Exists(modelPath), $"Upscaler model not downloaded: {modelPath}");

        var caseName = material.Replace("/", "__", StringComparison.Ordinal);
        var src = Corpus.Require($"own/{caseName}/root/{(string)expected["vstup"]!}");
        var up2 = Corpus.Require($"own/{caseName}/root/work/own_{material.Split('/')[^1]}/up2.png");

        using var up = new OnnxUpscaler(modelPath, model.Scale, 2);
        var mine = up.Upscale(PngCodec.Decode(File.ReadAllBytes(src)).Rgb, TestContext.Current.CancellationToken);
        var theirs = PngCodec.Decode(File.ReadAllBytes(up2)).Rgb;
        var ssim = Ssim.Compute(mine, theirs);
        TestContext.Current.SendDiagnosticMessage($"{material}: SSIM {ssim:0.0000} on {up.Device}");

        // samples for a visual comparison: parity\upscale_vzorek\<case>_onnx.png / _upscayl.png + ssim.txt
        var sample = Path.Combine(Corpus.AppRoot, "parity", "upscale_vzorek");
        Directory.CreateDirectory(sample);
        await File.WriteAllBytesAsync(Path.Combine(sample, caseName + "_onnx.png"), PngCodec.EncodeRgb(mine), TestContext.Current.CancellationToken);
        File.Copy(up2, Path.Combine(sample, caseName + "_upscayl.png"), overwrite: true);
        await File.AppendAllTextAsync(Path.Combine(sample, "ssim.txt"),
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{material}\t{ssim:0.0000}\t{up.Device}\r\n"), TestContext.Current.CancellationToken);

        (mine.Width, mine.Height).Should().Be((theirs.Width, theirs.Height));
        ssim.Should().BeGreaterThanOrEqualTo(Threshold, $"SSIM vs Upscayl ({up.Device})");
    }
}
