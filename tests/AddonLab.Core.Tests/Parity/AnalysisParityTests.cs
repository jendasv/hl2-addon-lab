using System.Diagnostics;
using System.Text.Json.Nodes;
using AddonLab.Core.Analysis;
using AddonLab.Core.GameFs;
using AddonLab.Core.Prompts;
using AddonLab.Core.Py;
using AddonLab.Core.Reserve;

namespace AddonLab.Core.Tests.Parity;

/// <summary>Corpus <c>analyza\</c>: analyze, category, recipe, prompt_text, reserve – compared as whole files.</summary>
[Trait(Corpus.Category, Corpus.Parity)]
public sealed class AnalysisParityTests
{
    private static readonly double?[] NormalZ = [null, 0.0, 0.71, 1.0];

    internal static readonly Lazy<(GameFileSystem Game, GameFileSystem Base)> Fs = new(() =>
    {
        var layout = GameLayout.Default;
        var b = layout.BaseSources();
        return (layout.GameFs(b), layout.BaseFs(b));
    });

    private static string JDump(JsonNode node) => PyJson.Dumps(node, indent: 1, ensureAscii: false) + "\n";

    [Fact]
    public void Analysis_recipe_prompt_and_reserve_match_oracle()
    {
        var expectedText = File.ReadAllText(Corpus.Require("analyza/analyza.json"));
        CorpusFingerprint.RequireFresh();
        var expected = PyJson.Parse(expectedText)!.AsObject();
        var analyzer = new MaterialAnalyzer(Fs.Value.Game, Fs.Value.Base);
        var reserve = new ReserveIndex(Path.Combine(Corpus.Lab, "out", "rezerva"));

        var res = new JsonObject();
        foreach (var (mat, _) in expected)
        {
            var a = analyzer.Analyze(mat);
            var r = new JsonObject
            {
                ["analyze"] = a.Json.DeepClone(),
                ["category"] = Recipe.Category(mat, a.SurfaceProp),
            };
            if (a.Hl2Size is not null)
            {
                var recipes = new JsonObject();
                var prompts = new JsonObject();
                foreach (var nz in NormalZ)
                {
                    var key = nz is { } v ? PyFormat.Repr(v) : "None";
                    var rc = Recipe.From(a, nz);
                    recipes[key] = new JsonObject
                    {
                        ["volby"] = new JsonArray(rc.Options.Select(o => (JsonNode?)o).ToArray()),
                        ["kat"] = rc.Category,
                        ["floor"] = rc.Floor,
                        ["planks"] = rc.Planks,
                    };
                    var p = PromptTemplate.Default.Build(a, rc);
                    prompts[key] = new JsonObject { ["text"] = p.Text, ["negativ"] = p.Negative, ["pomer"] = p.Ratio };
                }

                r["recipe"] = recipes;
                r["prompt"] = prompts;
            }

            var rz = reserve.Sorted(mat);
            if (rz.Count > 0)
            {
                r["rezerva"] = new JsonArray(rz.Take(3).Select(x => (JsonNode?)x.DeepClone()).ToArray());
            }

            res[mat] = r;
        }

        JDump(res).Should().Be(expectedText);
    }

    [Fact]
    public void Ratio_grid_matches_oracle()
    {
        var expectedText = File.ReadAllText(Corpus.Require("analyza/ratio.json"));
        int[] v = [1, 16, 32, 100, 172, 256, 300, 512, 1024];
        var res = new JsonObject();
        foreach (var w in v)
        {
            foreach (var h in v)
            {
                res[$"{w}:{h}"] = Recipe.Ratio(w, h);
            }
        }

        JDump(res).Should().Be(expectedText);
    }

    [Fact]
    public void Category_grid_matches_oracle()
    {
        var expectedText = File.ReadAllText(Corpus.Require("analyza/category.json"));
        string[] mats = ["wood/x", "woodx/y", "concrete/a", "nature/gravel01", "nature/rock02", "stone/cobble", "x/cobblestone",
            "metal/a", "plaster/b", "brick/c", "tile/d", "dirt/e", "nature/blend", "overlays/x"];
        string?[] props = [null, "", "wood", "Gravel", "gravel", "metalpanel", "concrete", "dirt"];
        var res = new JsonObject();
        foreach (var m in mats)
        {
            foreach (var sp in props)
            {
                res[$"{m}|{sp ?? "None"}"] = Recipe.Category(m, sp);
            }
        }

        JDump(res).Should().Be(expectedText);
    }

    [Fact]
    public void Prompt_template_resource_matches_povrch_py()
    {
        var python = @"C:\Program Files\LibreOffice\program\python.exe";
        Assert.SkipUnless(File.Exists(python), "Python oracle (LibreOffice) not installed.");
        var script = Path.Combine(Corpus.AppRoot, "legacy", "korpus", "make_prompt_template.py");
        using var p = Process.Start(new ProcessStartInfo(python, $"\"{script}\" --check")
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit();

        p.ExitCode.Should().Be(0, output);
        PromptTemplate.ResourceText().Should().Be(File.ReadAllText(Path.Combine(Corpus.AppRoot, "src", "AddonLab.Core", "Prompts", "prompt_template.cs.json")));
    }
}
