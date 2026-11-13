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

/// <summary>Everything the layer detail screen shows.</summary>
public sealed record LayerDetail(
    [property: JsonPropertyName("folder")] string Folder,
    [property: JsonPropertyName("summary")] LayerSummary Summary,
    [property: JsonPropertyName("blendOf")] string? BlendOf,
    [property: JsonPropertyName("setpos")] string? Setpos,
    [property: JsonPropertyName("options")] IReadOnlyList<string> Options,
    [property: JsonPropertyName("images")] IReadOnlyDictionary<string, string> Images,
    [property: JsonPropertyName("prompt")] string? Prompt,
    [property: JsonPropertyName("reserve")] string? Reserve,
    [property: JsonPropertyName("layerText")] string? LayerText,
    [property: JsonPropertyName("surfaces")] IReadOnlyList<SurfaceImage> Surfaces,
    [property: JsonPropertyName("nextImage")] string NextImage,
    [property: JsonPropertyName("saveAs")] string SaveAs,
    [property: JsonPropertyName("log")] string? Log,
    [property: JsonPropertyName("polyHaven")] string? PolyHaven = null);

/// <summary>
/// Read-only views of the task folders for the UI. Files are served by WebView2 virtual hosts
/// (<see cref="TasksHost"/> → tasks root, <see cref="SurfacesHost"/> → <c>surfaces\</c>); URLs carry <c>?v=&lt;mtime&gt;</c>
/// so a rewritten preview is reloaded.
/// </summary>
public sealed partial class TaskQueries(string tasksRoot, string surfacesRoot, Func<IReadOnlyList<ImageCandidate>> readyImages)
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

        string? prompt = null, reserve = null, layerText = null;
        var pt = Path.Combine(dir, "prompt.txt");
        if (File.Exists(pt) && PromptFile.Load(pt).FindLayer(material) is { } b)
        {
            layerText = b.Text;
            prompt = b.PromptText;
            reserve = b.ReserveRange is { } r ? b.Text[r] : null;
        }

        var log = Path.Combine(dir, $"zpracovani_{stem}.log");
        var next = NextImage(stem);
        return new LayerDetail(folder, Summary(path, language), u.BlendOf, Setpos(u.Root), u.Options, images, prompt, reserve, layerText,
            Surfaces(stem), next, Path.Combine(surfacesRoot, next), File.Exists(log) ? File.ReadAllText(log) : null, (string?)u.Root["polyhaven"]?["asset"]);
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

    private List<SurfaceImage> Surfaces(string stem)
    {
        var ready = readyImages().Select(c => Path.GetFileName(c.Image)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return SurfaceFiles(stem)
            .Select(f => new SurfaceImage(f.Name, Url(SurfacesHost, f.Name, f.Path), ready.Contains(f.Name),
                File.GetLastWriteTime(f.Path).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)))
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Full path of the layer's generated image <paramref name="name"/> (<c>&lt;stem&gt;_NN.png</c>); null = not this layer's.</summary>
    public string? SurfacePath(string stem, string name) =>
        SurfaceFiles(stem).Where(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)).Select(f => f.Path).FirstOrDefault();

    private IEnumerable<(string Name, string Path, string Number)> SurfaceFiles(string stem)
    {
        if (stem.Length == 0 || !Directory.Exists(surfacesRoot))
        {
            yield break;
        }

        var re = new Regex("^" + Regex.Escape(stem) + @"_(\d+)\.png\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (var f in Directory.EnumerateFiles(surfacesRoot))
        {
            var name = Path.GetFileName(f);
            if (re.Match(name) is { Success: true } m)
            {
                yield return (name, f, m.Groups[1].Value);
            }
        }
    }

    private string? TaskUrl(string folder, string file)
    {
        var p = Path.Combine(tasksRoot, folder, file);
        return File.Exists(p) ? Url(TasksHost, folder + "/" + file, p) : null;
    }

    private static string Url(string host, string relative, string path) =>
        $"https://{host}/{string.Join('/', relative.Split('/').Select(Uri.EscapeDataString))}?v="
        + File.GetLastWriteTimeUtc(path).Ticks.ToString(CultureInfo.InvariantCulture);
}
