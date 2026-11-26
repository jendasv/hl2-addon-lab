using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AddonLab.Core.Analysis;
using AddonLab.Core.Bsp;
using AddonLab.Core.Events;
using AddonLab.Core.GameFs;
using AddonLab.Core.Preservation;
using AddonLab.Core.Prompts;
using AddonLab.Core.Py;
using AddonLab.Core.Reserve;
using AddonLab.Core.Watch;
using AddonLab.Imaging.Png;
using AddonLab.Imaging.Vtf;

namespace AddonLab.Core.Tasks;

/// <summary>Folders used by <see cref="TaskMaker"/> (oracle globals <c>UKOLY</c>, <c>SURF</c>, <c>SHOTS</c>).</summary>
public sealed record TaskPaths(string TasksRoot, string SurfacesRoot, string ShotsDir);

/// <summary>Input of <c>make_task</c>: an F7 sample or a manual task (<c>povrch.py ukol</c>).</summary>
public sealed record TaskRequest(string Material, IReadOnlyList<string> Maps, IReadOnlyList<double> Pos, bool PosIsInteger,
    IReadOnlyList<double>? Ang, string? Shot)
{
    public static TaskRequest FromSample(F7Sample ev)
    {
        ArgumentNullException.ThrowIfNull(ev);
        return new(ev.Material ?? throw new ArgumentException("Sample without material.", nameof(ev)), ev.Maps,
            ev.Pos ?? throw new ArgumentException("Sample without position.", nameof(ev)), false, ev.Ang, ev.Shot);
    }

    /// <summary>Manual task: position <c>[0, 0, 0]</c> (ints), no angles → no ray.</summary>
    public static TaskRequest Manual(string material, string? map) =>
        new(material, map is null ? [] : [map], [0, 0, 0], true, null, null);

    internal F7Sample AsSample() => new() { Line = -1, Maps = Maps, Material = Material };
}

/// <summary>
/// Port of <c>povrch.make_task(ev)</c> (spec tasks.md §2): one sample = one folder with layers, PNGs, task JSONs and
/// prompt.txt; existing layers only get the sample. Every overwrite goes through <see cref="PreservingWriter"/>;
/// prompt.txt is only appended to.
/// </summary>
public sealed partial class TaskMaker(
    TaskPaths paths,
    GameFileSystem game,
    GameFileSystem baseFs,
    MapFiles maps,
    ReserveIndex reserve,
    PromptTemplate template,
    PreservingWriter writer,
    TimeProvider time,
    IEventBus events,
    bool oracle = false)
{
    /// <summary>
    /// A crosshair material counts as hit when it lies on the view ray at most this far behind the first hit (units).
    /// </summary>
    public const double CrosshairSlack = 16.0;

    /// <summary>
    /// Ray origin above <c>getpos</c>: the oracle (<c>povrch.py</c>) adds <see cref="BspMap.Eye"/>, but <c>getpos</c>
    /// already prints the eye position (verified 19 Nov, d2_coast_07: the floor is exactly 64 below <c>getpos</c>).
    /// The app (<c>oracle</c> false) starts at <c>getpos</c> and prefers the ray hit over <c>mat_crosshair</c>.
    /// </summary>
    private double EyeAbovePos => oracle ? BspMap.Eye : 0.0;

    private readonly MaterialAnalyzer _analyzer = new(game, baseFs);
    private readonly Dictionary<string, BspMap> _bsp = new(StringComparer.Ordinal);

    [GeneratedRegex("[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex StemChars();

    /// <summary>Layer stem: <c>re.sub(r"[^a-z0-9]+", "_", mat.split("/")[-1])</c>.</summary>
    public static string StemOf(string material) => StemChars().Replace(material.Split('/')[^1], "_");

    /// <summary>Folder of a sample: crosshair material with <c>/</c> → <c>_</c>.</summary>
    public string FolderOf(string baseMaterial) => Path.Combine(paths.TasksRoot, baseMaterial.Replace('/', '_'));

    /// <summary>Creates or extends the task folder; returns the folder.</summary>
    public string Make(TaskRequest ev)
    {
        ArgumentNullException.ThrowIfNull(ev);
        var mat0 = ConsoleLogParser.BaseMaterial(ev.Material).Material;
        var mp = ConsoleLogParser.PickMap(ev.AsSample(), maps.LoadLower);
        var bsp = mp is null ? null : Bsp(mp);
        var eye = new Vec3(ev.Pos[0], ev.Pos[1], ev.Pos[2] + EyeAbovePos);
        var hits = new List<RayHit>();
        var okoli = new List<RayHit>();
        var hasAng = ev.Ang is { Count: > 0 };
        if (bsp is not null && hasAng)
        {
            var (center, near) = bsp.Cone(eye, ev.Ang!);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var h in center)
            {
                if (seen.Add(h.Material))
                {
                    hits.Add(h);
                }

                if (hits.Count >= 4)
                {
                    break;
                }
            }

            var first = hits.Count > 0 ? hits[0].Material : null;
            okoli = near.Where(kv => kv.Key != first).Select(kv => kv.Value).ToList();
        }

        if (!oracle && hits.Count > 0 && !hits.Any(h => h.Material == mat0 && h.Distance <= hits[0].Distance + CrosshairSlack))
        {
            var ray = ConsoleLogParser.BaseMaterial(hits[0].Material).Material;
            if (ray != mat0)
            {
                events.Publish(new CrosshairCorrected(mat0, ray, hits[0].Distance));
                mat0 = ray;
            }
        }

        // our map edit (tools\bsp_rename.py: woodfloor005a → 005n/005r…) has no HL2 texture: the same ray in the HL2 map
        // (same geometry, original names) gives the material it was made from
        if (!oracle && mp is not null && hasAng && _analyzer.Analyze(mat0).Hl2Size is null && BaseBsp(mp) is { } baseMap)
        {
            var orig = baseMap.Cone(eye, ev.Ang!).Center.Select(h => ConsoleLogParser.BaseMaterial(h.Material).Material).FirstOrDefault();
            if (orig is not null && orig != mat0 && _analyzer.Analyze(orig).Hl2Size is not null)
            {
                events.Publish(new RenamedMaterialResolved(mat0, orig, mp));
                mat0 = orig;
            }
        }

        okoli = hits.Concat(okoli).Where(h => h.Material != mat0).ToList();
        okoli = okoli.Where((h, i) => !okoli.Take(i).Any(x => x.Material == h.Material)).ToList();

        var mats = new List<string> { mat0 };
        var prek = new List<string>();
        if (bsp is not null && hits.Count > 0 && hasAng)
        {
            var dv = BspMap.ViewDir(ev.Ang![0], ev.Ang[1]);
            var t = hits[0].Distance;
            prek = bsp.OverlaysAt(new Vec3(eye.X + (dv.X * t), eye.Y + (dv.Y * t), eye.Z + (dv.Z * t)));
        }

        if (prek.Count > 0)
        {
            events.Publish(new OverlayFound(mat0, prek));
            mats = [.. prek, mat0];
        }

        var a0 = _analyzer.Analyze(mat0);
        var blend = a0.IsBlend;
        if (blend)
        {
            mats = [.. prek, a0.BaseTexture!, a0.BaseTexture2!];
            events.Publish(new BlendFound(mat0, mats));
        }

        var d = FolderOf(mat0);
        Directory.CreateDirectory(d);
        var shotName = ev.Shot ?? NewestShot();
        var shot = shotName is not null ? Path.Combine(paths.ShotsDir, shotName) : null;
        shot = shot is not null && File.Exists(shot) ? shot : null;
        var now = time.GetLocalNow();
        var vz = new JsonObject
        {
            ["pos"] = PosJson(ev),
            ["ang"] = AngJson(ev),
            ["datum"] = Strftime(now, "yyyy-MM-dd HH:mm:ss"),
        };
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in TaskFile.Discover(paths.TasksRoot))
        {
            if (TaskFile.Load(p).Material is { } m)
            {
                known[m] = p;
            }
        }

        var sections = new List<List<string>>();
        var nove = new List<string>();
        var stare = new List<(string Mat, string? State, string Dir)>();
        foreach (var mat in mats)
        {
            var a = _analyzer.Analyze(mat);
            var stem = StemOf(mat);
            if (known.TryGetValue(mat, out var uj) && ev.Ang is not null)
            {
                var u = TaskFile.Load(uj);
                u.AddSample(vz.DeepClone().AsObject());
                u.Save(uj, writer);
                var dd = Path.GetDirectoryName(uj)!;
                if (shot is not null)
                {
                    writer.Write(Path.Combine(dd, $"screen_{Strftime(now, "HHmmss")}.jpg"), File.ReadAllBytes(shot));
                }

                stare.Add((mat, u.StateText, dd));
                continue;
            }

            var taskPath = Path.Combine(d, $"ukol_{stem}.json");
            if (File.Exists(taskPath) && TaskFile.Load(taskPath).Material is { } other && other != mat)
            {
                events.Publish(new TaskStemCollision(mat, other, taskPath));
                continue;
            }

            double? nz = hits.Concat(okoli).Where(h => h.Material == mat).Select(h => (double?)h.Normal.Z).FirstOrDefault();
            if (prek.Contains(mat) && hits.Count > 0)
            {
                nz = hits[0].Normal.Z; // the overlay lies on the hit face
            }

            if (a.BaseTexture is { Length: > 0 } basetex)
            {
                var t = $"materials/{basetex}.vtf";
                foreach (var (fs, lab) in new[] { (baseFs, "hl2"), (game, "hra") })
                {
                    if (fs.Winner(t) is { } w)
                    {
                        var img = VtfDecoder.Decode(w.Read(t), 1024).Image;
                        writer.Write(Path.Combine(d, $"{lab}_{stem}.png"), PngCodec.EncodeRgb(img));
                    }
                }
            }

            if (a.Hl2Size is null)
            {
                events.Publish(new LayerWithoutHl2Texture(mat, a.Error ?? "?"));
                continue;
            }

            var recipe = Recipe.From(a, nz);
            var draft = template.Build(a, recipe);
            var cmd = $"own_surface.py surfaces/{stem}_01.png {mat} {string.Join(" ", recipe.Options)} --nasad";
            var role = prek.Contains(mat) ? $"PŘEKRYV (kreslí se přes podklad {mat0})"
                : blend ? string.Create(CultureInfo.InvariantCulture, $"textura {mats.IndexOf(mat) + 1 - prek.Count} prolínacího {mat0}")
                : "povrch";
            var u2 = new JsonObject
            {
                ["material"] = mat,
                ["mapa"] = mp,
                ["role"] = role,
                ["prolinaci"] = blend ? mat0 : null,
                ["pos"] = PosJson(ev),
                ["ang"] = AngJson(ev),
                ["crosshair"] = mat0,
                ["paprsek"] = HitsJson(hits),
                ["okoli"] = HitsJson(okoli),
                ["rozbor"] = a.Json.DeepClone(),
                ["volby"] = new JsonArray(recipe.Options.Select(o => (JsonNode?)o).ToArray()),
                ["soubor"] = stem,
                ["datum"] = Strftime(now, "yyyy-MM-dd HH:mm"),
                ["stav"] = TaskState.WaitingForImageText,
                ["vzorky"] = new JsonArray(vz.DeepClone()),
            };
            TaskFile.From(u2).Save(taskPath, writer);

            var (x0, y0, x1, y1) = a.Used;
            var rz = reserve.Sorted(mat);
            if (rz.Count > 0)
            {
                events.Publish(new ReserveCandidates(mat, rz.Take(3)
                    .Select(x => new ReserveCandidate((string)x["id"]!, (string?)x["verdict"], ReserveIndex.Corr(x))).ToList()));
            }

            var sec = new List<string> { PromptFile.LayerRule, $"VRSTVA {sections.Count + 1}: {mat} – {role}", PromptFile.LayerRule, string.Empty };
            if (rz.Count > 0)
            {
                sec.Add("REZERVA (pravidlo: nejdřív addony – před generováním zkontrolovat):");
                sec.AddRange(rz.Take(3).Select(x =>
                    $"  addon {(string)x["id"]!}: {PyStr.Str(x["w"])}x{PyStr.Str(x["h"])}, {PyStr.Str(x["verdict"])} (shoda s HL2 {PyStr.Str(x["corr"])}, "
                    + $"zisk detailu {PyStr.Str(x["gain"])}) -> python tools\\install_rezerva.py {(string)x["id"]!} hd_ab_rezerva_lepsi --material={mat}"));
                sec.Add(string.Empty);
            }

            var (hw, hh) = a.Hl2Size.Value;
            sec.AddRange(
            [
                "PROMPT", string.Empty, draft.Text.Replace("\n", "\n\n", StringComparison.Ordinal), string.Empty,
                "Negativně: " + draft.Negative, string.Empty,
                $"Přilož do generátoru: {Path.Combine(d, $"hl2_{stem}.png")} (rozvržení originálu)",
                $"Ve hře teď: {Path.Combine(d, $"hra_{stem}.png")}",
                $"Ulož jako: {Path.Combine(paths.SurfacesRoot, stem + "_01.png")} (poměr {draft.Ratio}, aspoň 2048 px)", string.Empty,
                string.Create(CultureInfo.InvariantCulture,
                    $"HL2 textura {hw}x{hh}, využito {x0},{y0}–{x1},{y1}, {(a.Seamless ? "bezešvá" : a.SeamlessAxis switch { "x" => "bezešvá jen vodorovně (L/P)", "y" => "bezešvá jen svisle (H/D)", _ => "není bezešvá" })}, struktura {a.Structure}"
                    + $"{(string.IsNullOrEmpty(a.Bump) ? string.Empty : ", normála")}; ve hře teď {PyStr.Str(a.Json["hra"])} {PyStr.Str(a.Json["hra_rozmer"])}"),
                "Zpracování (spustí se samo, když hlídač běží): " + cmd, string.Empty,
            ]);
            sections.Add(sec);
            nove.Add(mat);
        }

        var screen = Path.Combine(d, "screen.jpg");
        if (shot is not null && (nove.Count > 0 || !File.Exists(screen)))
        {
            writer.Write(screen, File.ReadAllBytes(shot));
        }

        foreach (var (m, st, dd) in stare)
        {
            events.Publish(new SampleAppended(m, st, dd));
        }

        if (sections.Count == 0)
        {
            return d;
        }

        var n = sections.Count;
        var head = new List<string>
        {
            string.Create(CultureInfo.InvariantCulture, $"Vzorek: {mat0} – mapa {mp ?? "None"}, {n} {(n == 1 ? "vrstva" : n < 5 ? "vrstvy" : "vrstev")}"),
            $"Pozice: setpos {PyFormat.Fixed(ev.Pos[0], 0)} {PyFormat.Fixed(ev.Pos[1], 0)} {PyFormat.Fixed(ev.Pos[2], 0)}"
                + (hasAng ? $"; setang {PyFormat.Fixed(ev.Ang![0], 0)} {PyFormat.Fixed(ev.Ang[1], 0)} 0" : string.Empty),
            $"Screenshot: {screen}",
        };
        if (stare.Count > 0)
        {
            head.Add("Už rozpracované vrstvy (nový prompt se nedělá): " + string.Join(", ", stare.Select(s => $"{s.Mat} ({s.State ?? "None"}, {s.Dir})")));
        }

        head.Add(string.Empty);
        var tail = new List<string>
        {
            PromptFile.FooterRule,
            "Zásahy paprsku (od nejbližšího): " + Listing(hits, "-"),
            "Jiné povrchy v okolí zaměřovače (±10°, pozor na malé plochy před zdí): " + Listing(okoli, "nic jiného"),
            $"Jiný povrch: python app\\legacy\\povrch.py ukol <material> --mapa={mp ?? "None"}",
        };
        var pt = Path.Combine(d, "prompt.txt");
        if (File.Exists(pt))
        {
            // The folder already has a prompt (other layers, refined by Claude) → append only, never rewrite.
            var pf = PromptFile.Load(pt);
            var k = PromptFile.Lines(pf.Text).Count(l => l.Content.StartsWith(PromptFile.LayerPrefix, StringComparison.Ordinal));
            var add = new List<string> { string.Empty, PromptFile.SampleRule, $"DALŠÍ VZOREK {Strftime(now, "dd. MM. HH:mm")}: {head[1]}" };
            foreach (var sec in sections)
            {
                k++;
                sec[1] = string.Create(CultureInfo.InvariantCulture, $"VRSTVA {k}") + sec[1][sec[1].IndexOf(':', StringComparison.Ordinal)..];
                add.AddRange(sec);
            }

            add.AddRange(tail);
            pf.AppendLines(add.SelectMany(l => l.Split('\n')));
            writer.Write(pt, pf.ToBytes());
        }
        else
        {
            var text = string.Join("\n", head.Concat(sections.SelectMany(s => s)).Concat(tail)) + "\n";
            writer.Write(pt, PyText.Encode(text, PyText.Utf8Bom));
        }

        events.Publish(new TaskCreated(mat0, mp, nove, pt));
        return d;
    }

    private readonly MapFiles _baseMaps = new(baseFs, baseFs);
    private readonly Dictionary<string, BspMap?> _baseBsp = new(StringComparer.Ordinal);

    /// <summary>
    /// The map our <c>0_fixes</c> copy was made from: the first game provider that is not <c>0_fixes</c>
    /// (<c>tools\bsp_rename.py game_bsp</c> – an addon may ship its own recompiled map with different geometry,
    /// 25 Nov: d1_trainstation_01 from zz_merged, plasterceiling008s), else the HL2 original.
    /// </summary>
    private BspMap? BaseBsp(string map)
    {
        if (!_baseBsp.TryGetValue(map, out var b))
        {
            var rel = $"maps/{map}.bsp";
            var src = game.Providers(rel).FirstOrDefault(s => !string.Equals(s.Label, "0_fixes", StringComparison.OrdinalIgnoreCase));
            var raw = src is not null ? src.Read(rel) : _baseMaps.Load(map);
            b = raw is not null ? new BspMap(raw, oracle) : null;
            _baseBsp[map] = b;
        }

        return b;
    }

    private BspMap? Bsp(string map)
    {
        if (_bsp.TryGetValue(map, out var b))
        {
            return b;
        }

        var raw = maps.Load(map);
        return raw is null ? null : _bsp[map] = new BspMap(raw, oracle);
    }

    /// <summary>Newest <c>*.jpg</c> in the screenshot folder younger than 120 s (tie: first in folder order).</summary>
    private string? NewestShot()
    {
        if (!Directory.Exists(paths.ShotsDir))
        {
            return null;
        }

        var now = time.GetUtcNow().UtcDateTime;
        string? best = null;
        var bestTime = DateTime.MinValue;
        foreach (var f in Directory.GetFiles(paths.ShotsDir).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var m = File.GetLastWriteTimeUtc(f);
            if ((now - m).TotalSeconds < 120 && (best is null || m > bestTime))
            {
                (best, bestTime) = (f, m);
            }
        }

        return best is null ? null : Path.GetFileName(best);
    }

    private static string Listing(List<RayHit> hits, string empty) =>
        hits.Count == 0 ? empty : string.Join(", ", hits.Select(h => $"{h.Material} ({PyFormat.Fixed(h.Distance, 0)})"));

    private static JsonArray HitsJson(IEnumerable<RayHit> hits) => new(hits.Select(h => (JsonNode?)new JsonObject
    {
        ["vzdalenost"] = h.Distance,
        ["material"] = h.Material,
        ["normala"] = new JsonArray(h.Normal.X, h.Normal.Y, h.Normal.Z),
    }).ToArray());

    private static JsonArray PosJson(TaskRequest ev) => ev.PosIsInteger
        ? new JsonArray(ev.Pos.Select(p => (JsonNode?)(long)p).ToArray())
        : new JsonArray(ev.Pos.Select(p => (JsonNode?)p).ToArray());

    private static JsonArray? AngJson(TaskRequest ev) => ev.Ang is null ? null : new JsonArray(ev.Ang.Select(p => (JsonNode?)p).ToArray());

    private static string Strftime(DateTimeOffset t, string format) => t.ToString(format, CultureInfo.InvariantCulture);
}
