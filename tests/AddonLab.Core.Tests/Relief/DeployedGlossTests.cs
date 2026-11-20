using AddonLab.Core.Relief;
using FluentAssertions;

namespace AddonLab.Core.Tests.Relief;

public sealed class DeployedGlossTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("al_gloss_").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData(0.28, 0.12, "pbr_surfaces/cube_uvnitr", "wood_floor", GlossState.Ok)]
    [InlineData(0.29, 0.12, "env_cubemap", "wood_floor", GlossState.LocalCubemap)]
    [InlineData(0.175, 0.04, "pbr_surfaces/cube_venku", "concrete_wall", GlossState.Weak)]
    [InlineData(0.30, 0.20, "pbr_surfaces/cube_uvnitr", "concrete_floor", GlossState.Strong)]
    [InlineData(0.0, 0.10, "pbr_surfaces/cube_uvnitr", "plaster", GlossState.EmptyMask)]
    [InlineData(0.6, 0.45, "pbr_surfaces/cube_uvnitr", "metal", GlossState.Metal)]
    [InlineData(0.3, 0.0, null, "concrete_floor", GlossState.Matte)]
    public void States_follow_the_reference_of_20_Nov(double mask, double tint, string? env, string profile, GlossState expected) =>
        DeployedGlossReader.Classify(new DeployedGloss(mask, tint, env), profile).Should().Be(expected);

    [Fact]
    public void Survey_lists_deployed_recipes_only_and_reads_tint_and_envmap()
    {
        var dir = Path.Combine(_root, "pbr_surfaces", "materials", "concrete");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "concretefloor027a.vmt"), "\"LightmappedGeneric\"\n{\n\t\"$basetexture\" \"x\"\n}\n");
        File.WriteAllText(Path.Combine(dir, "concretefloor039a.vmt"),
            "\"LightmappedGeneric\"\n{\n\t\"$envmaptint\" \"[ 0.20 0.20 0.20 ]\"\n\t\"LightmappedGeneric_DX9\"\n\t{\n\t\t\"$envmap\" \"env_cubemap\"\n\t}\n}\n");
        var recipes = string.Join('\n',
            "# Predpis",
            "concrete/concretefloor027a     brushed_concrete   concrete_floor  uvnitr  tint=0",
            "concrete/concretefloor039a     concrete_floor_02  concrete_floor  uvnitr  gloss_ao_low=0.75  gloss_ao_high=0.90  # x",
            "concrete/concretewall099a      -                  concrete_wall   venku",
            "wood/woodfloor999a             old_wood_floor     wood_floor      uvnitr");

        var rows = DeployedGlossReader.Survey(recipes, _root);

        rows.Select(r => r.Material).Should().Equal("concrete/concretefloor027a", "concrete/concretefloor039a");
        rows[0].State.Should().Be(GlossState.Matte);
        rows[1].Deployed.Tint.Should().Be(0.2);
        rows[1].Deployed.LocalCubemap.Should().BeTrue();
        rows[1].AoMask.Should().BeTrue();
        rows[1].State.Should().Be(GlossState.EmptyMask, "no mask texture → mask mean 0");
    }

    [Fact]
    [Trait("Category", "Slow")]
    public void The_reference_floor_measures_like_the_python_survey()
    {
        const string src = @"C:\addonlab\custom_src";
        if (!File.Exists(Path.Combine(src, "pbr_surfaces", "materials", "wood", "woodfloor005a.vmt")))
        {
            return;
        }

        var d = DeployedGlossReader.Read(src, "wood/woodfloor005a")!;
        d.Tint.Should().Be(0.12);
        d.MaskMean.Should().BeApproximately(0.280, 0.01, "gloss_survey.py 20 Nov: 0.280");
        DeployedGlossReader.Classify(d, "wood_floor").Should().Be(GlossState.Ok);
    }

    [Fact]
    public void Area_counts_renamed_copies_of_the_same_texture_and_sorts_largest_first()
    {
        var dir = Path.Combine(_root, "hd", "materials", "wood");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "woodfloor005n.vmt"), "\"LightmappedGeneric\" { \"$basetexture\" \"pbr_surfaces/wood_woodfloor005a\" }");
        File.WriteAllText(Path.Combine(dir, "woodwall001a.vmt"), "\"LightmappedGeneric\" { \"$basetexture\" \"wood/woodwall001a\" }");
        var fs = new AddonLab.Core.GameFs.GameFileSystem([new AddonLab.Core.GameFs.Source("hd", AddonLab.Core.GameFs.SourceKind.Dir, Path.Combine(_root, "hd"))]);
        const double u = 1 / MaterialFaces.SquareMetresPerUnit; // 1 m² in square units
        var index = new Dictionary<string, IReadOnlyDictionary<string, MaterialFaces>>
        {
            ["d2_coast_07"] = new Dictionary<string, MaterialFaces>
            {
                ["wood/woodfloor005a"] = new(10, 10, 100 * u),
                ["wood/woodfloor005n"] = new(5, 5, 50 * u),
                ["wood/woodwall001a"] = new(5, 0, 900 * u),
            },
            ["d2_coast_03"] = new Dictionary<string, MaterialFaces> { ["concrete/concretefloor006a"] = new(3, 0, 300 * u) },
        };
        var g = new DeployedGloss(0.3, 0.1, "pbr_surfaces/cube_uvnitr");
        var rows = new[]
        {
            new MaterialGloss("wood/woodfloor005a", "dark_wooden_planks", "wood_floor", g, GlossState.Ok, false),
            new MaterialGloss("concrete/concretefloor006a", "concrete_floor_01", "concrete_floor", g, GlossState.Ok, false),
        };

        var r = DeployedGlossReader.WithArea(rows, fs, index);

        r.Select(x => (x.Material, x.Area, x.Maps)).Should().Equal(("concrete/concretefloor006a", 300.0, 1), ("wood/woodfloor005a", 150.0, 1));
    }
}
