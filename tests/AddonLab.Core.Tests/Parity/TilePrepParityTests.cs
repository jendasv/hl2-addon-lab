using System.Text.Json.Nodes;
using AddonLab.Imaging;
using AddonLab.Imaging.Png;

namespace AddonLab.Core.Tests.Parity;

/// <summary>Corpus <c>obraz\tile_prep.json</c>: auto_crop (crop, axis, printed line), prep (3 variants) and repeat – pixels.</summary>
[Trait(Corpus.Category, Corpus.Parity)]
public sealed class TilePrepParityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "addonlab_tile_" + Guid.NewGuid().ToString("N"));

    public TilePrepParityTests() => Directory.CreateDirectory(_dir);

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
        var path = Corpus.PathOf("obraz/tile_prep.json");
        if (File.Exists(path))
        {
            foreach (var n in JsonNode.Parse(File.ReadAllText(path))!.AsArray())
            {
                data.Add((string)n!["vstup"]!);
            }
        }
        else
        {
            data.Add("(corpus missing)");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void TilePrep_matches_oracle(string input)
    {
        var expected = Corpus.Json("obraz/tile_prep.json").AsArray().First(n => (string)n!["vstup"]! == input)!;
        var pngInfo = Corpus.Json("obraz/png.json").AsArray().FirstOrDefault(n => (string?)n!["vstup"] == input);
        var src = Path.Combine(Corpus.Lab, input.Replace('/', Path.DirectorySeparatorChar));
        Corpus.Input(src, (string?)pngInfo?["sha256"]);

        if (expected["auto_crop"] is JsonObject err)
        {
            var act = () => TilePrep.AutoCrop(src);
            act.Should().Throw<InvalidOperationException>().WithMessage((string)err["chyba"]!);
        }
        else
        {
            var auto = TilePrep.AutoCrop(src);
            new JsonArray(new JsonArray([.. auto.Crop.Select(v => (JsonNode)v)]), auto.Axis).ShouldMatchPython(expected["auto_crop"], "auto_crop");
            new JsonArray(auto.Message).ShouldMatchPython(expected["auto_crop_vystup"], "printed line");
        }

        foreach (var (nm, crop, ox, oy) in new (string, int[]?, int, int)[]
                 { ("prep_96x", null, 96, 0), ("prep_96y", null, 0, 96), ("prep_crop", [10, 20, 810, 700], 128, 96) })
        {
            var o = Path.Combine(_dir, nm + ".png");
            var (w, h) = TilePrep.Prep(src, o, crop, ox, oy);
            new JsonArray(w, h).ShouldMatchPython(expected[nm], nm);
            PngCodec.Decode(File.ReadAllBytes(o)).Rgb.RowsSha256().Should().Be((string)expected[nm + "_rgb_sha256"]!, nm);
        }

        var rep = Path.Combine(_dir, "repeat2.png");
        var (rw, rh) = TilePrep.Repeat(Path.Combine(_dir, "prep_96x.png"), rep, 2);
        new JsonArray(rw, rh).ShouldMatchPython(expected["repeat2"], "repeat2");
        PngCodec.Decode(File.ReadAllBytes(rep)).Rgb.RowsSha256().Should().Be((string)expected["repeat2_rgb_sha256"]!, "repeat2");
    }
}
