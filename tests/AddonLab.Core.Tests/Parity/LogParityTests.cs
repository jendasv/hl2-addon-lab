using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Core.Bsp;
using AddonLab.Core.GameFs;
using AddonLab.Core.Py;
using AddonLab.Core.Watch;

namespace AddonLab.Core.Tests.Parity;

/// <summary>Corpus <c>log\</c>: samples_from, base_material, pick_map and the watcher log pass – compared as whole files.</summary>
[Trait(Corpus.Category, Corpus.Parity)]
public sealed class LogParityTests
{
    private static readonly Lazy<MapFiles> Maps = new(() =>
    {
        var layout = GameLayout.Default;
        var b = layout.BaseSources();
        return new MapFiles(layout.GameFs(b), layout.BaseFs(b));
    });

    public static TheoryData<string> LogsWithSamples() => Names("log/samples");

    public static TheoryData<string> SyntheticLogs()
    {
        var data = new TheoryData<string>();
        var dir = Corpus.PathOf("log/umele");
        foreach (var f in Directory.Exists(dir) ? Directory.GetFiles(dir, "*.log").Order(StringComparer.Ordinal).ToArray() : [])
        {
            data.Add(Path.GetFileName(f));
        }

        if (data.Count == 0)
        {
            data.Add("(corpus missing)");
        }

        return data;
    }

    private static TheoryData<string> Names(string folder)
    {
        var data = new TheoryData<string>();
        var dir = Corpus.PathOf(folder);
        foreach (var f in Directory.Exists(dir) ? Directory.GetFiles(dir, "*.json").Order(StringComparer.Ordinal).ToArray() : [])
        {
            data.Add(Path.GetFileNameWithoutExtension(f));
        }

        if (data.Count == 0)
        {
            data.Add("(corpus missing)");
        }

        return data;
    }

    /// <summary>The oracle's <c>jdump</c>: indent 1, raw UTF-8, LF, trailing newline.</summary>
    private static string JDump(JsonNode node) => PyJson.Dumps(node, indent: 1, ensureAscii: false) + "\n";

    private static List<string> MeasureLines(string name, string sha)
    {
        var raw = Corpus.Input(Path.Combine(Corpus.Lab, "measure", name), sha);
        return PyText.SplitLines(Encoding.Latin1.GetString(raw));
    }

    [Theory]
    [MemberData(nameof(LogsWithSamples))]
    public void Samples_match_oracle(string name)
    {
        var expectedText = File.ReadAllText(Corpus.Require($"log/samples/{name}.json"));
        var sha = (string)PyJson.Parse(expectedText)!["sha256"]!;
        CorpusFingerprint.RequireFresh(); // pick_map reads the maps
        var lines = MeasureLines(name, sha);

        var vzorky = new JsonArray();
        foreach (var ev in ConsoleLogParser.SamplesFrom(lines, 0))
        {
            var o = SampleJson(ev);
            var (m, mp) = ConsoleLogParser.BaseMaterial(ev.Material!);
            o["base_material"] = new JsonArray(m, mp);
            o["pick_map"] = ConsoleLogParser.PickMap(ev, Maps.Value.LoadLower);
            vzorky.Add(o);
        }

        JDump(new JsonObject { ["soubor"] = name, ["sha256"] = sha, ["vzorky"] = vzorky }).Should().Be(expectedText);
    }

    [Theory]
    [MemberData(nameof(LogsWithSamples))]
    public void Watcher_log_pass_matches_oracle(string name)
    {
        var expectedText = File.ReadAllText(Corpus.Require($"log/step/{name}.json"));
        var sha = (string)Corpus.Json($"log/samples/{name}.json")["sha256"]!;
        var lines = MeasureLines(name, sha);

        JDump(SimulateStep(lines)).Should().Be(expectedText);
    }

    [Theory]
    [MemberData(nameof(SyntheticLogs))]
    public void Synthetic_logs_match_oracle(string name)
    {
        var expectedText = File.ReadAllText(Corpus.Require($"log/umele/{name}.json"));
        var lines = PyText.SplitLines(Encoding.Latin1.GetString(File.ReadAllBytes(Corpus.Require($"log/umele/{name}"))));

        var vzorky = new JsonArray();
        foreach (var ev in ConsoleLogParser.SamplesFrom(lines, 0))
        {
            var o = SampleJson(ev);
            var (m, mp) = ConsoleLogParser.BaseMaterial(ev.Material!);
            o["base_material"] = new JsonArray(m, mp);
            vzorky.Add(o);
        }

        JDump(new JsonObject { ["soubor"] = name, ["vzorky"] = vzorky, ["step"] = SimulateStep(lines) }).Should().Be(expectedText);
    }

    [Fact]
    public void Overview_of_all_logs_matches_oracle()
    {
        foreach (var c in Corpus.Json("log/prehled.json").AsArray())
        {
            var name = (string)c!["soubor"]!;
            var lines = MeasureLines(name, (string)c["sha256"]!);
            lines.Count.Should().Be((int)c["radku"]!, name);
            ConsoleLogParser.SamplesFrom(lines, 0).Count.Should().Be((int)c["vzorku"]!, name);
        }
    }

    [Fact]
    public void Bad_coordinate_raises_like_python_float()
    {
        var act = () => ConsoleLogParser.SamplesFrom([ConsoleLogParser.Marker, "setpos 1.2.3 0 0", "hit material \"a\""], 0);
        act.Should().Throw<FormatException>();
    }

    private static JsonObject SampleJson(F7Sample ev)
    {
        var o = new JsonObject();
        foreach (var k in ev.KeyOrder)
        {
            o[k] = k switch
            {
                "line" => ev.Line,
                "maps" => new JsonArray(ev.Maps.Select(m => (JsonNode?)m).ToArray()),
                "pos" => new JsonArray(ev.Pos!.Select(v => (JsonNode?)v).ToArray()),
                "ang" => new JsonArray(ev.Ang!.Select(v => (JsonNode?)v).ToArray()),
                "material" => ev.Material,
                "shot" => ev.Shot,
                _ => throw new InvalidOperationException(k),
            };
        }

        return o;
    }

    /// <summary>Port of <c>make_corpus.simuluj_step</c>: scenarios A (empty state), B (first start halfway), C (truncate, regrow).</summary>
    private static JsonObject SimulateStep(List<string> lines)
    {
        var res = new JsonObject();
        foreach (var scen in new[] { "A", "B", "C" })
        {
            var recorded = new List<(int Line, string Material)>();
            var state = new JsonObject();
            var lengths = Enumerable.Range(1, lines.Count).ToList();
            if (scen == "B")
            {
                var l0 = lines[..(lines.Count / 2)];
                LogPass.Initialize(state, l0);
                lengths = Enumerable.Range((lines.Count / 2) + 1, lines.Count - (lines.Count / 2)).ToList();
            }

            if (scen == "C")
            {
                lengths.Add(Math.Max(1, lines.Count / 3));
                lengths.Add(lines.Count);
            }

            var kroky = new JsonArray();
            foreach (var n in lengths)
            {
                var before = recorded.Count;
                LogPass.Step(state, lines[..n], ev => recorded.Add((ev.Line, ev.Material!)));
                if (!state.ContainsKey("obrazky"))
                {
                    state["obrazky"] = new JsonObject(); // images part of step() (setdefault)
                }

                if (recorded.Count != before)
                {
                    kroky.Add(new JsonObject
                    {
                        ["radku"] = n,
                        ["nove"] = new JsonArray(recorded.Skip(before)
                            .Select(r => (JsonNode?)new JsonObject { ["line"] = r.Line, ["material"] = r.Material }).ToArray()),
                    });
                }
            }

            res[scen] = new JsonObject { ["kroky"] = kroky, ["stav"] = state.DeepClone() };
        }

        return res;
    }
}
