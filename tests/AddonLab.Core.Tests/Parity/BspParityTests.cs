using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Core.Bsp;
using AddonLab.Core.GameFs;
using AddonLab.Core.Py;
using AddonLab.Core.Watch;

namespace AddonLab.Core.Tests.Parity;

/// <summary>Corpus <c>bsp\</c>: map faces, rays, cone, overlays and F7 samples – compared as whole files.</summary>
[Trait(Corpus.Category, Corpus.Parity)]
public sealed class BspParityTests
{
    private static readonly Lazy<MapFiles> Maps = new(() =>
    {
        var layout = GameLayout.Default;
        var b = layout.BaseSources();
        return new MapFiles(layout.GameFs(b), layout.BaseFs(b));
    });

    public static TheoryData<string> MapNames() =>
        ["d2_coast_07", "d1_trainstation_01", "d1_canals_01", "d3_c17_01"];

    private static string JDump(JsonNode node) => PyJson.Dumps(node, indent: 1, ensureAscii: false) + "\n";

    private static JsonArray Arr(params double[] v) => new(v.Select(x => (JsonNode?)x).ToArray());

    private static JsonArray Arr(Vec3 v) => Arr(v.X, v.Y, v.Z);

    private static JsonArray HitJson(RayHit h) => new(h.Distance, h.Material, Arr(h.Normal));

    private static BspMap Load(string map)
    {
        CorpusFingerprint.RequireFresh();
        var raw = Maps.Value.Load(map);
        Assert.SkipWhen(raw is null, $"Map {map} not found in the game.");
        return new BspMap(raw!, oracle: true);
    }

    private static string FacesText(BspMap bsp)
    {
        var fl = new JsonArray();
        foreach (var f in bsp.Faces)
        {
            fl.Add(new JsonArray(Arr(f.Normal), f.Dist, new JsonArray(f.Points.Select(p => (JsonNode?)Arr(p)).ToArray()), f.Material));
        }

        return PyJson.Dumps(fl, indent: null, ensureAscii: false) + "\n";
    }

    [Theory]
    [MemberData(nameof(MapNames))]
    public void Faces_match_oracle(string map)
    {
        var expected = File.ReadAllText(Corpus.Require($"bsp/{map}_faces.json"), Encoding.UTF8);
        var bsp = Load(map);

        // The oracle wrote the file in Windows text mode (open(..., "w")): the final LF became CRLF.
        // faces_sha256 in *_rays.json is computed from the LF text and is checked in the rays test.
        (FacesText(bsp)[..^1] + "\r\n").Should().Be(expected);
    }

    [Theory]
    [MemberData(nameof(MapNames))]
    public void Rays_cone_and_overlays_match_oracle(string map)
    {
        var expectedText = File.ReadAllText(Corpus.Require($"bsp/{map}_rays.json"), Encoding.UTF8);
        var expected = PyJson.Parse(expectedText)!;
        var bsp = Load(map);
        var raw = Maps.Value.Load(map)!;
        var facesText = FacesText(bsp);

        var paprsky = new JsonArray();
        foreach (var r in expected["paprsky"]!.AsArray())
        {
            // eye and angles come from the oracle's seeded random generator – taken from the corpus.
            var e = r!["eye"]!.AsArray().Select(x => (double)x!).ToArray();
            var a = r["ang"]!.AsArray().Select(x => (double)x!).ToArray();
            var eye = new Vec3(e[0], e[1], e[2]);
            var vd = BspMap.ViewDir(a[0], a[1]);
            var (center, near) = bsp.Cone(eye, a);
            JsonNode? hp = null;
            var overlays = new JsonArray();
            if (center.Count > 0)
            {
                var p = new Vec3(eye.X + (vd.X * center[0].Distance), eye.Y + (vd.Y * center[0].Distance), eye.Z + (vd.Z * center[0].Distance));
                hp = Arr(p);
                overlays = new JsonArray(bsp.OverlaysAt(p).Select(m => (JsonNode?)m).ToArray());
            }

            paprsky.Add(new JsonObject
            {
                ["face"] = (int)r["face"]!,
                ["eye"] = Arr(e),
                ["ang"] = Arr(a),
                ["view_dir"] = Arr(vd),
                ["face_ray"] = new JsonArray(bsp.FaceRay(eye, vd).Take(8).Select(h => (JsonNode?)HitJson(h)).ToArray()),
                ["center"] = new JsonArray(center.Take(8).Select(h => (JsonNode?)HitJson(h)).ToArray()),
                ["near"] = NearJson(near),
                ["hit_point"] = hp,
                ["overlays"] = overlays,
            });
        }

        var ov = bsp.Lump(45);
        var ovs = new JsonArray();
        for (var k = 0; k < Math.Min(40, ov.Length / 352); k++)
        {
            var o = ov[(k * 352)..];
            double[] org = [F(o, 328), F(o, 332), F(o, 336)];
            double[] nrm = [F(o, 340), F(o, 344), F(o, 348)];
            foreach (var posun in new[] { 0.0, 15.0, 17.0 })
            {
                var p = new Vec3(org[0] + (nrm[0] * posun), org[1] + (nrm[1] * posun), org[2] + (nrm[2] * posun));
                ovs.Add(new JsonObject
                {
                    ["overlay"] = k,
                    ["posun"] = posun,
                    ["p"] = Arr(p),
                    ["overlays"] = new JsonArray(bsp.OverlaysAt(p).Select(m => (JsonNode?)m).ToArray()),
                });
            }
        }

        var actual = new JsonObject
        {
            ["mapa"] = map,
            ["bsp_sha256"] = Corpus.Sha256(raw),
            ["faces"] = bsp.Faces.Count,
            ["faces_sha256"] = Corpus.Sha256(Encoding.UTF8.GetBytes(facesText)),
            ["paprsky"] = paprsky,
            ["prekryvy"] = ovs,
        };
        JDump(actual).Should().Be(expectedText);
    }

    [Fact]
    public void F7_samples_match_oracle()
    {
        var expectedText = File.ReadAllText(Corpus.Require("bsp/vzorky_f7.json"), Encoding.UTF8);
        CorpusFingerprint.RequireFresh();
        var logs = Corpus.Json("log/prehled.json").AsArray()
            .Select(c => ((string)c!["soubor"]!, (string)c["sha256"]!))
            .OrderBy(c => c.Item1, StringComparer.Ordinal);

        var vz = new JsonArray();
        foreach (var (name, sha) in logs)
        {
            var lines = PyText.SplitLines(Encoding.Latin1.GetString(Corpus.Input(Path.Combine(Corpus.Lab, "measure", name), sha)));
            foreach (var ev in ConsoleLogParser.SamplesFrom(lines, 0))
            {
                var mp = ConsoleLogParser.PickMap(ev, Maps.Value.LoadLower);
                var raw = mp is null ? null : Maps.Value.Load(mp);
                var r = new JsonObject { ["log"] = name, ["line"] = ev.Line, ["material"] = ev.Material, ["mapa"] = mp };
                if (raw is not null && ev.Ang is not null)
                {
                    var bsp = new BspMap(raw, oracle: true);
                    var eye = new Vec3(ev.Pos![0], ev.Pos[1], ev.Pos[2] + BspMap.Eye);
                    var (center, near) = bsp.Cone(eye, ev.Ang);
                    r["center"] = new JsonArray(center.Take(8).Select(h => (JsonNode?)HitJson(h)).ToArray());
                    r["near"] = NearJson(near);
                    if (center.Count > 0)
                    {
                        var vd = BspMap.ViewDir(ev.Ang[0], ev.Ang[1]);
                        var hp = new Vec3(eye.X + (vd.X * center[0].Distance), eye.Y + (vd.Y * center[0].Distance), eye.Z + (vd.Z * center[0].Distance));
                        r["hit_point"] = Arr(hp);
                        r["overlays"] = new JsonArray(bsp.OverlaysAt(hp).Select(m => (JsonNode?)m).ToArray());
                    }
                }

                vz.Add(r);
            }
        }

        JDump(vz).Should().Be(expectedText);
    }

    private static JsonObject NearJson(List<KeyValuePair<string, RayHit>> near)
    {
        var o = new JsonObject();
        foreach (var (k, v) in near)
        {
            o[k] = HitJson(v);
        }

        return o;
    }

    private static double F(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadSingleLittleEndian(b[offset..]);
}
