using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using AddonLab.Core.Install;
using AddonLab.Core.Tasks;
using AddonLab.Host.Localization;

namespace AddonLab.Host.Ui;

/// <summary>Task state for the UI: kind (enum name), raw data text, localized label.</summary>
public sealed record StateInfo(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("label")] string Label);

/// <summary>One layer (= one <c>ukol_*.json</c>) in the task list.</summary>
public sealed record LayerSummary(
    [property: JsonPropertyName("material")] string Material,
    [property: JsonPropertyName("stem")] string? Stem,
    [property: JsonPropertyName("role")] string? Role,
    [property: JsonPropertyName("map")] string? Map,
    [property: JsonPropertyName("state")] StateInfo State,
    [property: JsonPropertyName("image")] string? Image,
    [property: JsonPropertyName("thumb")] string? Thumb,
    [property: JsonPropertyName("modified")] string Modified);

/// <summary>One task folder (= one F7 sample) with its layers.</summary>
public sealed record TaskFolder(
    [property: JsonPropertyName("folder")] string Folder,
    [property: JsonPropertyName("layers")] IReadOnlyList<LayerSummary> Layers);

/// <summary>A generated image <c>surfaces\&lt;stem&gt;_NN.png</c> of a layer.</summary>
public sealed record SurfaceImage(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("ready")] bool Ready,
    [property: JsonPropertyName("modified")] string Modified);

/// <summary>
/// A tile of the card "Installed surfaces" (user 26 Nov): a generator image, a Poly Haven asset or an addon, with its state
/// <c>deployed</c> (in the game now) / <c>archive</c> (was deployed) / <c>notDeployed</c> (an image never deployed).
/// Poly Haven tiles carry the parameters of their last install (for "install again").
/// </summary>
public sealed record InstalledSurface(
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("date")] string? Date,
    [property: JsonPropertyName("ready")] bool Ready = false,
    [property: JsonPropertyName("rotate")] bool? Rotate = null,
    [property: JsonPropertyName("env")] string? Env = null,
    [property: JsonPropertyName("tint")] double? Tint = null,
    [property: JsonPropertyName("available")] bool Available = true);

/// <summary>Everything the layer detail screen shows.</summary>
public sealed record LayerDetail(
    [property: JsonPropertyName("folder")] string Folder,
    [property: JsonPropertyName("summary")] LayerSummary Summary,
    [property: JsonPropertyName("blendOf")] string? BlendOf,
    [property: JsonPropertyName("setpos")] string? Setpos,
    [property: JsonPropertyName("options")] IReadOnlyList<string> Options,
    [property: JsonPropertyName("images")] IReadOnlyDictionary<string, string> Images,
    [property: JsonPropertyName("prompt")] string? Prompt,
    [property: JsonPropertyName("layerText")] string? LayerText,
    [property: JsonPropertyName("surfaces")] IReadOnlyList<SurfaceImage> Surfaces,
    [property: JsonPropertyName("nextImage")] string NextImage,
    [property: JsonPropertyName("saveAs")] string SaveAs,
    [property: JsonPropertyName("log")] string? Log,
    [property: JsonPropertyName("polyHaven")] string? PolyHaven = null,
    [property: JsonPropertyName("ratio")] string? Ratio = null,
    [property: JsonPropertyName("sources")] IReadOnlyList<SurfaceImage>? Sources = null,
    [property: JsonPropertyName("generatorNote")] string? GeneratorNote = null,
    [property: JsonPropertyName("installed")] IReadOnlyList<InstalledSurface>? Installed = null,
    [property: JsonPropertyName("addonCandidates")] int? AddonCandidates = null);

/// <summary>
/// Read-only views of the task folders for the UI. Files are served by WebView2 virtual hosts
/// (<see cref="TasksHost"/> → tasks root, <see cref="SurfacesHost"/> → <c>surfaces\</c>); URLs carry <c>?v=&lt;mtime&gt;</c>
/// so a rewritten preview is reloaded.
/// </summary>
public sealed partial class TaskQueries(string tasksRoot, string surfacesRoot, Func<IReadOnlyList<ImageCandidate>> readyImages, string? nearArea = null,
    SurfaceSources? sources = null, Core.Preservation.PreservingWriter? writer = null, Core.Reserve.AddonCandidates? candidates = null)
{
    public const string TasksHost = "tasks.addonlab.local";
    public const string SurfacesHost = "surfaces.addonlab.local";

    private static readonly string[] PreviewPrefixes = ["novy_", "hra_", "hl2_"];

    public string TasksRoot => tasksRoot;

    public string SurfacesRoot => surfacesRoot;

    public IReadOnlyList<TaskFolder> List(string language)
    {
        return TaskFile.Discover(tasksRoot)
            .GroupBy(p => Path.GetFileName(Path.GetDirectoryName(p)!), StringComparer.Ordinal)
            .Select(g => new TaskFolder(g.Key, g.Select(p => Summary(p, language)).ToList()))
            .OrderByDescending(f => f.Layers.Max(l => l.Modified), StringComparer.Ordinal)
            .ToList();
    }

    public LayerDetail? Detail(string folder, string material, string language)
    {
        var path = FindTask(folder, material);
        if (path is null)
        {
            return null;
        }

        var dir = Path.GetDirectoryName(path)!;
        var u = TaskFile.Load(path);
        var stem = u.Stem ?? string.Empty;
        var images = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, file) in new[] { ("hl2", $"hl2_{stem}.png"), ("game", $"hra_{stem}.png"), ("new", $"novy_{stem}.png"), ("screen", "screen.jpg") })
        {
            if (TaskUrl(folder, file) is { } url)
            {
                images[key] = url;
            }
        }

        string? prompt = null, layerText = null;
        var pt = Path.Combine(dir, "prompt.txt");
        if (File.Exists(pt) && PromptFile.Load(pt).FindLayer(material) is { } b)
        {
            layerText = b.Text;
            prompt = b.PromptText;
        }

        var log = Path.Combine(dir, $"zpracovani_{stem}.log");
        var next = NextImage(stem);
        var hl2 = Path.Combine(dir, $"hl2_{stem}.png");
        var ratio = LayerRatio(layerText, hl2);
        var surfaces = Surfaces(stem);

        // "Deployed – Poly Haven …" under the new-texture preview only while Poly Haven is what the game has
        var polyHaven = (string?)u.Root["polyhaven"]?["asset"];
        if (sources is not null && sources.Current(u).Kind != InstalledKind.PolyHaven)
        {
            polyHaven = null;
        }

        return new LayerDetail(folder, Summary(path, language), u.BlendOf, Setpos(u.Root), u.Options, images, prompt, layerText,
            surfaces, next, Path.Combine(surfacesRoot, next), File.Exists(log) ? File.ReadAllText(log) : null, polyHaven,
            ratio, Sources(stem), prompt is null ? null : GeneratorNote(u.Material, layerText, prompt, hl2, ratio), Installed(folder, u, surfaces),
            candidates?.Count(u));
    }

    /// <summary>Poly Haven thumbnail (the catalog's default URL scheme).</summary>
    public static string PolyHavenThumb(string asset) =>
        $"https://cdn.polyhaven.com/asset_img/thumbs/{Uri.EscapeDataString(asset)}.png?width=256&height=256";

    private const string Deployed = "deployed";
    private const string Archive = "archive";
    private const string NotDeployed = "notDeployed";

    /// <summary>
    /// Tiles of the card "Installed surfaces": every image of the layer, every Poly Haven asset and addon from the
    /// history (<see cref="DeployHistory"/>) plus what is in the game now. Order: deployed, archive (newest first), images
    /// never deployed (by name).
    /// </summary>
    private List<InstalledSurface> Installed(string folder, TaskFile u, IReadOnlyList<SurfaceImage> surfaces)
    {
        var history = DeployHistory.Read(u).ToList();
        var now = sources?.Current(u) ?? new DeployedSource(null, null, null);
        bool IsNow(InstalledKind kind, string name) => now.Kind == kind && string.Equals(now.Key, name, StringComparison.OrdinalIgnoreCase);
        JsonObject? Rec(InstalledKind kind, string name) => history.LastOrDefault(r =>
            DeployHistory.ParseKind((string?)r["druh"]) == kind && string.Equals(DeployHistory.RecordKey(r), name, StringComparison.OrdinalIgnoreCase));
        int Order(JsonObject? r) => r is null ? -1 : history.IndexOf(r);
        List<string> Keys(InstalledKind kind) =>
            history.Where(r => DeployHistory.ParseKind((string?)r["druh"]) == kind).Select(DeployHistory.RecordKey).OfType<string>().ToList();
        var tiles = new List<(InstalledSurface Tile, int Order)>();

        foreach (var s in surfaces)
        {
            var rec = Rec(InstalledKind.Image, s.Name);
            var state = IsNow(InstalledKind.Image, s.Name) ? Deployed : rec is not null ? Archive : NotDeployed;
            tiles.Add((new InstalledSurface("image", s.Name, s.Url, state, (string?)rec?["datum"], s.Ready), Order(rec)));
        }

        var newPreview = TaskUrl(folder, $"novy_{u.Stem}.png");
        var assets = Keys(InstalledKind.PolyHaven);
        if (now is { Kind: InstalledKind.PolyHaven, Key: { } nowAsset })
        {
            assets.Add(nowAsset);
        }

        foreach (var a in assets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var rec = Rec(InstalledKind.PolyHaven, a);
            var deployed = IsNow(InstalledKind.PolyHaven, a);
            var rotate = rec?["otoceni"] is JsonValue o && o.TryGetValue(out int deg) ? deg == 90 : (bool?)null;
            var tint = rec?["lesk"] is JsonValue l && l.TryGetValue(out double g) ? g : (double?)null;
            tiles.Add((new InstalledSurface("polyhaven", a, deployed && newPreview is not null ? newPreview : PolyHavenThumb(a), deployed ? Deployed : Archive,
                (string?)rec?["datum"], false, rotate, (string?)rec?["prostredi"], tint), deployed ? int.MaxValue : Order(rec)));
        }

        var addons = Keys(InstalledKind.Addon);
        if (now is { Kind: InstalledKind.Addon, Addon: { } nowAddon })
        {
            addons.Add(nowAddon);
        }

        foreach (var a in addons.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var rec = Rec(InstalledKind.Addon, a);
            var deployed = now.Kind == InstalledKind.Addon && string.Equals(now.Addon, a, StringComparison.OrdinalIgnoreCase);
            var available = deployed || (rec is not null && DeployHistory.Files(rec).Any(f => File.Exists(f.Path) || (f.Backup is not null && File.Exists(f.Backup))));
            tiles.Add((new InstalledSurface("addon", a, AddonPreview(folder, u, a, rec), deployed ? Deployed : Archive, (string?)rec?["datum"], false,
                null, null, null, available), deployed ? int.MaxValue : Order(rec)));
        }

        return tiles
            .OrderBy(t => t.Tile.State switch { Deployed => 0, Archive => 1, _ => 2 })
            .ThenByDescending(t => t.Order)
            .ThenBy(t => t.Tile.Name, StringComparer.OrdinalIgnoreCase)
            .Select(t => t.Tile)
            .ToList();
    }

    /// <summary>
    /// <c>addon_&lt;addon&gt;_&lt;stem&gt;.png</c> in the task folder from the addon's base texture (or its backup when a switch
    /// moved it); rewritten only when the texture is newer. Without a writer only an existing preview is shown.
    /// </summary>
    private string? AddonPreview(string folder, TaskFile u, string addon, JsonObject? rec)
    {
        if (sources is null)
        {
            return null;
        }

        var name = $"addon_{addon}_{u.Stem}.png";
        var png = Path.Combine(tasksRoot, folder, name);
        string? vtf = sources.AddonBaseTexture(addon, u);
        if (!File.Exists(vtf))
        {
            var original = vtf;
            vtf = rec is null ? null : DeployHistory.Files(rec)
                .Where(f => string.Equals(Path.GetFullPath(f.Path), Path.GetFullPath(original), StringComparison.OrdinalIgnoreCase))
                .Select(f => f.Backup).FirstOrDefault();
        }

        if (writer is not null && vtf is not null && File.Exists(vtf) && (!File.Exists(png) || File.GetLastWriteTimeUtc(png) < File.GetLastWriteTimeUtc(vtf)))
        {
            try
            {
                writer.Write(png, AddonLab.Imaging.Png.PngCodec.EncodeRgb(AddonLab.Imaging.Vtf.VtfDecoder.Decode(File.ReadAllBytes(vtf), 512).Image));
            }
#pragma warning disable CA1031 // an unreadable addon texture must not break the detail; the tile shows without a picture
            catch (Exception)
#pragma warning restore CA1031
            {
                return null;
            }
        }

        return TaskUrl(folder, name);
    }

    /// <summary>
    /// Notes put in front of every prompt for the generator (user 18 Nov): 2:1 → a 1:1 image with two variants; always the
    /// scale and tiling note – the real area of one tile from the maps (estimate when unknown), a zoomed-out view with
    /// a lot of material, no recognizable motif. It wins over an older area stated in the prompt text.
    /// </summary>
    private string? GeneratorNote(string? material, string? layerText, string prompt, string hl2Png, string? ratio)
    {
        var notes = new List<string>();
        var twoToOne = ratio == RegionRatio;
        if (twoToOne)
        {
            notes.Add(Core.Prompts.PromptTemplate.TwoToOneSquareNote);
        }

        if (layerText is not null && Core.Prompts.PromptScale.FixedLayout(layerText, prompt))
        {
            // fixed layout (door, window, trim): keep the original's shapes, no zoomed-out view (user 18 Nov)
            notes.Add(twoToOne
                ? Core.Prompts.PromptTemplate.KeepLayoutNote + " Platí pro každou polovinu zvlášť – obě mají rozvržení přiloženého originálu."
                : Core.Prompts.PromptTemplate.KeepLayoutNote);
        }
        else if (material is not null && TextureSize(layerText, hl2Png) is { } size)
        {
            notes.Add(Core.Prompts.PromptScale.Note(Core.Prompts.PromptScale.Tile(nearArea, material, size.W, size.H), twoToOne));
        }

        // the look of every texture: HL2 twenty years after, darker, style of the original (user 18 Nov)
        notes.Add(Core.Prompts.PromptTemplate.MoodNote);

        return notes.Count > 0 ? string.Join("\n\n", notes) : null;
    }

    /// <summary>Full HL2 texture size: the layer line, else <c>hl2_&lt;stem&gt;.png</c>.</summary>
    private static (int W, int H)? TextureSize(string? layerText, string hl2Png)
    {
        if (Core.Prompts.PromptScale.LayerTexture(layerText) is { } t)
        {
            return (t.W, t.H);
        }

        if (!File.Exists(hl2Png))
        {
            return null;
        }

        var head = new byte[24];
        using (var f = File.OpenRead(hl2Png))
        {
            f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        }

        return ImageSaver.PngSize(head) is { } s ? (s.Width, s.Height) : null;
    }

    /// <summary>The only ratio with a source image + region editor for now (user 18 Nov).</summary>
    public const string RegionRatio = "2:1";

    /// <summary>
    /// Source images are named <c>&lt;stem&gt;_zdroj_NN.png</c>: they do not match <c>&lt;stem&gt;_\d+\.png</c>, so neither the
    /// install scan nor the legacy watcher ever processes them.
    /// </summary>
    public const string SourceInfix = "_zdroj_";

    /// <summary>Aspect ratio (<c>a:b</c>) of the layer of the task file <paramref name="taskPath"/>; null = unknown.</summary>
    public static string? Ratio(string taskPath)
    {
        ArgumentNullException.ThrowIfNull(taskPath);
        var dir = Path.GetDirectoryName(taskPath)!;
        var u = TaskFile.Load(taskPath);
        var pt = Path.Combine(dir, "prompt.txt");
        var text = u.Material is { } m && File.Exists(pt) ? PromptFile.Load(pt).FindLayer(m)?.Text : null;
        return LayerRatio(text, Path.Combine(dir, $"hl2_{u.Stem}.png"));
    }

    /// <summary>
    /// Ratio of the used part of the HL2 texture: the layer line <c>HL2 textura WxH, využito x0,y0–x1,y1</c>, else the size
    /// of <c>hl2_&lt;stem&gt;.png</c>; rounded like the prompt (<c>Recipe.Ratio</c>).
    /// </summary>
    public static string? LayerRatio(string? layerText, string hl2Png)
    {
        if (Core.Prompts.PromptScale.LayerTexture(layerText) is { } t && t.X1 > t.X0 && t.Y1 > t.Y0)
        {
            return Core.Analysis.Recipe.Ratio(t.X1 - t.X0, t.Y1 - t.Y0);
        }

        return TextureSize(null, hl2Png) is { } size ? Core.Analysis.Recipe.Ratio(size.W, size.H) : null;
    }

    /// <summary>Task file of a layer: the folder's <c>ukol_*.json</c> with this material.</summary>
    public string? FindTask(string folder, string material)
    {
        if (folder.Contains("..", StringComparison.Ordinal) || folder.IndexOfAny(['/', '\\']) >= 0)
        {
            return null;
        }

        var dir = Path.GetFullPath(Path.Combine(tasksRoot, folder));
        return Directory.Exists(dir)
            ? TaskFile.Discover(tasksRoot).Where(p => string.Equals(Path.GetFullPath(Path.GetDirectoryName(p)!), dir, StringComparison.OrdinalIgnoreCase))
                .LastOrDefault(p => string.Equals(TaskFile.Load(p).Material, material, StringComparison.Ordinal))
            : null;
    }

    /// <summary>The task of a material in any folder (the most recently changed one).</summary>
    public string? FindTask(string material) =>
        TaskFile.Discover(tasksRoot).Where(p => string.Equals(TaskFile.Load(p).Material, material, StringComparison.Ordinal))
            .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();

    public string NextImage(string stem)
    {
        var max = SurfaceFiles(stem).Select(f => int.Parse(f.Number, CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        return $"{stem}_{(max + 1).ToString("D2", CultureInfo.InvariantCulture)}.png";
    }

    /// <summary>Next free source name <c>&lt;stem&gt;_zdroj_NN.png</c> (a pasted image the region editor cuts from).</summary>
    public string NextSource(string stem)
    {
        var max = SourceFiles(stem).Select(f => int.Parse(f.Number, CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        return $"{stem}{SourceInfix}{(max + 1).ToString("D2", CultureInfo.InvariantCulture)}.png";
    }

    /// <summary><c>setpos x y z; setang p y r</c> of the first sample, rounded like the prompt header.</summary>
    public static string? Setpos(JsonObject root)
    {
        ArgumentNullException.ThrowIfNull(root);
        static string Fmt(JsonNode? n) =>
            Math.Round(n!.GetValue<double>(), MidpointRounding.ToEven).ToString("0", CultureInfo.InvariantCulture);
        if (root["pos"] is not JsonArray { Count: 3 } p)
        {
            return null;
        }

        var s = $"setpos {Fmt(p[0])} {Fmt(p[1])} {Fmt(p[2])}";
        return root["ang"] is JsonArray { Count: 3 } a ? $"{s}; setang {Fmt(a[0])} {Fmt(a[1])} {Fmt(a[2])}" : s;
    }

    private LayerSummary Summary(string path, string language)
    {
        var u = TaskFile.Load(path);
        var folder = Path.GetFileName(Path.GetDirectoryName(path)!);
        var stem = u.Stem;
        var thumb = stem is null ? null : PreviewPrefixes.Select(pre => TaskUrl(folder, pre + stem + ".png")).FirstOrDefault(x => x is not null);
        var state = u.State;
        return new LayerSummary(u.Material ?? string.Empty, stem, u.Role, u.Map,
            new StateInfo(state.Kind.ToString(), state.Text, EventText.StateLabel(state, language)), u.Image, thumb,
            File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
    }

    private List<SurfaceImage> Sources(string stem) =>
        SourceFiles(stem)
            .Select(f => new SurfaceImage(f.Name, Url(SurfacesHost, f.Name, f.Path), false,
                File.GetLastWriteTime(f.Path).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private List<SurfaceImage> Surfaces(string stem)
    {
        var ready = readyImages().Select(c => Path.GetFileName(c.Image)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return SurfaceFiles(stem)
            .Select(f => new SurfaceImage(f.Name, Url(SurfacesHost, f.Name, f.Path), ready.Contains(f.Name),
                File.GetLastWriteTime(f.Path).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Full path of the layer's generated image <paramref name="name"/> (<c>&lt;stem&gt;_NN.png</c>) or source
    /// (<c>&lt;stem&gt;_zdroj_NN.png</c>); null = not this layer's.
    /// </summary>
    public string? SurfacePath(string stem, string name) =>
        SurfaceFiles(stem).Concat(SourceFiles(stem)).Where(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
            .Select(f => f.Path).FirstOrDefault();

    /// <summary>Full path of the layer's source image <paramref name="name"/> (<c>&lt;stem&gt;_zdroj_NN.png</c>); null = not one.</summary>
    public string? SourcePath(string stem, string name) =>
        SourceFiles(stem).Where(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)).Select(f => f.Path).FirstOrDefault();

    private IEnumerable<(string Name, string Path, string Number)> SourceFiles(string stem) => Files(stem, Regex.Escape(SourceInfix));

    private IEnumerable<(string Name, string Path, string Number)> SurfaceFiles(string stem) => Files(stem, "_");

    private IEnumerable<(string Name, string Path, string Number)> Files(string stem, string infix)
    {
        if (stem.Length == 0 || !Directory.Exists(surfacesRoot))
        {
            yield break;
        }

        var re = new Regex("^" + Regex.Escape(stem) + infix + @"(\d+)\.png\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (var f in Directory.EnumerateFiles(surfacesRoot))
        {
            var name = Path.GetFileName(f);
            if (re.Match(name) is { Success: true } m)
            {
                yield return (name, f, m.Groups[1].Value);
            }
        }
    }

    /// <summary>URL of a file in a task folder (served by <see cref="TasksHost"/>); null when it does not exist.</summary>
    public string? FileUrl(string folder, string file) => TaskUrl(folder, file);

    private string? TaskUrl(string folder, string file)
    {
        var p = Path.Combine(tasksRoot, folder, file);
        return File.Exists(p) ? Url(TasksHost, folder + "/" + file, p) : null;
    }

    private static string Url(string host, string relative, string path) =>
        $"https://{host}/{string.Join('/', relative.Split('/').Select(Uri.EscapeDataString))}?v="
        + File.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture);
}
