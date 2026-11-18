using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Core.GameFs;
using AddonLab.Core.Preservation;
using AddonLab.Core.Py;
using AddonLab.Imaging;
using AddonLab.Imaging.Pbr;
using AddonLab.Imaging.Png;
using AddonLab.Imaging.Vtf;

namespace AddonLab.Core.Surface;

/// <summary>2× upscale of the generator image (oracle: Upscayl ultrasharp-4x -s 2; app: ONNX, F5).</summary>
public interface IUpscaler
{
    Task UpscaleAsync(string input, string output, CancellationToken cancellationToken);
}

/// <summary>
/// Paths of an own-surface run (oracle globals): <paramref name="Root"/> = <c>ROOT</c> (relative <c>src</c> in memory and
/// VMT), <paramref name="Custom"/> = <c>srclib.CUSTOM</c> (<c>0_tex</c>), <paramref name="Dest"/> = output addon,
/// state files in <c>Root\out\</c>, work folder = <paramref name="WorkRoot"/>\<paramref name="WorkPrefix"/><c>&lt;name&gt;</c>.
/// </summary>
public sealed record OwnSurfacePaths(string Root, string Custom, string Dest, string WorkRoot, string WorkPrefix)
{
    public string Memory => Path.Combine(Root, "out", "own_surfaces.json");

    public string ScaleFix => Path.Combine(Root, "out", "scale_fix.json");

    public string Phase4Keep => Path.Combine(Root, "out", "phase4_keep.txt");

    /// <summary>The oracle layout: work in <c>Root\work\own_&lt;name&gt;</c>.</summary>
    public static OwnSurfacePaths Oracle(string root, string custom) =>
        new(root, custom, Path.Combine(custom, "hd_aa_vlastni_povrchy"), Path.Combine(root, "work"), "own_");

    /// <summary>The app layout (spec own-surface.md §6): work in <c>Root\out\app_cache\own\&lt;name&gt;</c>.</summary>
    public static OwnSurfacePaths App(string root, string custom) =>
        new(root, custom, Path.Combine(custom, "hd_aa_vlastni_povrchy"), Path.Combine(root, "out", "app_cache", "own"), "");

    public string WorkDir(string tex) => Path.Combine(WorkRoot, WorkPrefix + tex.Split('/')[^1]);
}

/// <summary>Result: final colour image, whether deploy needs the full <c>scale_fix_update</c>, the processing log.</summary>
public sealed record OwnSurfaceResult(string Color, bool FullScale, string Log, SurfaceOptions Options);

/// <summary>A failed step (oracle <c>RuntimeError</c>); <see cref="Log"/> = output so far.</summary>
public sealed class OwnSurfaceException(string message, string log) : Exception(message)
{
    public string Log { get; } = log;
}

/// <summary>
/// Port of <c>own_surface.py</c> without <c>--nasad</c> (spec own-surface.md §2): image → colour/normal VTF, own VMT,
/// memory, <c>phase4_keep</c>, <c>scale_fix</c>. Output files are moved away through <see cref="Preserve"/> before writing.
/// </summary>
public sealed class OwnSurface(OwnSurfacePaths paths, GameFileSystem baseFs, IUpscaler? upscaler, Preserve preserve, TimeProvider time)
{
    private const string Relief = "0.25";

    /// <summary>
    /// Processes a generator image. <c>keepLayout</c> = the texture has a fixed layout (not seamless in both directions –
    /// <c>rozbor.bezesva</c> false): the edge blend <c>--prolnut*</c> matches the edges in place (<see cref="EdgeMatch"/>)
    /// instead of cropping and rescaling (app addition 18 Nov; false = exactly the oracle).
    /// </summary>
    public async Task<OwnSurfaceResult> RunAsync(string source, string texture, IReadOnlyList<string> args, CancellationToken cancellationToken, bool keepLayout = false)
    {
        ArgumentNullException.ThrowIfNull(texture);
        var log = new StringBuilder();
        try
        {
            return await RunCoreAsync(Path.GetFullPath(source), texture, args, keepLayout, log, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OwnSurfaceException and not OperationCanceledException)
        {
            throw new OwnSurfaceException(ex.Message, log.ToString());
        }
    }

    private async Task<OwnSurfaceResult> RunCoreAsync(string src, string texture, IReadOnlyList<string> args, bool keepLayout, StringBuilder log, CancellationToken ct)
    {
        var t0 = time.GetTimestamp();
        void Print(string s) => log.Append(s).Append('\n');
        void Run(bool quiet, params string[] cmd)
        {
            ct.ThrowIfCancellationRequested();
            var r = PbrTool.Run(cmd);
            if (r.ExitCode != 0)
            {
                var text = r.Error.Length > 0 ? r.Error : r.Output;
                throw new OwnSurfaceException("pbrtool.exe: " + (text.Length > 400 ? text[^400..] : text), log.ToString());
            }

            var o = r.Output.Trim();
            if (!quiet && o.Length > 0)
            {
                Print("  " + o.Replace("\n", "\n  ", StringComparison.Ordinal));
            }
        }

        var tex = texture.Replace('\\', '/').ToLowerInvariant();
        var opts = SurfaceOptions.Parse(args);
        var mem = File.Exists(paths.Memory) ? (JsonObject)PyJson.Parse(File.ReadAllText(paths.Memory, Encoding.UTF8))! : [];
        if (!opts.AnyKnown && mem[tex] is JsonObject remembered)
        {
            opts.UpdateFrom(remembered);
            Print("rozvrzeni z pameti: " + opts.KnownRepr());
        }

        var t = $"materials/{tex}.vtf";
        var hl2 = VtfDecoder.Decode(Winner(t).Read(t), 4096).Image;
        int ow = hl2.Width, oh = hl2.Height;
        var ob = opts.Has("oblast") ? Ints(opts["oblast"]!) : [0, 0, ow, oh];
        var nob = (double)((ob[2] - ob[0]) * (ob[3] - ob[1]));
        var om = new int[3];
        for (var c = 0; c < 3; c++)
        {
            long sum = 0;
            for (var y = ob[1]; y < ob[3]; y++)
            {
                var row = hl2.Row(y);
                for (var x = ob[0]; x < ob[2]; x++)
                {
                    sum += row[(x * 3) + c];
                }
            }

            om[c] = (int)Math.Round(sum / nob, MidpointRounding.ToEven);
        }

        var r = Math.Max(1, 2048 / Math.Max(ow, oh));
        int W = ow * r, H = oh * r;
        var wd = paths.WorkDir(tex);
        Directory.CreateDirectory(wd);
        var head = new byte[24];
        using (var f = File.OpenRead(src))
        {
            f.ReadExactly(head);
        }

        int iw = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(16)),
            ih = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(20));

        if (opts["crop"] == "auto")
        {
            var auto = TilePrep.AutoCrop(src);
            Print(auto.Message);
            opts["crop"] = string.Join(",", auto.Crop.Select(Str));
            opts.Pop("prolnutx");
            opts.Pop("prolnuty");
            opts[auto.Axis == "x" ? "prolnuty" : "prolnutx"] = "96";
        }

        string srcImg;
        if (keepLayout && (opts.Has("prolnutx") || opts.Has("prolnuty")) && !opts.Has("crop"))
        {
            // fixed layout (door, window, trim): match the edges in place – no crop, no rescale, the layout stays (18 Nov)
            var prep = Path.Combine(wd, "tile.png");
            (iw, ih) = EdgeMatch.Match(src, prep, int.Parse(opts.Get("prolnutx", "0"), CultureInfo.InvariantCulture),
                int.Parse(opts.Get("prolnuty", "0"), CultureInfo.InvariantCulture));
            Print($"dlazdice: pevne rozvrzeni – okraje srovnany bez orezu {opts.Get("prolnutx", "0")}/{opts.Get("prolnuty", "0")} px -> {iw}x{ih}");
            srcImg = prep;
        }
        else if (opts.Has("prolnutx") || opts.Has("prolnuty"))
        {
            var crop = opts.Has("crop") && opts["crop"] != "auto" ? Ints(opts["crop"]!) : null;
            var prep = Path.Combine(wd, "tile.png");
            (iw, ih) = TilePrep.Prep(src, prep, crop, int.Parse(opts.Get("prolnutx", "0"), CultureInfo.InvariantCulture),
                int.Parse(opts.Get("prolnuty", "0"), CultureInfo.InvariantCulture));
            Print($"dlazdice: vyrez {TilePrep.ListRepr(crop)}, prolnuti {opts.Get("prolnutx", "0")}/{opts.Get("prolnuty", "0")} px -> {iw}x{ih}");
            srcImg = prep;
        }
        else
        {
            srcImg = src;
        }

        if (int.Parse(opts.Get("opakovat", "1"), CultureInfo.InvariantCulture) > 1)
        {
            var n = int.Parse(opts["opakovat"]!, CultureInfo.InvariantCulture);
            var rep = Path.Combine(wd, "repeat.png");
            (iw, ih) = TilePrep.Repeat(srcImg, rep, n);
            Print($"opakovani {n}x{n} -> {iw}x{ih}");
            srcImg = rep;
        }

        var inp = srcImg;
        if (iw < W || ih < H)
        {
            inp = Path.Combine(wd, "up2.png");
            if (upscaler is null)
            {
                throw new OwnSurfaceException("upscaler: not available", log.ToString());
            }

            await upscaler.UpscaleAsync(srcImg, inp, ct).ConfigureAwait(false);
            Print($"ultrasharp 2x: {iw}x{ih} -> {iw * 2}x{ih * 2}");
        }

        var color = Path.Combine(wd, "color.png");
        var hh = opts.Has("vyska") ? int.Parse(opts["vyska"]!, CultureInfo.InvariantCulture) : H;
        var ww = opts.Has("sirka") ? int.Parse(opts["sirka"]!, CultureInfo.InvariantCulture) : W;
        var cmd = new List<string> { "own", inp, color, Str(ww), Str(hh) };
        if (!opts.Has("bandmean"))
        {
            cmd.Add($"mean={om[0]},{om[1]},{om[2]}");
            if (opts.Has("oblast"))
            {
                cmd.Add("meanrect=" + string.Join(",", ob.Select(v => Str(v * r))));
            }
        }

        if (hh < H)
        {
            cmd.Add($"padbottom={H - hh}");
        }

        if (ww < W)
        {
            cmd.Add($"padright={W - ww}");
        }

        foreach (var k in new[] { "stretch", "remapy", "bandmean", "grid", "gridx", "liny", "blendx" })
        {
            if (opts.Has(k))
            {
                cmd.Add($"{k}={opts[k]}");
            }
        }

        if (opts.Has("crop") && srcImg == src)
        {
            var k = inp != srcImg ? 2 : 1;
            cmd.Add("crop=" + string.Join(",", opts["crop"]!.Split(',').Select(v => Str(int.Parse(v, CultureInfo.InvariantCulture) * k))));
        }

        Run(false, [.. cmd]);
        string nrm = Path.Combine(wd, "normal.png"), rough = Path.Combine(wd, "rough.png");
        var selfArgs = new List<string> { "self", color, nrm, rough };
        var normala = opts.Get("normala", "");
        if (normala.StartsWith("hladka", StringComparison.Ordinal))
        {
            var hp = (normala.Contains('=', StringComparison.Ordinal) ? normala.Split('=', 2)[1] : "4,1").Split(',');
            selfArgs.Add("blur=" + hp[0]);
            selfArgs.Add("sila=" + (hp.Length > 1 ? hp[1] : "0.5"));
        }

        Run(true, [.. selfArgs]);
        var planks = normala == "planks";
        var nrmP = Path.Combine(wd, "normal_planks.png");
        if (planks)
        {
            Run(false, "planks", color, nrmP);
        }

        var v = $"materials/{tex}.vmt";
        var bv = baseFs.Winner(v);
        var hl2Text = bv is not null ? GamePath.DecodeText(bv.Read(v)) : "";
        var hl2Bump = OwnVmt.Hl2Bump(hl2Text);
        var bump = opts.Get("bump", tex + "_normal");
        var shared = hl2Bump is not null && !opts.Has("bump") && hl2Bump != bump;
        if (shared)
        {
            Print($"normala HL2 sdilena ({hl2Bump}) -> vlastni {bump} + vlastni VMT");
        }

        var outC = Path.Combine(paths.Dest, "materials", tex.Replace('/', Path.DirectorySeparatorChar) + ".vtf");
        var outN = Path.Combine(paths.Dest, "materials", bump.Replace('/', Path.DirectorySeparatorChar) + ".vtf");
        var nobump = bv is not null && hl2Bump is null;
        foreach (var p in new[] { outC, outN })
        {
            preserve.MoveAway(p);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        }

        if (planks && opts.Has("relief") && !nobump)
        {
            var baked = Path.Combine(wd, "color_baked.png");
            Run(true, "bake", color, nrmP, "-", baked, opts["relief"]!);
            color = baked;
            Print($"planks: relief {opts["relief"]} zapeceny do barvy (+ normala)");
        }

        if (nobump)
        {
            var baked = Path.Combine(wd, "color_baked.png");
            Run(true, "bake", color, nrm, "-", baked, opts.Get("relief", Relief));
            color = baked;
            Print("HL2 bez $bumpmap (mapa bez bump lightmap) -> relief zapeceny do barvy, VMT bez normaly");
        }

        var alfa = opts["alfa"];
        if (alfa is "hl2" or "sklo")
        {
            var ha = VtfDecoder.DecodeAlpha(Winner(t).Read(t)) ?? throw new InvalidOperationException("'NoneType' object is not subscriptable");
            var grid = new double[ha.Height][];
            for (var y = 0; y < ha.Height; y++)
            {
                var row = ha.Row(y);
                grid[y] = new double[ha.Width];
                for (var x = 0; x < ha.Width; x++)
                {
                    grid[y][x] = row[x * 3];
                }
            }

            var a = OwnAlpha.Bilinear(grid, ha.Width, ha.Height, W, H);
            var crgb = PngCodec.Decode(File.ReadAllBytes(color)).Rgb;
            if (crgb.Width != W || crgb.Height < H)
            {
                throw new InvalidOperationException($"colour {crgb.Width}x{crgb.Height} is not {W}x{H}");
            }

            var inv = alfa == "sklo";
            var rgb = new byte[W * H * 3];
            var alpha = new byte[W * H];
            crgb.Rgb.AsSpan(0, rgb.Length).CopyTo(rgb);
            for (var y = 0; y < H; y++)
            {
                for (var x = 0; x < W; x++)
                {
                    var val = inv ? 255 - a[y][x] : a[y][x];
                    alpha[(y * W) + x] = (byte)Math.Clamp((int)Math.Round(val, MidpointRounding.ToEven), 0, 255);
                }
            }

            var rgba = Path.Combine(wd, "color_rgba.png");
            await File.WriteAllBytesAsync(rgba, PngCodec.EncodeRgba(new RgbImage(W, H, rgb), alpha), ct).ConfigureAwait(false);
            Run(true, "vtf", rgba, outC, "dxt5", "color");
            Print($"barva DXT5 + alfa HL2{(inv ? " obracena" : "")} (maska odlesku, LightmappedGeneric: cerna = leskle)");
        }
        else
        {
            Run(true, "vtf", color, outC, "dxt1", "color");
        }

        var nb = $"materials/{(shared ? hl2Bump : bump)}.vtf";
        var nbWinner = baseFs.Winner(nb);
        var hl2Alpha = nbWinner is not null ? VtfDecoder.DecodeAlpha(nbWinner.Read(nb)) : null;
        if (nobump)
        {
            // no normal
        }
        else if (planks)
        {
            Run(true, "vtf", nrmP, outN, "dxt5", "normal");
            Print("normala: planks (drazky spar/spoju, alfa = maska lesku hran) DXT5");
        }
        else if (hl2Alpha is not null)
        {
            long sum = 0;
            for (var y = 0; y < hl2Alpha.Height; y++)
            {
                var row = hl2Alpha.Row(y);
                for (var x = 0; x < hl2Alpha.Width; x++)
                {
                    sum += row[x * 3];
                }
            }

            var amean = (int)Math.Round(sum / (double)(hl2Alpha.Width * hl2Alpha.Height), MidpointRounding.ToEven);
            var nrmA = Path.Combine(wd, "normal_rgba.png");
            Run(true, "setalpha", nrm, nrmA, Str(amean));
            Run(true, "vtf", nrmA, outN, "dxt5", "normal");
            Print($"normala: alfa = prumer masky lesku HL2 {amean} (DXT5)");
        }
        else
        {
            Run(true, "vtf", nrm, outN, "dxt1", "normal");
        }

        Phase4Keep(t, $"materials/{bump}.vtf", Print);

        var now = time.GetLocalNow();
        var fullScale = true;
        var srcRel = Path.GetRelativePath(paths.Root, src).Replace('\\', '/');
        var pv = Path.Combine(paths.Dest, v.Replace('/', Path.DirectorySeparatorChar));
        if (bv is not null && hl2Bump is not null && opts.Has("meritko"))
        {
            fullScale = false;
            var k = double.Parse(opts["meritko"]!, CultureInfo.InvariantCulture);
            WriteVmt(pv, OwnVmt.WithNormal(hl2Text, tex, bump, srcRel, planks, hl2Alpha is not null, k, opts["odraz"], now));
            DropScaleFix(tex);
            Print($"VMT: vlastni s normalou, meritko {PyFormat.G(k)}, {(opts.Has("odraz") ? "odraz " + opts["odraz"] : "bez odrazu")}");
        }
        else if (bv is not null && (hl2Bump is null || shared))
        {
            fullScale = false;
            WriteVmt(pv, OwnVmt.FromHl2(hl2Text, nobump ? null : bump, r, now));
            DropScaleFix(tex);
            Print($"VMT: vlastni {(nobump ? "bez normaly (relief v barve)" : "s normalou")}, meritko {r}");
        }
        else
        {
            var sf = File.Exists(paths.ScaleFix) ? (JsonArray)PyJson.Parse(File.ReadAllText(paths.ScaleFix, Encoding.UTF8))! : [];
            var mine = sf.Where(x => x is JsonObject o && o["tex"] is JsonValue tv && tv.TryGetValue<string>(out var s) && s == t).ToList();
            if (mine.Count > 0 && mine.All(x => x!["w"] is JsonValue wv && wv.TryGetValue<double>(out var width) && width == W))
            {
                fullScale = false;
            }

            Print("VMT: z 0_fixes (HL2 ma normalu) – " + (!fullScale ? "meritko beze zmeny" : "prepocet meritek"));
        }

        var record = new JsonObject();
        foreach (var k in SurfaceOptions.Known)
        {
            if (opts.Has(k))
            {
                record[k] = opts[k];
            }
        }

        record["src"] = srcRel;
        record["date"] = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        mem[tex] = record;
        WriteJson(paths.Memory, mem, ensureAscii: false);
        Print($"obraz hotov za {Seconds(t0)} s: {color}");
        Print($"celkem {Seconds(t0)} s");
        return new OwnSurfaceResult(color, fullScale, log.ToString(), opts);
    }

    private Source Winner(string rel) =>
        baseFs.Winner(rel) ?? throw new FileNotFoundException($"'NoneType' object has no attribute 'read' ({rel})", rel);

    /// <summary>Step 14: <c>0_tex</c> copy away, path into <c>phase4_keep.txt</c> (CRLF, text-mode append).</summary>
    private void Phase4Keep(string t, string bumpVtf, Action<string> print)
    {
        var raw = File.ReadAllText(paths.Phase4Keep, Encoding.UTF8);
        var kt = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        foreach (var rel in new[] { t, bumpVtf }.Distinct(StringComparer.Ordinal))
        {
            var cp = Path.Combine(paths.Custom, "0_tex", rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(cp))
            {
                preserve.MoveAway(cp);
                print($"0_tex: zmensena kopie {rel} odsunuta (vyhravala by)");
            }

            if (!kt.Contains(rel, StringComparison.Ordinal))
            {
                var add = (kt.EndsWith('\n') ? "" : "\n") + rel + "\n";
                File.AppendAllText(paths.Phase4Keep, add.Replace("\n", "\r\n", StringComparison.Ordinal), new UTF8Encoding(false));
                kt += "\n" + rel + "\n";
            }
        }
    }

    private void WriteVmt(string path, string text)
    {
        var bytes = OwnVmt.Latin1(text);
        preserve.MoveAway(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>Removes records of <paramref name="tex"/> from <c>scale_fix.json</c> (rewritten only when something changed).</summary>
    private void DropScaleFix(string tex)
    {
        var sf = (JsonArray)PyJson.Parse(File.ReadAllText(paths.ScaleFix, Encoding.UTF8))!;
        var keep = new JsonArray();
        var removed = false;
        foreach (var x in sf.ToList())
        {
            sf.Remove(x);
            if (x is JsonObject o && o["material"] is JsonValue mv && mv.TryGetValue<string>(out var m) && m == tex)
            {
                removed = true;
            }
            else
            {
                keep.Add(x);
            }
        }

        if (removed)
        {
            WriteJson(paths.ScaleFix, keep, ensureAscii: true);
        }
    }

    /// <summary><c>json.dump(obj, open(p, "w", encoding="utf-8"), indent=1)</c> – text mode on Windows → CRLF, no final newline.</summary>
    private static void WriteJson(string path, JsonNode node, bool ensureAscii)
    {
        var text = PyJson.Dumps(node, indent: 1, ensureAscii: ensureAscii).Replace("\n", "\r\n", StringComparison.Ordinal);
        File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));
    }

    private string Seconds(long t0) =>
        Math.Round(time.GetElapsedTime(t0).TotalSeconds, MidpointRounding.ToEven).ToString("0", CultureInfo.InvariantCulture);

    private static int[] Ints(string s) => [.. s.Split(',').Select(v => int.Parse(v, CultureInfo.InvariantCulture))];

    private static string Str(int v) => v.ToString(CultureInfo.InvariantCulture);
}
