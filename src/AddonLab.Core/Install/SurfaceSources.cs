using AddonLab.Core.Analysis;
using AddonLab.Core.GameFs;
using AddonLab.Core.Tasks;

namespace AddonLab.Core.Install;

/// <summary>
/// What the game loads for a layer now (custom_src only): <see cref="Kind"/> null = the HL2 original. <see cref="Addon"/> =
/// the folder that provides the base texture (for a VTF from <c>0_tex</c> – a phase 4 copy – the folder it was copied
/// from), <see cref="Key"/> = image file / asset id / addon folder (null when unknown, e.g. a Poly Haven VMT without
/// the task key).
/// </summary>
public sealed record DeployedSource(InstalledKind? Kind, string? Addon, string? Key);

/// <summary>
/// Which folder of <c>custom_src</c> wins for a material and which files of an addon belong to it (engine order: folders
/// lower case, ordinal; <c>0_fixes</c> is regenerated from the others and skipped, like the Poly Haven conflict check).
/// </summary>
public sealed class SurfaceSources(string customSrc, Func<string, string?>? recipeAsset = null)
{
    public const string FixesAddon = "0_fixes";
    public const string Phase4Addon = "0_tex";

    /// <summary>VMT keys whose textures belong to a material (the files an addon switch moves and restores).</summary>
    private static readonly string[] TextureKeys =
        ["$basetexture", "$basetexture2", "$bumpmap", "$bumpmap2", "$normalmap", "$envmapmask", "$blendmodulatetexture", "$detail", "$selfillummask"];

    public string CustomSrc => customSrc;

    /// <summary>Folders of <c>custom_src</c> in engine order.</summary>
    public IReadOnlyList<string> Addons() => !Directory.Exists(customSrc)
        ? []
        : Directory.EnumerateDirectories(customSrc).Select(Path.GetFileName).OfType<string>()
            .OrderBy(n => n.ToLowerInvariant(), StringComparer.Ordinal).ToList();

    public static string VmtRel(string material) => Path.Combine("materials", material.Replace('/', Path.DirectorySeparatorChar) + ".vmt");

    public static string VtfRel(string texture) => Path.Combine("materials", texture.Replace('/', Path.DirectorySeparatorChar) + ".vtf");

    public string FilePath(string addon, string rel) => Path.Combine(customSrc, addon, rel);

    /// <summary>The first folder (without <c>0_fixes</c>) with the material's VMT.</summary>
    public string? VmtWinner(string material) => Addons().Where(a => !Is(a, FixesAddon))
        .FirstOrDefault(a => File.Exists(FilePath(a, VmtRel(material))));

    /// <summary>The first folder (without <c>0_fixes</c>) with the texture.</summary>
    public string? VtfWinner(string texture) => Addons().Where(a => !Is(a, FixesAddon))
        .FirstOrDefault(a => File.Exists(FilePath(a, VtfRel(texture))));

    /// <summary>A key of a VMT file (lower case, <c>/</c>), null when missing or unreadable.</summary>
    public static string? VmtKey(string vmtPath, string key)
    {
        if (!File.Exists(vmtPath))
        {
            return null;
        }

        var text = GamePath.DecodeText(File.ReadAllBytes(vmtPath));
        return MaterialAnalyzer.Key(text, key) is { Length: > 0 } v ? v : null;
    }

    /// <summary>The layer's base texture: <c>rozbor.basetex</c>, else the material name.</summary>
    public static string BaseTexture(TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return (string?)task.Root["rozbor"]?["basetex"] is { Length: > 0 } b ? b : task.Material ?? string.Empty;
    }

    /// <summary>What the game loads for the layer now (see <see cref="DeployedSource"/>).</summary>
    public DeployedSource Current(TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var mat = task.Material ?? string.Empty;
        var vmtAddon = VmtWinner(mat);
        var tex = vmtAddon is null ? BaseTexture(task) : VmtKey(FilePath(vmtAddon, VmtRel(mat)), "$basetexture") ?? BaseTexture(task);
        var texAddon = VtfWinner(tex);
        if (texAddon is not null && Is(texAddon, Phase4Addon))
        {
            texAddon = Addons().SkipWhile(a => !Is(a, Phase4Addon)).Skip(1).FirstOrDefault(a => File.Exists(FilePath(a, VtfRel(tex)))) ?? texAddon;
        }

        var addon = texAddon ?? vmtAddon;
        if (addon is null)
        {
            return new DeployedSource(null, null, null);
        }

        if (Is(addon, DeployHistory.PolyHavenAddon) || Is(vmtAddon, DeployHistory.PolyHavenAddon))
        {
            var asset = (string?)task.Root["polyhaven"]?["asset"] ?? recipeAsset?.Invoke(mat);
            return new DeployedSource(InstalledKind.PolyHaven, DeployHistory.PolyHavenAddon, asset);
        }

        if (Is(addon, DeployHistory.OwnAddon))
        {
            return new DeployedSource(InstalledKind.Image, DeployHistory.OwnAddon, CurrentImage(task));
        }

        return new DeployedSource(InstalledKind.Addon, addon, addon);
    }

    /// <summary>
    /// Before a switch moves files: when an addon is in the game now, its record with its files goes into the history
    /// (so it can be installed again). The caller saves the task.
    /// </summary>
    public DeployedSource NoteCurrent(TaskFile task, string date)
    {
        var now = Current(task);
        if (now is { Kind: InstalledKind.Addon, Addon: { } addon })
        {
            DeployHistory.NoteAddon(task, addon, AddonFiles(addon, task), date);
        }

        return now;
    }

    /// <summary>The own image in the game: the last deployed one from the history, else <c>obrazek</c>.</summary>
    public static string? CurrentImage(TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return DeployHistory.Read(task).LastOrDefault(r => DeployHistory.ParseKind((string?)r["druh"]) == InstalledKind.Image) is { } rec
            ? DeployHistory.RecordKey(rec)
            : task.Image;
    }

    /// <summary>
    /// Files of the material in <paramref name="addon"/>: its VMT and the textures that VMT names (without a VMT: the
    /// analysed base texture and bump map) – only those that exist.
    /// </summary>
    public IReadOnlyList<string> AddonFiles(string addon, TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var mat = task.Material ?? string.Empty;
        var vmt = FilePath(addon, VmtRel(mat));
        var files = new List<string>();
        IEnumerable<string> textures;
        if (File.Exists(vmt))
        {
            files.Add(vmt);
            textures = Textures(vmt);
        }
        else
        {
            textures = new[] { BaseTexture(task), (string?)task.Root["rozbor"]?["bump"] }.OfType<string>();
        }

        files.AddRange(textures.Select(t => FilePath(addon, VtfRel(t))).Where(File.Exists));
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Texture names a VMT refers to (keys of <see cref="TextureKeys"/>).</summary>
    public static IReadOnlyList<string> Textures(string vmtPath) =>
        TextureKeys.Select(k => VmtKey(vmtPath, k)).OfType<string>().Where(t => !t.StartsWith("env_cubemap", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal).ToList();

    /// <summary>The base texture of the material as <paramref name="addon"/> has it (file path, maybe not existing).</summary>
    public string AddonBaseTexture(string addon, TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var vmt = FilePath(addon, VmtRel(task.Material ?? string.Empty));
        return FilePath(addon, VtfRel(VmtKey(vmt, "$basetexture") ?? BaseTexture(task)));
    }

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

