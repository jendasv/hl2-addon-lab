using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Core.PolyHaven;
using AddonLab.Core.Relief;
using FluentAssertions;

namespace AddonLab.Core.Tests.Relief;

public sealed class ReliefTests
{
    [Fact]
    public void Variant_name_keeps_the_length_and_skips_taken_names()
    {
        ReliefConfig.VariantName("brick/brickwall017a", _ => false).Should().Be("brick/brickwall017p");
        ReliefConfig.VariantName("brick/brickwall017a", n => n.EndsWith('p')).Should().Be("brick/brickwall017q");
        ReliefConfig.VariantName("wood/woodfloor005p", _ => false).Should().Be("wood/woodfloor005q", "never the original itself");
        ReliefConfig.VariantName("brick/brickwall017a", _ => true).Should().BeNull();
    }

    [Fact]
    public void Config_round_trip_keeps_other_entries_and_sorts_maps()
    {
        var root = (JsonObject)JsonNode.Parse("""{"brick/brickwall017a": {"variant": "brick/brickwall017p", "maps": ["d2_coast_07"], "note": "x"}}""")!;
        ReliefConfig.With(root, "plaster/plasterwall029c", "plaster/plasterwall029p", ["d2_coast_09", "d1_town_01", "d2_coast_09"]);
        ReliefConfig.With(root, "brick/brickwall017a", "brick/brickwall017p", ["d2_coast_10", "d2_coast_07"]);
        var e = ReliefConfig.Entries(root);
        e["brick/brickwall017a"].Maps.Should().Equal("d2_coast_07", "d2_coast_10");
        e["plaster/plasterwall029c"].Maps.Should().Equal("d1_town_01", "d2_coast_09");
        ((string?)root["brick/brickwall017a"]!["note"]).Should().Be("x");
        var text = Encoding.UTF8.GetString(ReliefConfig.Serialize(root));
        text.Should().StartWith("{\n  \"brick/brickwall017a\": {\n    \"variant\": \"brick/brickwall017p\",");
        text.Should().EndWith("}\n");
    }

    [Theory]
    [InlineData("maps/d2_coast_07/brick/brickwall017a_1180_5376_1636", "brick/brickwall017a")]
    [InlineData("maps/d2_coast_07/nature/blenddirtgrass008a_wvt_patch", "nature/blenddirtgrass008a")]
    [InlineData("BRICK/BRICKWALL017A", "brick/brickwall017a")]
    [InlineData("maps/d2_coast_07/wood/woodfloor008a_-12_5_-3", "wood/woodfloor008a")]
    public void Patch_names_count_as_their_base_material(string name, string expected) =>
        MapMaterialIndex.BaseName(name).Should().Be(expected);

    [Fact]
    public void Scan_counts_faces_and_bumped_faces_per_material()
    {
        var raw = Bsp(
            [("BRICK/BRICKWALL017P", MapMaterialIndex.SurfBumpLight), ("maps/x/brick/brickwall017a_1_2_3", 0), ("TOOLS/TOOLSNODRAW", 0)],
            [0, 0, 1, 1, 1, 2]);
        var r = MapMaterialIndex.Scan(raw);
        r["brick/brickwall017p"].Should().Be(new MaterialFaces(2, 2));
        r["brick/brickwall017a"].Should().Be(new MaterialFaces(3, 0));
        r["tools/toolsnodraw"].Faces.Should().Be(1);
        MapMaterialIndex.Scan(new byte[100]).Should().BeEmpty();
    }

    [Fact]
    public void Gloss_mask_of_rough_bricks_is_dead_under_the_default_range_and_the_suggestion_covers_it()
    {
        var smooth = Enumerable.Range(0, 1000).Select(i => 0.14 + (0.14 * i / 999.0)).ToList();
        var dead = GlossMask.Stats(smooth, 0.3, 0.9);
        dead.Dead.Should().BeTrue();
        dead.Cover.Should().Be(0);
        var s = dead.Suggested;
        s.Should().Be((0.10, 0.30));
        var ok = GlossMask.Stats(smooth, s.Low, s.High);
        ok.Dead.Should().BeFalse();
        ok.Cover.Should().BeGreaterThan(0.9);
        ok.Histogram!.Should().HaveCount(GlossMask.Bins);
        ok.Histogram!.Sum().Should().BeApproximately(1, 1e-9);
        var (lo, hi) = ok.Subtle;
        lo.Should().BeApproximately(0.25, 0.011, "80th percentile of 0.14–0.28");
        hi.Should().BeApproximately(0.30, 0.011);
        var mean = GlossMask.MeanOf(ok.Histogram!, lo, hi);
        (mean * ok.SubtleTint).Should().BeApproximately(GlossMaskStats.SubtleStrength, 0.005, "the preset aims at a visible fine shine");
    }

    [Fact]
    public void Recipe_options_are_set_in_place_or_appended_before_the_comment()
    {
        const string Line = "brick/brickwall017a            brick_wall_006             concrete_wall   uvnitr   tint=0.00  # AddonLab 19. 11.";
        var l = RecipeOptions.With(Line, "tint", 0.15);
        l.Should().Be("brick/brickwall017a            brick_wall_006             concrete_wall   uvnitr  tint=0.15  # AddonLab 19. 11.");
        l = RecipeOptions.With(l, "gloss_low", 0.1);
        l.Should().EndWith("tint=0.15  gloss_low=0.10  # AddonLab 19. 11.");
        RecipeOptions.Number(l, "gloss_low").Should().Be(0.1);
        RecipeOptions.With(l, "gloss_low", (string?)null).Should().NotContain("gloss_low");
        var v = RecipeOptions.WithEnv(Line, "venku");
        v.Should().Be("brick/brickwall017a            brick_wall_006             concrete_wall   venku    tint=0.00  # AddonLab 19. 11.");
        RecipeOptions.Env(v).Should().Be("venku");
        RecipeOptions.WithEnv(v, "uvnitr").Should().Be(Line);
    }

    [Fact]
    public void Gloss_range_takes_recipe_over_profile_over_surf_defaults()
    {
        const string Profiles = "[default]\ngloss_low = 0.3\ngloss_high = 0.9\n\n[metal]\ngloss_low = 0.1\n";
        RecipeOptions.GlossRange("a/b  x  concrete_wall  venku", Profiles).Should().Be((0.3, 0.9, false));
        RecipeOptions.GlossRange("a/b  x  metal  venku", Profiles).Should().Be((0.1, 0.9, false));
        RecipeOptions.GlossRange("a/b  x  metal  venku  gloss_low=0.05  gloss_high=0.35", Profiles).Should().Be((0.05, 0.35, true));
        RecipeOptions.GlossRange("a/b  x  metal  venku", string.Empty).Should().Be((RecipeOptions.SurfGlossLow, RecipeOptions.SurfGlossHigh, false));
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void The_pilot_map_has_the_brick_variant_with_bump_lightmaps()
    {
        var p = @"C:\addonlab\custom_src\0_fixes\maps\d2_coast_07.bsp";
        if (!File.Exists(p))
        {
            return;
        }

        var r = MapMaterialIndex.Scan(File.ReadAllBytes(p));
        r.Should().ContainKey("brick/brickwall017p");
        r["brick/brickwall017p"].Bumped.Should().Be(r["brick/brickwall017p"].Faces);
        r.Should().NotContainKey("brick/brickwall017a");
    }

    /// <summary>Minimal VBSP: texinfo (flags, texdata), texdata (name id), string table + data, faces (texinfo index).</summary>
    private static byte[] Bsp(IReadOnlyList<(string Name, int Flags)> mats, IReadOnlyList<int> faceTexinfo)
    {
        var sd = new MemoryStream();
        var st = new byte[mats.Count * 4];
        var td = new byte[mats.Count * 32];
        var ti = new byte[mats.Count * 72];
        for (var i = 0; i < mats.Count; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(st.AsSpan(i * 4), (int)sd.Length);
            sd.Write(Encoding.Latin1.GetBytes(mats[i].Name + "\0"));
            BinaryPrimitives.WriteInt32LittleEndian(td.AsSpan((i * 32) + 12), i);
            BinaryPrimitives.WriteInt32LittleEndian(ti.AsSpan((i * 72) + 64), mats[i].Flags);
            BinaryPrimitives.WriteInt32LittleEndian(ti.AsSpan((i * 72) + 68), i);
        }

        var fc = new byte[faceTexinfo.Count * 56];
        for (var f = 0; f < faceTexinfo.Count; f++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(fc.AsSpan((f * 56) + 10), (short)faceTexinfo[f]);
        }

        var lumps = new Dictionary<int, byte[]> { [2] = td, [6] = ti, [7] = fc, [43] = sd.ToArray(), [44] = st };
        var raw = new MemoryStream();
        raw.Write(new byte[1036]);
        var header = new byte[1036];
        "VBSP"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 20);
        foreach (var (i, data) in lumps)
        {
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8 + (i * 16)), (int)raw.Length);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12 + (i * 16)), data.Length);
            raw.Write(data);
        }

        var res = raw.ToArray();
        header.CopyTo(res, 0);
        return res;
    }
}
