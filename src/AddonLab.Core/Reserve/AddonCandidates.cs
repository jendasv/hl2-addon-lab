using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using AddonLab.Core.Analysis;
using AddonLab.Core.GameFs;
using AddonLab.Core.Install;
using AddonLab.Core.Preservation;
using AddonLab.Core.Tasks;
using AddonLab.Imaging;
using AddonLab.Imaging.Png;
using AddonLab.Imaging.Vtf;

namespace AddonLab.Core.Reserve;

/// <summary>
/// A workshop addon that has the layer's material (VMT) or its base texture: size, match with the HL2 original
/// (<see cref="AddonCandidates.Rate"/>, rating of <c>tools\rezerva.py</c>; a record of the reserve wins), completeness
/// (every texture its VMT uses exists in the addon or the game) and whether the game shows it now.
/// </summary>
public sealed record AddonCandidate(
    string Id,
    string? Title,
    string Texture,
    int W,
    int H,
    int Hl2W,
    int CurW,
    double? Corr,
    double? Gain,
    string? Verdict,
    bool FromReserve,
    bool Complete,
    IReadOnlyList<string> Missing,
    bool Deployed,
    string? Folder,
    string? Preview);

/// <summary>Files an install copies (normalized <c>materials/…</c> paths of the addon) and textures missing everywhere.</summary>
public sealed record CandidateFiles(IReadOnlyList<string> Files, IReadOnlyList<string> Missing);

/// <summary>
/// Candidates of the dialog "Install from addon" (user 26 Nov): every workshop addon with the layer's material, rated
/// like <c>rezerva.py</c>, with previews <c>kand_&lt;id&gt;_&lt;stem&gt;.png</c> (512 px) and <c>…_2k.png</c> (2048 px) in the
/// task folder. Installing copies the files into <c>custom_src\hd_ws_&lt;id&gt;</c> (<see cref="SurfaceSwitch.InstallFromWorkshopAsync"/>).
/// </summary>
public sealed class AddonCandidates(WorkshopIndex workshop, ReserveIndex reserve, SurfaceSources sources, Func<GameFileSystem> baseFs, PreservingWriter writer)
{
    public const string FolderPrefix = "hd_ws_";
    public const int ThumbSize = 512;
    public const int CompareSize = 2048;

    /// <summary>Verdicts of <c>rezerva.py</c> (data; the UI translates them).</summary>
    public const string Better = ReserveIndex.Better;
    public const string OtherContent = "JINY OBSAH";
    public const string Blurry = "ROZMAZANA";
    public const string NoGain = "NEPRINOS";
    public const string NotInHl2 = "NOVA";
    public const string DecodeError = "CHYBA";

    /// <summary>Texture keys of a VMT (<c>analyze.TEX_KEYS</c>).</summary>
    private static readonly HashSet<string> TexKeys = new(StringComparer.Ordinal)
    {
        "$basetexture", "$basetexture2", "$basetexture3", "$basetexture4", "$bumpmap", "$bumpmap2", "$normalmap",
        "$normalmap2", "$envmap", "$envmapmask", "$envmapmask2", "$detail", "$detail2", "$selfillummask",
        "$selfillumtexture", "$phongexponenttexture", "$phongwarptexture", "$lightwarptexture",
        "$blendmodulatetexture", "$iris", "$corneatexture", "$ambientoccltexture", "$dudvmap", "$refracttexture",
        "$reflecttexture", "$flowmap", "$flow_noise_texture", "$texture2", "$hdrbasetexture", "$hdrcompressedtexture",
        "$hdrcompressedtexture0", "$hdrcompressedtexture1", "$parallaxmap", "$fleshinteriortexture",
        "$fleshbordertexture1d", "$fleshnormaltexture", "$fleshsubsurfacetexture", "$fleshcubetexture",
        "$emissiveblendtexture", "$emissiveblendbasetexture", "$emissiveblendflowtexture", "$displacementmap",
        "$bumpcompress", "$bumpstretch", "$tintmasktexture", "$mraotexture", "$blendmasktexture",
        "$detailtexture", "$lightmap", "$refracttinttexture", "$normalmap_a", "$alphatexture", "$sheenmap",
        "$sheenmapmask", "$basemap", "$specmask",
    };

    /// <summary>Keys the HL2 / SDK 2013 shaders never read: a missing texture there does no harm (<c>install_rezerva.UNUSED_KEYS</c>).</summary>
    private static readonly HashSet<string> UnusedKeys = new(StringComparer.Ordinal) { "$parallaxmap", "$flowmap", "$fallbackmaterial" };

    private static readonly Regex KeyValue = new("\"?(\\$\\w+)\"?\\s+\"?([^\"\\s{}]+)\"?", RegexOptions.CultureInvariant);
    private static readonly Regex NotTex = new(@"^-?[\d.]+$|^\[.*\]$|^\{.*\}$|^(env_cubemap|_rt_.*|\$.*)$", RegexOptions.CultureInvariant);

    private readonly ConcurrentDictionary<string, Rating> _ratings = new(StringComparer.Ordinal);

    public WorkshopIndex Workshop => workshop;

    public static string FolderOf(string id) => FolderPrefix + id;

    /// <summary>Number of candidates (index only, nothing decoded) – shown on the button of the layer detail.</summary>
    public int Count(TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task.Material is { } mat ? workshop.Candidates(mat, SurfaceSources.BaseTexture(task)).Count : 0;
    }

    /// <summary>All candidates of the layer, best first (complete, better, match, size); writes missing thumbnails.</summary>
    public IReadOnlyList<AddonCandidate> List(string taskPath)
    {
        var task = TaskFile.Load(taskPath);
        if (task.Material is not { } mat)
        {
            return [];
        }

        var now = sources.Current(task);
        var folders = sources.Addons();
        var list = new List<AddonCandidate>();
        foreach (var a in workshop.Candidates(mat, SurfaceSources.BaseTexture(task)))
        {
            var files = Files(a, task);
            var r = RateCached(a, task);
            var folder = folders.FirstOrDefault(f => OwnedBy(f, a.Id));
            // the folder of the game's winner is this addon's (hd_ws_<id>, …_<id>), or it holds the same texture
            // (an older install_rezerva.py install into hd_ab_rezerva_lepsi)
            var deployed = now.Kind == InstalledKind.Addon && now.Addon is { } n && (OwnedBy(n, a.Id) || SameTexture(n, a, r.Texture));
            if (deployed && folder is null)
            {
                folder = now.Addon;
            }
            var rec = reserve.For(mat).FirstOrDefault(x => (string?)x["id"] == a.Id);
            var corr = rec is null ? r.Corr : ReserveIndex.Corr(rec);
            var gain = rec?["gain"] is System.Text.Json.Nodes.JsonValue g && g.TryGetValue<double>(out var gd) ? gd : r.Gain;
            list.Add(new AddonCandidate(a.Id, a.Title, r.Texture, r.W, r.H, r.Hl2W, r.CurW, corr, gain, (string?)rec?["verdict"] ?? r.Verdict, rec is not null,
                files.Missing.Count == 0 && files.Files.Count > 0, files.Missing, deployed, folder, Preview(taskPath, task, a, r.Texture, ThumbSize)));
        }

        return list
            .OrderBy(c => !c.Complete)
            .ThenBy(c => VerdictRank(c.Verdict))
            .ThenByDescending(c => c.Corr ?? -1)
            .ThenByDescending(c => (long)c.W * c.H)
            .ThenBy(c => c.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Full path of the candidate's preview (<see cref="ThumbSize"/> or <see cref="CompareSize"/>); null = no readable texture.</summary>
    public string? Preview(string taskPath, string id, int size)
    {
        var task = TaskFile.Load(taskPath);
        if (workshop.Find(id) is not { } a || task.Material is null)
        {
            return null;
        }

        return Preview(taskPath, task, a, RateCached(a, task).Texture, size);
    }

    /// <summary>
    /// The base texture the game shows for the layer now (custom_src winner incl. a phase 4 copy, else the base game) as
    /// <c>nasazeno_&lt;stem&gt;_2k.png</c> in the task folder (at most <see cref="CompareSize"/> px), for comparing a candidate
    /// with what is deployed; rewritten when the texture is newer. Null = no readable texture.
    /// </summary>
    public string? CurrentPreview(string taskPath)
    {
        var task = TaskFile.Load(taskPath);
        if (task.Material is null)
        {
            return null;
        }

        var tex = CurrentTexture(task);
        byte[]? raw = null;
        DateTime stamp;
        if (sources.VtfWinner(tex) is { } addon)
        {
            var path = sources.FilePath(addon, SurfaceSources.VtfRel(tex));
            stamp = File.GetLastWriteTimeUtc(path);
            raw = File.ReadAllBytes(path);
        }
        else if (baseFs().Winner(WorkshopIndex.VtfRel(tex)) is { } w)
        {
            stamp = w.Kind == SourceKind.Vpk ? File.GetLastWriteTimeUtc(w.Path) : DateTime.MinValue;
            raw = w.Read(WorkshopIndex.VtfRel(tex));
        }
        else
        {
            return null;
        }

        var png = Path.Combine(Path.GetDirectoryName(taskPath)!, $"nasazeno_{task.Stem}_2k.png");
        var key = png + ".src";
        try
        {
            // the source can switch between files of the same age (another addon): remember which one the picture is of
            var id = $"{tex}|{raw.Length}|{stamp.Ticks}";
            if (File.Exists(png) && File.Exists(key) && File.ReadAllText(key) == id)
            {
                return png;
            }

            writer.Write(png, PngCodec.EncodeRgb(VtfDecoder.Decode(raw, CompareSize).Image));
            writer.Write(key, System.Text.Encoding.UTF8.GetBytes(id));
            return png;
        }
        catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException or IOException)
        {
            return null;
        }
    }

    /// <summary>
    /// Port of <c>install_rezerva</c>: the addon's VMT of the material + every texture it names that the addon has; without
    /// a VMT the layer's base texture (and bump map). Missing = used textures neither in the addon nor in the game.
    /// </summary>
    public CandidateFiles Files(WorkshopAddon addon, TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(addon);
        ArgumentNullException.ThrowIfNull(task);
        var src = addon.Source;
        var vmt = WorkshopIndex.VmtRel(task.Material ?? string.Empty);
        var files = new List<string>();
        var missing = new List<string>();
        if (src.Files.ContainsKey(vmt))
        {
            files.Add(vmt);
            var text = GamePath.DecodeText(src.Read(vmt));
            foreach (var t in VmtTextures(text, usedOnly: false).Where(src.Files.ContainsKey))
            {
                files.Add(t);
            }

            foreach (var t in VmtTextures(text, usedOnly: true).Where(t => !src.Files.ContainsKey(t) && !InGame(t)))
            {
                missing.Add(t);
            }
        }
        else
        {
            foreach (var t in new[] { SurfaceSources.BaseTexture(task), (string?)task.Root["rozbor"]?["bump"] }.OfType<string>())
            {
                var rel = WorkshopIndex.VtfRel(t);
                if (src.Files.ContainsKey(rel))
                {
                    files.Add(rel);
                }
            }
        }

        return new CandidateFiles(files.Distinct(StringComparer.Ordinal).ToList(), missing.Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>Textures a VMT names (<c>install_rezerva.vmt_textures</c>): comments dropped, values in quotes or not.</summary>
    public static IReadOnlyList<string> VmtTextures(string text, bool usedOnly)
    {
        ArgumentNullException.ThrowIfNull(text);
        var list = new List<string>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Split("//")[0];
            foreach (Match m in KeyValue.Matches(line))
            {
                var k = m.Groups[1].Value.ToLowerInvariant();
                var v = m.Groups[2].Value;
                if (usedOnly && UnusedKeys.Contains(k))
                {
                    continue;
                }

                if (TexKeys.Contains(k) && !NotTex.IsMatch(v.ToLowerInvariant()))
                {
                    list.Add(WorkshopIndex.VtfRel(v));
                }
            }
        }

        return list;
    }

    /// <summary>The folder of custom_src belongs to the workshop addon: <c>hd_ws_&lt;id&gt;</c> or an older <c>…_&lt;id&gt;</c>.</summary>
    public static bool OwnedBy(string folder, string id)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return string.Equals(folder, FolderOf(id), StringComparison.OrdinalIgnoreCase) || folder.EndsWith("_" + id, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// <c>samples.corr</c>: Pearson correlation of all RGB bytes (both 64 px previews, cut to the shorter one); 1.0 for a
    /// flat image.
    /// </summary>
    public static double Corr(RgbImage a, RgbImage c)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(c);
        var n = Math.Min(a.Rgb.Length, c.Rgb.Length);
        if (n == 0)
        {
            return 1.0;
        }

        double mx = 0, my = 0;
        for (var i = 0; i < n; i++)
        {
            mx += a.Rgb[i];
            my += c.Rgb[i];
        }

        mx /= n;
        my /= n;
        double sxy = 0, sxx = 0, syy = 0;
        for (var i = 0; i < n; i++)
        {
            var dx = a.Rgb[i] - mx;
            var dy = c.Rgb[i] - my;
            sxy += dx * dy;
            sxx += dx * dx;
            syy += dy * dy;
        }

        var den = Math.Sqrt(sxx * syy);
        return den != 0 ? sxy / den : 1.0;
    }

    /// <summary><c>samples.sharp</c>: mean horizontal difference of R and G on every other row and pixel pair.</summary>
    public static double Sharp(RgbImage img)
    {
        ArgumentNullException.ThrowIfNull(img);
        double s = 0;
        long n = 0;
        for (var y = 0; y < img.Height; y += 2)
        {
            var r = img.Row(y);
            for (var x = 0; x < (img.Width - 1) * 3; x += 6)
            {
                s += Math.Abs(r[x] - r[x + 3]) + Math.Abs(r[x + 1] - r[x + 4]);
                n++;
            }
        }

        return s / Math.Max(n, 1);
    }

    /// <summary>
    /// Verdict of <c>rezerva.evaluate</c>: match &lt; 0.85 → other content; larger than HL2 but gain &lt; 1.3 → blurry; not
    /// larger than what the game has → no gain; else better.
    /// </summary>
    public static string Verdict(double corr, double gain, int w, int hl2W, int curW) =>
        corr < 0.85 ? OtherContent : w > hl2W && gain < 1.3 ? Blurry : w <= curW ? NoGain : Better;

    private static int VerdictRank(string? v) => v switch
    {
        Better => 0,
        OtherContent => 2,
        DecodeError => 3,
        _ => 1,
    };

    private sealed record Rating(string Texture, int W, int H, int Hl2W, int CurW, double? Corr, double? Gain, string? Verdict);

    private Rating RateCached(WorkshopAddon a, TaskFile task)
    {
        var baseTex = SurfaceSources.BaseTexture(task);
        var curW = CurrentWidth(task);
        var key = $"{a.Id}|{a.Stamp}|{task.Material}|{baseTex}|{curW}";
        return _ratings.GetOrAdd(key, _ => Rate(a, task, baseTex, curW));
    }

    private Rating Rate(WorkshopAddon a, TaskFile task, string baseTex, int curW)
    {
        var src = a.Source;
        var vmt = WorkshopIndex.VmtRel(task.Material ?? string.Empty);
        var tex = src.Files.ContainsKey(vmt) && MaterialAnalyzer.Key(GamePath.DecodeText(src.Read(vmt)), "$basetexture") is { Length: > 0 } b ? b : baseTex;
        var rel = WorkshopIndex.VtfRel(tex);
        if (!src.Files.ContainsKey(rel))
        {
            return new Rating(tex, 0, 0, 0, curW, null, null, null); // VMT only: the texture comes from elsewhere
        }

        var info = VtfHeader.Info(src.ReadHead(rel, 96));
        var hl2Rel = WorkshopIndex.VtfRel(baseTex);
        var o = baseFs().Winner(hl2Rel);
        if (o is null)
        {
            return new Rating(tex, info.W, info.H, 0, curW, null, null, NotInHl2);
        }

        var hl2W = VtfHeader.Info(o.ReadHead(hl2Rel, 96)).W;
        try
        {
            var raw = src.Read(rel);
            var orig = o.Read(hl2Rel);
            var c = Corr(VtfDecoder.Decode(raw, 64).Image, VtfDecoder.Decode(orig, 64).Image);
            var cw = VtfDecoder.Decode(raw, 1024).Image;
            var ow = VtfDecoder.Decode(orig, 1024).Image;
            var so = Sharp(ow);
            var g = so != 0 ? Sharp(cw) * (cw.Width / (double)ow.Width) / so : 9.9;
            c = Math.Round(c, 2, MidpointRounding.ToEven);
            g = Math.Round(g, 2, MidpointRounding.ToEven);
            return new Rating(tex, info.W, info.H, hl2W, curW, c, g, Verdict(c, g, info.W, hl2W, curW));
        }
        catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException or IOException)
        {
            return new Rating(tex, info.W, info.H, hl2W, curW, null, null, DecodeError);
        }
    }

    /// <summary>Width of the base texture the game shows for the layer now (custom_src winner, else the base game).</summary>
    private int CurrentWidth(TaskFile task)
    {
        var tex = CurrentTexture(task);
        if (sources.VtfWinner(tex) is { } addon)
        {
            var path = sources.FilePath(addon, SurfaceSources.VtfRel(tex));
            var head = new byte[96];
            using var f = File.OpenRead(path);
            var n = f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            return VtfHeader.Info(head.AsSpan(0, n)).W;
        }

        var rel = WorkshopIndex.VtfRel(tex);
        return baseFs().Winner(rel) is { } w ? VtfHeader.Info(w.ReadHead(rel, 96)).W : 0;
    }

    /// <summary>The custom_src folder has the addon's texture byte for byte.</summary>
    private bool SameTexture(string folder, WorkshopAddon a, string tex)
    {
        var rel = WorkshopIndex.VtfRel(tex);
        var path = Path.Combine(sources.CustomSrc, folder, rel.Replace('/', Path.DirectorySeparatorChar));
        if (!a.Source.Files.TryGetValue(rel, out var size) || !File.Exists(path) || new FileInfo(path).Length != size)
        {
            return false;
        }

        try
        {
            return File.ReadAllBytes(path).AsSpan().SequenceEqual(a.Source.Read(rel));
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>Base texture name of the VMT the game uses for the layer (custom_src winner, else the layer's base texture).</summary>
    private string CurrentTexture(TaskFile task)
    {
        var mat = task.Material ?? string.Empty;
        var vmtAddon = sources.VmtWinner(mat);
        return vmtAddon is null ? SurfaceSources.BaseTexture(task)
            : SurfaceSources.VmtKey(sources.FilePath(vmtAddon, SurfaceSources.VmtRel(mat)), "$basetexture") ?? SurfaceSources.BaseTexture(task);
    }

    private bool InGame(string rel)
    {
        if (baseFs().Exists(rel))
        {
            return true;
        }

        var file = rel.Replace('/', Path.DirectorySeparatorChar);
        return sources.Addons().Any(a => File.Exists(Path.Combine(sources.CustomSrc, a, file)));
    }

    private string? Preview(string taskPath, TaskFile task, WorkshopAddon a, string tex, int size)
    {
        var rel = WorkshopIndex.VtfRel(tex);
        if (!a.Source.Files.ContainsKey(rel))
        {
            return null;
        }

        var name = size == ThumbSize ? $"kand_{a.Id}_{task.Stem}.png" : $"kand_{a.Id}_{task.Stem}_2k.png";
        var png = Path.Combine(Path.GetDirectoryName(taskPath)!, name);
        var stamp = a.Source.Kind == SourceKind.Vpk ? File.GetLastWriteTimeUtc(a.Source.Path) : Directory.GetLastWriteTimeUtc(a.Source.Path);
        if (File.Exists(png) && File.GetLastWriteTimeUtc(png) >= stamp)
        {
            return png;
        }

        try
        {
            if (!writer.Write(png, PngCodec.EncodeRgb(VtfDecoder.Decode(a.Source.Read(rel), size).Image)).Written)
            {
                File.SetLastWriteTimeUtc(png, DateTime.UtcNow); // same picture: do not decode it again next time
            }

            return png;
        }
        catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException or IOException)
        {
            return null; // an unreadable texture: the tile shows without a picture
        }
    }
}
