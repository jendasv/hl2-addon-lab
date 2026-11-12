using System.Text.Json.Nodes;
using AddonLab.Imaging;
using AddonLab.Imaging.Png;
using AddonLab.Imaging.Vtf;

namespace AddonLab.Core.Tests.Parity;

/// <summary>Corpus <c>obraz\vtf.json</c>, <c>obraz\png.json</c>: vtf_info, mip_offsets, decode, decode_alpha, PNG.</summary>
[Trait(Corpus.Category, Corpus.Parity)]
public sealed class VtfParityTests
{
    public static TheoryData<string> VtfCases()
    {
        var data = new TheoryData<string>();
        var path = Corpus.PathOf("obraz/vtf.json");
        if (File.Exists(path))
        {
            foreach (var n in JsonNode.Parse(File.ReadAllText(path))!.AsArray())
            {
                data.Add((string)n!["path"]!);
            }
        }
        else
        {
            data.Add("(corpus missing)");
        }

        return data;
    }

    private static JsonNode Case(string path) =>
        Corpus.Json("obraz/vtf.json").AsArray().First(n => (string)n!["path"]! == path)!;

    [Theory]
    [MemberData(nameof(VtfCases))]
    public void Vtf_matches_oracle(string path)
    {
        var expected = Case(path);
        var raw = File.ReadAllBytes(Corpus.Require("obraz/" + (string)expected["vtf"]!));
        Corpus.Sha256(raw).Should().Be((string)expected["sha256"]!);

        InfoJson(VtfHeader.Info(raw.AsSpan(0, Math.Min(96, raw.Length)))).ShouldMatchPython(expected["info"], "vtf_info");

        var mo = VtfHeader.MipOffsets(raw);
        MipJson(mo).ShouldMatchPython(expected["mip_offsets"], "mip_offsets");

        foreach (var maxw in new[] { 16, 512, 4096 })
        {
            var exp = expected[$"decode_{maxw}"]!;
            if (exp["chyba"] is not null)
            {
                var act = () => VtfDecoder.Decode(raw, maxw);
                act.Should().Throw<Exception>($"decode {maxw}: oracle raised {exp["chyba"]}");
                continue;
            }

            var preview = VtfDecoder.Decode(raw, maxw);
            new JsonObject
            {
                ["w"] = preview.Image.Width,
                ["h"] = preview.Image.Height,
                ["rgb_sha256"] = preview.Image.RowsSha256(),
                ["info"] = preview.Info,
            }.ShouldMatchPython(exp, $"decode {maxw}");
        }

        var alphaExp = expected["alpha"];
        if (alphaExp?["chyba"] is not null)
        {
            var act = () => VtfDecoder.DecodeAlpha(raw);
            act.Should().Throw<Exception>();
        }
        else
        {
            var alpha = VtfDecoder.DecodeAlpha(raw);
            (alpha is null ? null : new JsonObject
            {
                ["w"] = alpha.Width,
                ["h"] = alpha.Height,
                ["rgb_sha256"] = alpha.RowsSha256(),
            }).ShouldMatchPython(alphaExp, "decode_alpha");
        }
    }

    [Fact]
    public void Png_reader_matches_oracle_on_surfaces()
    {
        var cases = Corpus.Json("obraz/png.json").AsArray().Where(n => n!["vstup"] is not null).ToList();
        cases.Should().NotBeEmpty();
        foreach (var c in cases)
        {
            var input = Path.Combine(Corpus.Lab, ((string)c!["vstup"]!).Replace('/', Path.DirectorySeparatorChar));
            var data = Corpus.Input(input, (string)c["sha256"]!);
            var png = PngCodec.Decode(data);
            new JsonObject
            {
                ["w"] = png.Rgb.Width,
                ["h"] = png.Rgb.Height,
                ["rgb_sha256"] = png.Rgb.RowsSha256(),
                ["alpha_sha256"] = png.Alpha is { Length: > 0 } a ? Corpus.Sha256(a) : null,
            }.ShouldMatchPython(
                new JsonObject
                {
                    ["w"] = c["w"]!.DeepClone(),
                    ["h"] = c["h"]!.DeepClone(),
                    ["rgb_sha256"] = c["rgb_sha256"]!.DeepClone(),
                    ["alpha_sha256"] = c["alpha_sha256"]?.DeepClone(),
                },
                (string)c["vstup"]!);
        }
    }

    [Fact]
    public void Png_writer_round_trips_pixels_of_oracle_output()
    {
        var c = Corpus.Json("obraz/png.json").AsArray().First(n => n!["soubor"] is not null)!;

        // The oracle's own PNG decodes to the recorded pixels with our reader…
        var oraclePng = PngCodec.Decode(File.ReadAllBytes(Corpus.Require("obraz/" + (string)c["soubor"]!)));
        oraclePng.Rgb.RowsSha256().Should().Be((string)c["rgb_sha256"]!);

        // …and our writer stores exactly those pixels (bytes differ: zlib-ng vs zlib 1.2).
        var ours = PngCodec.Decode(PngCodec.EncodeRgb(oraclePng.Rgb));
        ours.Rgb.RowsSha256().Should().Be((string)c["rgb_sha256"]!);
        ours.Alpha.Should().BeNull();
    }

    [Fact]
    public void Rgba_writer_keeps_alpha()
    {
        var rgb = new RgbImage(2, 1, [1, 2, 3, 4, 5, 6]);
        var png = PngCodec.Decode(PngCodec.EncodeRgba(rgb, [7, 8]));
        png.Rgb.Rgb.Should().Equal(1, 2, 3, 4, 5, 6);
        png.Alpha.Should().Equal(7, 8);
    }

    private static JsonObject InfoJson(VtfInfo i) => i.Error is not null
        ? new JsonObject { ["error"] = i.Error }
        : new JsonObject
        {
            ["version"] = i.Version,
            ["w"] = i.W,
            ["h"] = i.H,
            ["depth"] = i.Depth,
            ["frames"] = i.Frames,
            ["faces"] = i.Faces,
            ["format"] = i.Format,
            ["fmt_id"] = i.FmtId,
            ["mips"] = i.Mips,
            ["flags"] = i.Flags,
            ["flagnames"] = new JsonArray(i.FlagNames.Select(n => (JsonNode?)n).ToArray()),
            ["data_bytes"] = i.DataBytes,
            ["vram_bytes"] = i.VramBytes,
            ["pow2"] = i.Pow2,
        };

    private static JsonObject? MipJson(MipTable? m)
    {
        if (m is null)
        {
            return null;
        }

        var offs = new JsonObject();
        foreach (var (k, v) in m.Levels.OrderBy(x => x.Key))
        {
            offs[k.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new JsonArray(v.Offset, v.W, v.H);
        }

        return new JsonObject { ["offs"] = offs, ["fmt"] = m.Fmt, ["mips"] = m.Mips, ["w"] = m.W, ["h"] = m.H };
    }
}
