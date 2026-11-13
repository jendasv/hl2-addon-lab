using AddonLab.Core.PolyHaven;
using FluentAssertions;

namespace AddonLab.Core.Tests;

public sealed class PolyHavenTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("al_ph_").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private const string Catalog = """
        {"old_planks": {"name": "Old Planks", "tags": ["wood", "planks", "old"], "categories": ["wood", "floor"], "dimensions": [2000, 2400], "download_count": 50},
         "wood_wall": {"name": "Wood Wall", "tags": ["wood"], "categories": ["wood", "wall"], "dimensions": [3000, 3000], "download_count": 900},
         "rusty_metal": {"name": "Rusty Metal", "tags": ["rust"], "categories": ["metal"], "dimensions": [1000, 1000], "download_count": 10},
         "no_size": {"name": "No Size", "tags": ["wood"], "categories": ["wood", "floor"], "download_count": 99999}}
        """;

    [Fact]
    public void Catalog_parses_the_api_format_and_takes_the_larger_dimension()
    {
        var c = PolyHavenCatalog.Parse(Catalog);
        c.Assets.Should().HaveCount(4);
        c.Find("old_planks")!.SizeM.Should().Be(2.4);
        c.Find("old_planks")!.Diffuse1k.Should().Be("https://dl.polyhaven.org/file/ph-assets/Textures/png/1k/old_planks/old_planks_diff_1k.png");
        c.Find("no_size")!.SizeM.Should().Be(0);
    }

    [Fact]
    public void Candidates_follow_the_material_kind_floor_first_and_skip_assets_without_size()
    {
        var c = PolyHavenCatalog.Parse(Catalog);
        var floor = PolyHavenMatch.Classify("wood/woodfloor007a");
        (floor.Family, floor.Floor, floor.Profile).Should().Be(("wood", true, "wood_floor"));
        PolyHavenMatch.Search(c, floor, null, 10).Select(a => a.Id).Should().Equal("old_planks", "wood_wall");

        var wall = PolyHavenMatch.Classify("wood/woodwall006a");
        wall.Profile.Should().Be("wood_wall");
        PolyHavenMatch.Search(c, wall, null, 10).Select(a => a.Id).Should().Equal("wood_wall", "old_planks");

        PolyHavenMatch.Search(c, wall, "rust", 10).Select(a => a.Id).Should().Equal("rusty_metal");
        PolyHavenMatch.Classify("nature/gravelfloor004a").Profile.Should().Be("ground");
        PolyHavenMatch.Classify("nature/cliffface001a").Family.Should().Be("stone");
        PolyHavenMatch.Classify("metal/metalwall026a").Profile.Should().Be("metal");
    }

    [Fact]
    public void Recipe_line_replaces_the_materials_line_or_is_appended_keeping_everything_else()
    {
        var now = new DateTimeOffset(2026, 11, 13, 21, 0, 0, TimeSpan.FromHours(1));
        var text = "# Predpis\nwood/woodfloor005a   dark_wooden_planks  wood_floor  uvnitr  rot=90  # 4C\nmetal/metalwall001a  x  metal  uvnitr\n";
        var line = PolyHavenInstall.RecipeLine("metal/metalwall001a", "rusty_metal", "metal", "venku", false, 0.2, now);
        line.Should().Be("metal/metalwall001a            rusty_metal                metal           venku    tint=0.20  # AddonLab 13. 11.");
        PolyHavenInstall.RecipeTint(line).Should().Be(0.2);
        PolyHavenInstall.WithTint(line, 0).Should().Be("metal/metalwall001a            rusty_metal                metal           venku    tint=0.00  # AddonLab 13. 11.");
        PolyHavenInstall.WithTint("wood/a  x  wood_wall  venku  # c", 0.12).Should().Be("wood/a  x  wood_wall  venku  tint=0.12  # c");
        PolyHavenInstall.RecipeTint("wood/a  x  wood_wall  venku  # tint=5").Should().BeNull();
        const string Profiles = "[default]\ntint = 0.2\n\n[wood_floor]\n# x\ntint = 0.12\n[metal]\nres = 2k\n";
        PolyHavenInstall.ProfileTint(Profiles, "wood_floor").Should().Be(0.12);
        PolyHavenInstall.ProfileTint(Profiles, "metal").Should().Be(0.2);
        PolyHavenInstall.ProfileTint(string.Empty, "metal").Should().Be(0.7);

        PolyHavenInstall.UpsertRecipe(text, "metal/metalwall001a", line).Should().Be(
            "# Predpis\nwood/woodfloor005a   dark_wooden_planks  wood_floor  uvnitr  rot=90  # 4C\n" + line + "\n");

        var added = PolyHavenInstall.UpsertRecipe(text, "wood/woodfloor007a", "wood/woodfloor007a x");
        added.Should().Be(text + "\n# --- AddonLab (aplikace, dialog Poly Haven)\nwood/woodfloor007a x\n");
        PolyHavenInstall.UpsertRecipe(added, "stone/a", "stone/a y").Should().EndWith("dialog Poly Haven)\nwood/woodfloor007a x\nstone/a y\n");
    }

    [Fact]
    public void Scale_fix_entry_of_the_material_is_dropped_in_the_python_format()
    {
        var json = "[\r\n {\r\n  \"material\": \"a/x\",\r\n  \"r\": 4.0\r\n },\r\n {\r\n  \"material\": \"b/y\",\r\n  \"r\": 2.0\r\n }\r\n]";
        PolyHavenInstall.WithoutScaleFix(json, "a/x").Should().Be("[\r\n {\r\n  \"material\": \"b/y\",\r\n  \"r\": 2.0\r\n }\r\n]");
        PolyHavenInstall.WithoutScaleFix(json, "c/z").Should().BeNull();
    }

    [Fact]
    public void Conflicts_are_vmts_of_addons_ahead_of_pbr_surfaces_except_0_fixes()
    {
        var custom = Path.Combine(_root, "custom_src");
        foreach (var a in new[] { "0_fixes", "hd_aa_vlastni_povrchy", "pbr_surfaces", "zz_merged", "Hd_Ab_Rezerva" })
        {
            Directory.CreateDirectory(Path.Combine(custom, a, "materials", "wood"));
            File.WriteAllText(Path.Combine(custom, a, "materials", "wood", "woodfloor007a.vmt"), "x");
        }

        var ph = new PolyHavenInstall(new PolyHavenPaths(_root, custom), null!, null!, null!, TimeProvider.System);
        ph.Conflicts("wood/woodfloor007a").Select(c => c.Addon).Should().Equal("hd_aa_vlastni_povrchy", "Hd_Ab_Rezerva");
        ph.Winner("wood/woodfloor007a").Should().Be("0_fixes");

        Directory.CreateDirectory(Path.Combine(_root, "out"));
        ph.Tile("wood/woodfloor007a").Should().Be(new GameTile(128, true));
        File.WriteAllText(Path.Combine(_root, "out", "near_area.json"), "{\"wood/woodfloor007a\": [1894.8, 7, 256.0, 512]}");
        ph.Tile("wood/woodfloor007a").Should().Be(new GameTile(256, false));
    }

    [Fact]
    public void Preview_repeats_the_texture_to_cover_one_game_tile()
    {
        // 2x1 source: red | blue
        var src = new AddonLab.Imaging.RgbImage(2, 1, [255, 0, 0, 0, 0, 255]);
        var img = PolyHavenInstall.Tiled(src, 8, 4, 2);
        img.Width.Should().Be(8);
        img.Height.Should().Be(4);
        string Px(int x, int y) => img.Rgb[((y * 8) + x) * 3] == 255 ? "r" : "b";
        string.Concat(Enumerable.Range(0, 8).Select(x => Px(x, 0))).Should().Be("rrbbrrbb", "two repetitions across the tile");
        string.Concat(Enumerable.Range(0, 8).Select(x => Px(x, 3))).Should().Be("rrbbrrbb");
    }
}
