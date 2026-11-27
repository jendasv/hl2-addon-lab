using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.Preservation;
using AddonLab.Core.Py;
using AddonLab.Core.Tasks;
using AddonLab.Imaging;
using AddonLab.Imaging.Png;
using AddonLab.Imaging.Vtf;

namespace AddonLab.Core.PolyHaven;

/// <summary>Files shared with <c>tools\surf.py</c> (ADR-20).</summary>
public sealed record PolyHavenPaths(string AddonlabRoot, string CustomSrc)
{
    public const string OutDir = "pbr_surfaces";

    public string Recipes => Path.Combine(AddonlabRoot, "surfaces", "recipes.txt");

    /// <summary>Catalog <c>surf.py</c> reads (raw API answer).</summary>
    public string SurfCatalog => Path.Combine(AddonlabRoot, "work", "pbr", "ph_textures.json");

    public string AppCatalog => Path.Combine(AddonlabRoot, "out", "app_polyhaven", "catalog.json");

    public string ScaleFix => Path.Combine(AddonlabRoot, "out", "scale_fix.json");

    public string NearArea => Path.Combine(AddonlabRoot, "out", "near_area.json");

    /// <summary><c>surfaces\profiles.txt</c> – per-profile defaults of <c>surf.py</c> (tint = reflection strength).</summary>
    public string Profiles => Path.Combine(AddonlabRoot, "surfaces", "profiles.txt");
}

/// <summary>How big one repetition of the game texture is in the world (from <c>out\near_area.json</c>).</summary>
public sealed record GameTile(double Units, bool Estimated)
{
    public double Meters => Units * 0.0254;
}

/// <summary>A folder whose <c>materials/&lt;mat&gt;.vmt</c> would win over <c>pbr_surfaces</c>.</summary>
public sealed record WinnerConflict(string Addon, string Path);

/// <summary>Poly Haven asset was deployed for a layer.</summary>
public sealed record PolyHavenDeployed(string Material, string Asset) : AppEvent;

/// <summary>The state before the last Poly Haven apply was restored for a layer.</summary>
public sealed record PolyHavenReverted(string Material, string Restored) : AppEvent;

/// <summary>The gloss (<c>$envmaptint</c>) of a deployed Poly Haven material was changed.</summary>
public sealed record PolyHavenGlossChanged(string Material, double Tint) : AppEvent;

/// <summary>
/// Gloss of a layer: <see cref="Current"/> = tint of the deployed recipe (null = not deployed), <see cref="Default"/> =
/// what a new apply uses (0 when the HL2 original has no reflections, else the profile), <see cref="OriginalGloss"/> =
/// whether the HL2 VMT has <c>$envmap</c> (null = unknown).
/// </summary>
public sealed record GlossInfo(double? Current, double Default, double ProfileTint, bool? OriginalGloss);

/// <summary>
/// Deploys a Poly Haven material for a layer (ADR-20): deploy lock → check_all pred → recipe line in
/// <c>surfaces\recipes.txt</c> (+ the asset in <c>surf.py</c>'s catalog) → competing VMTs ahead of <c>pbr_surfaces</c>
/// moved to <c>removed\</c> and the material's old scale fix dropped from <c>scale_fix.json</c> (its 0_fixes copy would
/// win) → <c>surf.py build &lt;mat&gt; --no-checks</c> → the standard pipeline → check that <c>pbr_surfaces</c> wins.
/// <c>originalGloss</c> says whether the HL2 original of a material has reflections (null = unknown) – matte default without.
/// </summary>
public sealed class PolyHavenInstall(PolyHavenPaths paths, DeployService deploy, Preserve preserve, IEventBus events, TimeProvider time,
    Func<string, bool?>? originalGloss = null)
{
    private readonly PreservingWriter _writer = new(preserve);
    private readonly SurfaceSources _sources = new(paths.CustomSrc, m => FindRecipe(
        File.Exists(paths.Recipes) ? File.ReadAllText(paths.Recipes, Encoding.UTF8) : string.Empty, m) is { } l ? RecipeAsset(l) : null);

    public PolyHavenPaths Paths => paths;

    /// <summary>Winners in custom_src (Poly Haven asset of a material from its recipe line when the task has none).</summary>
    public SurfaceSources Sources => _sources;

    /// <summary>Only plain surfaces: blend layers read textures directly, overlays need alpha – <c>surf.py</c> does neither.</summary>
    public static bool Supported(TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var m = task.Material ?? "";
        return task.Role is null or "povrch" && !m.StartsWith("overlays/", StringComparison.Ordinal) && !m.StartsWith("decals/", StringComparison.Ordinal);
    }

    public GameTile Tile(string material)
    {
        if (File.Exists(paths.NearArea) && JsonNode.Parse(File.ReadAllText(paths.NearArea))?[material] is JsonArray a
            && a.Count > 2 && a[2] is JsonValue v && v.TryGetValue(out double u) && u > 0)
        {
            return new GameTile(u, false);
        }

        return new GameTile(128, true); // surf.py's default
    }

    /// <summary>Addons ahead of <c>pbr_surfaces</c> (engine order) with their own VMT of the material; <c>0_fixes</c> is regenerated.</summary>
    public IReadOnlyList<WinnerConflict> Conflicts(string material)
    {
        ArgumentNullException.ThrowIfNull(material);
        var rel = Path.Combine("materials", material.Replace('/', Path.DirectorySeparatorChar) + ".vmt");
        return Addons().TakeWhile(a => !string.Equals(a, PolyHavenPaths.OutDir, StringComparison.OrdinalIgnoreCase))
            .Where(a => !string.Equals(a, "0_fixes", StringComparison.OrdinalIgnoreCase))
            .Select(a => new WinnerConflict(a, Path.Combine(paths.CustomSrc, a, rel)))
            .Where(c => File.Exists(c.Path))
            .ToList();
    }

    /// <summary>The addon whose VMT of the material the game loads (custom_src only).</summary>
    public string? Winner(string material)
    {
        var rel = Path.Combine("materials", material.Replace('/', Path.DirectorySeparatorChar) + ".vmt");
        return Addons().FirstOrDefault(a => File.Exists(Path.Combine(paths.CustomSrc, a, rel)));
    }

    public async Task<InstallOutcome> ApplyAsync(string taskPath, PhAsset asset, PolyHavenCatalog catalog, bool rotate, string env, double? tint,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(catalog);
        var u = TaskFile.Load(taskPath);
        var mat = u.Material ?? throw new InvalidDataException($"Task without material: {taskPath}");
        if (!Supported(u))
        {
            return new InstallOutcome(InstallStatus.ProcessingFailed, "Poly Haven jen pro povrchy (ne prolinaci vrstvy a prekryvy)");
        }

        using var handle = deploy.TryLock(InstallService.Holder, mat, out var by);
        if (handle is null)
        {
            return new InstallOutcome(InstallStatus.Locked, by!.Message);
        }

        if (deploy.Game.IsRunning())
        {
            events.Publish(new WaitingForGameExit([mat]));
            return new InstallOutcome(InstallStatus.WaitingForGame, mat);
        }

        await deploy.Pipeline.RunAsync("check_all.py", ["pred"], handle.Token, cancellationToken).ConfigureAwait(false);
        var previous = new JsonObject
        {
            ["recept"] = FindRecipe(ReadRecipes(), mat),
            ["vitez"] = Winner(mat),
            ["asset"] = (string?)u.Root["polyhaven"]?["asset"],
        };
        EnsureSurfCatalog(asset, catalog);
        var profile = PolyHavenMatch.Classify(mat).Profile;
        var gloss = Math.Round(tint ?? Gloss(mat, profile).Default, 2, MidpointRounding.ToEven);
        WriteRecipe(mat, RecipeLine(mat, asset.Id, profile, env, rotate, gloss, time.GetLocalNow()));
        previous["scale_fix"] = DropScaleFix(mat);
        var pre = TaskFile.Load(taskPath);
        _sources.NoteCurrent(pre, Date()); // an addon in the game now goes into the history with its files
        var moved = new JsonArray();
        foreach (var c in Conflicts(mat))
        {
            if (preserve.MoveAway(c.Path) is { } backup)
            {
                moved.Add(new JsonObject { ["cesta"] = c.Path, ["zaloha"] = backup });
                DeployHistory.SetBackup(pre, c.Path, backup);
            }
        }

        previous["presunuto"] = moved;
        pre.Root[PreviousKey] = previous;
        pre.Save(taskPath, _writer);

        if (await BuildAsync(handle, mat, cancellationToken).ConfigureAwait(false) is { } error)
        {
            Mark(taskPath, $"CHYBA Poly Haven {asset.Id} ({error})");
            return new InstallOutcome(InstallStatus.ProcessingFailed, "surf.py: " + error);
        }

        var d = await deploy.RunLockedAsync(handle, [mat], fullScale: false, cancellationToken).ConfigureAwait(false);
        if (d.Status == DeployStatus.GameRunning)
        {
            return new InstallOutcome(InstallStatus.WaitingForGame, d.Summary, null, d);
        }

        var winner = Winner(mat);
        var stamp = time.GetLocalNow().ToString("dd. MM. HH:mm", CultureInfo.InvariantCulture);
        if (d.Ok && !string.Equals(winner, PolyHavenPaths.OutDir, StringComparison.OrdinalIgnoreCase))
        {
            Mark(taskPath, $"CHYBA Poly Haven {asset.Id}: vyhrava {winner}");
            return new InstallOutcome(InstallStatus.DeployFailed, $"nasazeno, ale VMT {mat} bere hra z {winner}, ne z {PolyHavenPaths.OutDir}", null, d);
        }

        var t = TaskFile.Load(taskPath);
        t.Root["polyhaven"] = new JsonObject
        {
            ["asset"] = asset.Id,
            ["otoceni"] = rotate ? 90 : 0,
            ["prostredi"] = env,
            ["lesk"] = gloss,
            ["datum"] = Date(),
        };
        if (d.Ok)
        {
            DeployHistory.Append(t, InstalledKind.PolyHaven, asset.Id, Date(),
                new JsonObject { ["otoceni"] = rotate ? 90 : 0, ["prostredi"] = env, ["lesk"] = gloss });
        }

        t.StateText = d.Ok ? $"NASAZENO {stamp} (Poly Haven {asset.Id}; {d.Summary})" : $"CHYBA nasazeni ({d.Summary})";
        t.Save(taskPath, _writer);
        WritePreview(taskPath, asset.SizeM);
        if (d.Ok)
        {
            events.Publish(new PolyHavenDeployed(mat, asset.Id));
        }

        return new InstallOutcome(d.Ok ? InstallStatus.Deployed : InstallStatus.DeployFailed, d.Summary, null, d);
    }

    /// <summary>Task key with what the last apply changed – the input of <see cref="RevertAsync"/>.</summary>
    public const string PreviousKey = "polyhaven_predchozi";

    /// <summary>Whether the task has a Poly Haven apply that can be reverted.</summary>
    public static bool CanRevert(TaskFile task) => task?.Root[PreviousKey] is JsonObject;

    /// <summary>
    /// Restores the state before the last apply: the previous recipe line (another Poly Haven asset is rebuilt by
    /// <c>surf.py</c>) or, without one, the <c>pbr_surfaces</c> VMT moved to <c>removed\</c>; the moved VMTs copied back
    /// from their backups; the dropped scale fix re-added; then the pipeline and a check that the previous winner wins.
    /// </summary>
    public async Task<InstallOutcome> RevertAsync(string taskPath, CancellationToken cancellationToken)
    {
        var u = TaskFile.Load(taskPath);
        var mat = u.Material ?? throw new InvalidDataException($"Task without material: {taskPath}");
        if (u.Root[PreviousKey] is not JsonObject prev)
        {
            return new InstallOutcome(InstallStatus.ProcessingFailed, "neni co vratit (zadne pouziti Poly Haven)");
        }

        using var handle = deploy.TryLock(InstallService.Holder, mat, out var by);
        if (handle is null)
        {
            return new InstallOutcome(InstallStatus.Locked, by!.Message);
        }

        if (deploy.Game.IsRunning())
        {
            events.Publish(new WaitingForGameExit([mat]));
            return new InstallOutcome(InstallStatus.WaitingForGame, mat);
        }

        await deploy.Pipeline.RunAsync("check_all.py", ["pred"], handle.Token, cancellationToken).ConfigureAwait(false);
        var recipe = (string?)prev["recept"];
        WriteRecipe(mat, recipe);
        foreach (var m in prev["presunuto"]?.AsArray() ?? [])
        {
            if ((string?)m?["cesta"] is { } path && (string?)m["zaloha"] is { } backup && File.Exists(backup))
            {
                preserve.MoveAway(path); // whatever is there now (normally nothing)
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(backup, path); // the backup stays in removed\
            }
        }

        if (prev["scale_fix"] is JsonArray fix && fix.Count > 0)
        {
            RestoreScaleFix(fix);
        }

        var vmt = Path.Combine(paths.CustomSrc, PolyHavenPaths.OutDir, "materials", mat.Replace('/', Path.DirectorySeparatorChar) + ".vmt");
        if (recipe is not null && RecipeAsset(recipe) is { } a && a != "-")
        {
            if (await BuildAsync(handle, mat, cancellationToken).ConfigureAwait(false) is { } error)
            {
                Mark(taskPath, $"CHYBA vraceni Poly Haven ({error})");
                return new InstallOutcome(InstallStatus.ProcessingFailed, "surf.py: " + error);
            }
        }
        else
        {
            preserve.MoveAway(vmt); // the textures stay, nothing references them
        }

        var d = await deploy.RunLockedAsync(handle, [mat], fullScale: false, cancellationToken).ConfigureAwait(false);
        if (d.Status == DeployStatus.GameRunning)
        {
            return new InstallOutcome(InstallStatus.WaitingForGame, d.Summary, null, d);
        }

        var expected = (string?)prev["vitez"];
        var winner = Winner(mat);
        var stamp = time.GetLocalNow().ToString("dd. MM. HH:mm", CultureInfo.InvariantCulture);
        var restored = (string?)prev["asset"] is { } pa ? "Poly Haven " + pa : expected ?? "HL2";
        var t = TaskFile.Load(taskPath);
        if (d.Ok && !string.Equals(winner, expected, StringComparison.OrdinalIgnoreCase))
        {
            t.StateText = $"CHYBA vraceni: vyhrava {winner ?? "HL2"}, ma {expected ?? "HL2"}";
            t.Save(taskPath, _writer);
            return new InstallOutcome(InstallStatus.DeployFailed, $"vraceno, ale VMT {mat} bere hra z {winner ?? "HL2"}, predtim z {expected ?? "HL2"}", null, d);
        }

        t.Root.Remove(PreviousKey);
        if ((string?)prev["asset"] is { } prevAsset)
        {
            t.Root["polyhaven"] = new JsonObject { ["asset"] = prevAsset, ["datum"] = time.GetLocalNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) };
        }
        else
        {
            t.Root.Remove("polyhaven");
        }

        if (d.Ok && _sources.Current(t) is { Kind: { } kind, Key: { } key })
        {
            DeployHistory.Append(t, kind, key, Date());
        }

        t.StateText = d.Ok ? $"NASAZENO {stamp} (vraceno pred Poly Haven: {restored}; {d.Summary})" : $"CHYBA nasazeni ({d.Summary})";
        t.Save(taskPath, _writer);
        RestorePreview(taskPath, t, winner);
        if (d.Ok)
        {
            events.Publish(new PolyHavenReverted(mat, restored));
        }

        return new InstallOutcome(d.Ok ? InstallStatus.Deployed : InstallStatus.DeployFailed, d.Summary, null, d);
    }

    /// <summary>Name of the "new texture" preview in the task folder (shared with the own-surface install).</summary>
    public static string PreviewPath(string taskPath, TaskFile task) =>
        Path.Combine(Path.GetDirectoryName(taskPath)!, $"novy_{task?.Stem}.png");

    /// <summary>
    /// Writes <c>novy_&lt;stem&gt;.png</c> from the deployed <c>pbr_surfaces</c> texture repeated to cover one game tile
    /// (the area of <c>hl2_&lt;stem&gt;.png</c>), so the detail compares the original and the deployed look at the same scale.
    /// Returns the file or null (no texture).
    /// </summary>
    public string? WritePreview(string taskPath, double assetMeters)
    {
        var task = TaskFile.Load(taskPath);
        var mat = task.Material!;
        var vtf = Path.Combine(paths.CustomSrc, PolyHavenPaths.OutDir, "materials", PolyHavenPaths.OutDir, mat.Replace('/', '_') + ".vtf");
        if (!File.Exists(vtf) || assetMeters <= 0)
        {
            return null;
        }

        var src = VtfDecoder.Decode(File.ReadAllBytes(vtf), 1024).Image;
        var hl2 = Path.Combine(Path.GetDirectoryName(taskPath)!, $"hl2_{task.Stem}.png");
        var (w, h) = (1024, 1024);
        if (File.Exists(hl2) && PngCodec.Decode(File.ReadAllBytes(hl2)).Rgb is { } o && o.Width > 0)
        {
            (w, h) = (1024, Math.Max(1, (int)Math.Round(1024.0 * o.Height / o.Width, MidpointRounding.ToEven)));
        }

        var png = PreviewPath(taskPath, task);
        _writer.Write(png, PngCodec.EncodeRgb(Tiled(src, w, h, Tile(mat).Meters / assetMeters)));
        return png;
    }

    /// <summary>
    /// <paramref name="src"/> repeated <paramref name="repeats"/> times across a <paramref name="width"/> px wide image (nearest
    /// sample; the height covers the same metres per pixel, like <c>surf.py</c>'s aspect-scaled t axis).
    /// </summary>
    public static RgbImage Tiled(RgbImage src, int width, int height, double repeats)
    {
        ArgumentNullException.ThrowIfNull(src);
        var rgb = new byte[width * height * 3];
        var perPx = repeats / width; // source repetitions per output pixel, both axes
        for (var y = 0; y < height; y++)
        {
            var v = y * perPx;
            var sy = (int)((v - Math.Floor(v)) * src.Height) % src.Height;
            for (var x = 0; x < width; x++)
            {
                var u = x * perPx;
                var sx = (int)((u - Math.Floor(u)) * src.Width) % src.Width;
                Array.Copy(src.Rgb, ((sy * src.Width) + sx) * 3, rgb, ((y * width) + x) * 3, 3);
            }
        }

        return new RgbImage(width, height, rgb);
    }

    private void RestorePreview(string taskPath, TaskFile task, string? winner)
    {
        var png = PreviewPath(taskPath, task);
        var basetex = (string?)task.Root["rozbor"]?["basetex"] ?? task.Material!;
        var own = Path.Combine(paths.CustomSrc, "hd_aa_vlastni_povrchy", "materials", basetex.Replace('/', Path.DirectorySeparatorChar) + ".vtf");
        if (string.Equals(winner, "hd_aa_vlastni_povrchy", StringComparison.OrdinalIgnoreCase) && File.Exists(own))
        {
            _writer.Write(png, PngCodec.EncodeRgb(VtfDecoder.Decode(File.ReadAllBytes(own), 1024).Image));
        }
        else if (File.Exists(png) && (string?)task.Root["polyhaven"]?["asset"] is null)
        {
            preserve.MoveAway(png);
        }
    }

    /// <summary>Gloss of the layer for the dialog (see <see cref="GlossInfo"/>).</summary>
    public GlossInfo Gloss(string material, string profile)
    {
        var profileTint = ProfileTint(File.Exists(paths.Profiles) ? File.ReadAllText(paths.Profiles, Encoding.UTF8) : string.Empty, profile);
        var original = originalGloss?.Invoke(material);
        double? current = null;
        if (FindRecipe(ReadRecipes(), material) is { } line && Winner(material) is PolyHavenPaths.OutDir)
        {
            current = RecipeTint(line) ?? ProfileTint(File.Exists(paths.Profiles) ? File.ReadAllText(paths.Profiles, Encoding.UTF8) : string.Empty,
                RecipeProfile(line) ?? profile);
        }

        return new GlossInfo(current, original == false ? 0 : profileTint, profileTint, original);
    }

    /// <summary>
    /// Changes only the gloss of the deployed Poly Haven material: <c>tint=</c> in its recipe line → <c>surf.py build</c>
    /// (downloads and textures are cached, the VMT is rewritten) → pipeline → winner check.
    /// </summary>
    public async Task<InstallOutcome> SetGlossAsync(string taskPath, double tint, CancellationToken cancellationToken)
    {
        var u = TaskFile.Load(taskPath);
        var mat = u.Material ?? throw new InvalidDataException($"Task without material: {taskPath}");
        if (FindRecipe(ReadRecipes(), mat) is not { } line)
        {
            return new InstallOutcome(InstallStatus.ProcessingFailed, "material nema recept Poly Haven");
        }

        using var handle = deploy.TryLock(InstallService.Holder, mat, out var by);
        if (handle is null)
        {
            return new InstallOutcome(InstallStatus.Locked, by!.Message);
        }

        if (deploy.Game.IsRunning())
        {
            events.Publish(new WaitingForGameExit([mat]));
            return new InstallOutcome(InstallStatus.WaitingForGame, mat);
        }

        var gloss = Math.Round(Math.Clamp(tint, 0, 1), 2, MidpointRounding.ToEven);
        await deploy.Pipeline.RunAsync("check_all.py", ["pred"], handle.Token, cancellationToken).ConfigureAwait(false);
        WriteRecipe(mat, WithTint(line, gloss));
        if (await BuildAsync(handle, mat, cancellationToken).ConfigureAwait(false) is { } error)
        {
            Mark(taskPath, $"CHYBA lesk Poly Haven ({error})");
            return new InstallOutcome(InstallStatus.ProcessingFailed, "surf.py: " + error);
        }

        var d = await deploy.RunLockedAsync(handle, [mat], fullScale: false, cancellationToken).ConfigureAwait(false);
        if (d.Status == DeployStatus.GameRunning)
        {
            return new InstallOutcome(InstallStatus.WaitingForGame, d.Summary, null, d);
        }

        var t = TaskFile.Load(taskPath);
        if (t.Root["polyhaven"] is JsonObject ph)
        {
            ph["lesk"] = gloss;
        }

        if (d.Ok && RecipeAsset(line) is { } glossAsset)
        {
            DeployHistory.Append(t, InstalledKind.PolyHaven, glossAsset, Date(), new JsonObject { ["lesk"] = gloss });
        }

        var stamp = time.GetLocalNow().ToString("dd. MM. HH:mm", CultureInfo.InvariantCulture);
        t.StateText = d.Ok
            ? $"NASAZENO {stamp} (Poly Haven {RecipeAsset(line)}, lesk {gloss.ToString("0.00", CultureInfo.InvariantCulture)}; {d.Summary})"
            : $"CHYBA nasazeni ({d.Summary})";
        t.Save(taskPath, _writer);
        if (d.Ok)
        {
            events.Publish(new PolyHavenGlossChanged(mat, gloss));
        }

        return new InstallOutcome(d.Ok ? InstallStatus.Deployed : InstallStatus.DeployFailed, d.Summary, null, d);
    }

    /// <summary><c>tint</c> of a <c>profiles.txt</c> profile (section values over <c>[default]</c>; 0.7 like surf.py without any).</summary>
    public static double ProfileTint(string text, string profile)
    {
        ArgumentNullException.ThrowIfNull(text);
        double? def = null, own = null;
        string? section = null;
        foreach (var raw in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var l = raw.Split('#', 2)[0].Trim();
            if (l.StartsWith('[') && l.EndsWith(']'))
            {
                section = l[1..^1].Trim();
                continue;
            }

            var kv = l.Split('=', 2);
            if (kv.Length == 2 && kv[0].Trim() == "tint" && double.TryParse(kv[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            {
                if (section == "default")
                {
                    def = v;
                }
                else if (section == profile)
                {
                    own = v;
                }
            }
        }

        return own ?? def ?? 0.7;
    }

    /// <summary>The <c>tint=</c> override of a recipe line or null.</summary>
    public static double? RecipeTint(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        foreach (var p in line.Split('#', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Skip(4))
        {
            if (p.StartsWith("tint=", StringComparison.Ordinal)
                && double.TryParse(p[5..], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            {
                return v;
            }
        }

        return null;
    }

    /// <summary>The recipe line with its <c>tint=</c> set (replaced or added before the comment).</summary>
    public static string WithTint(string line, double tint)
    {
        ArgumentNullException.ThrowIfNull(line);
        var parts = line.Split('#', 2);
        var code = parts[0].TrimEnd();
        var value = "tint=" + tint.ToString("0.00", CultureInfo.InvariantCulture);
        var tokens = code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        code = tokens.Skip(4).Any(t => t.StartsWith("tint=", StringComparison.Ordinal))
            ? System.Text.RegularExpressions.Regex.Replace(code, @"(?<=\s)tint=\S*", value)
            : code + "  " + value;
        return parts.Length > 1 ? code + "  #" + parts[1] : code;
    }

    private static string? RecipeProfile(string line) =>
        line.Split('#', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is { Length: > 2 } p ? p[2] : null;

    /// <summary>The recipe line of <paramref name="material"/> or null.</summary>
    public static string? FindRecipe(string text, string material)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var i = RecipeIndex(lines, material);
        return i >= 0 ? lines[i] : null;
    }

    /// <summary>Upserts (or with <paramref name="line"/> null removes) the recipe line of <paramref name="material"/>; other lines untouched.</summary>
    public static string UpsertRecipe(string text, string material, string? line)
    {
        ArgumentNullException.ThrowIfNull(text);
        var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var i = RecipeIndex(lines, material);
        if (line is null)
        {
            if (i >= 0)
            {
                lines.RemoveAt(i);
            }
        }
        else if (i >= 0)
        {
            lines[i] = line;
        }
        else
        {
            const string Section = "# --- AddonLab (aplikace, dialog Poly Haven)";
            while (lines.Count > 0 && lines[^1].Length == 0)
            {
                lines.RemoveAt(lines.Count - 1);
            }

            if (!lines.Contains(Section))
            {
                lines.Add(string.Empty);
                lines.Add(Section);
            }

            lines.Add(line);
        }

        return string.Join(nl, lines).TrimEnd('\r', '\n') + nl;
    }

    public static string RecipeLine(string material, string asset, string profile, string env, bool rotate, double tint, DateTimeOffset now) =>
        string.Format(CultureInfo.InvariantCulture, "{0,-30} {1,-26} {2,-15} {3,-7}{4}  tint={5:0.00}  # AddonLab {6:dd. MM.}",
            material, asset, profile, env, rotate ? "  rot=90" : string.Empty, tint, now);

    /// <summary>Removes the material from a <c>scale_fix.json</c> text (<c>json.dump(indent=1)</c>, CRLF); null = not there.</summary>
    public static string? WithoutScaleFix(string json, string material)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (PyJson.Parse(json) is not JsonArray a)
        {
            return null;
        }

        var hit = a.Where(x => string.Equals((string?)x?["material"], material, StringComparison.Ordinal)).ToList();
        if (hit.Count == 0)
        {
            return null;
        }

        foreach (var h in hit)
        {
            a.Remove(h);
        }

        var nl = json.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        return PyJson.Dumps(a, indent: 1).Replace("\n", nl, StringComparison.Ordinal);
    }

    private static int RecipeIndex(IReadOnlyList<string> lines, string material)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var code = lines[i].Split('#', 2)[0].Trim();
            if (code.Length > 0 && string.Equals(code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0], material, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    private static string? RecipeAsset(string line) =>
        line.Split('#', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is { Length: > 1 } p ? p[1] : null;

    private async Task<string?> BuildAsync(DeployLockHandle handle, string mat, CancellationToken cancellationToken)
    {
        var build = await deploy.Pipeline.RunAsync("surf.py", ["build", mat, "--no-checks"], handle.Token, cancellationToken).ConfigureAwait(false);
        events.Publish(new DeployStepDone("surf.py", build.ExitCode, build.Last));
        var line = build.Stdout.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(mat + " ", StringComparison.Ordinal)) ?? build.Last;
        return build.Ok && line.Contains(" OK ", StringComparison.Ordinal) ? null : line;
    }

    private string ReadRecipes() => File.Exists(paths.Recipes) ? File.ReadAllText(paths.Recipes, Encoding.UTF8) : string.Empty;

    private IEnumerable<string> Addons() => !Directory.Exists(paths.CustomSrc)
        ? []
        : Directory.EnumerateDirectories(paths.CustomSrc).Select(Path.GetFileName).OfType<string>()
            .OrderBy(n => n.ToLowerInvariant(), StringComparer.Ordinal);

    private void EnsureSurfCatalog(PhAsset asset, PolyHavenCatalog catalog)
    {
        var has = File.Exists(paths.SurfCatalog)
            && JsonDocument.Parse(File.ReadAllText(paths.SurfCatalog)).RootElement.TryGetProperty(asset.Id, out var a)
            && a.TryGetProperty("dimensions", out _);
        if (!has)
        {
            _writer.Write(paths.SurfCatalog, new UTF8Encoding(false).GetBytes(catalog.Raw)); // the old copy goes to removed\
        }
    }

    private void WriteRecipe(string material, string? line)
    {
        var text = ReadRecipes();
        var updated = UpsertRecipe(text, material, line);
        if (updated != text)
        {
            _writer.Write(paths.Recipes, new UTF8Encoding(false).GetBytes(updated));
        }
    }

    /// <summary>Drops the material's scale fix; returns the removed entries (for a revert) or null.</summary>
    private JsonArray? DropScaleFix(string material)
    {
        if (!File.Exists(paths.ScaleFix))
        {
            return null;
        }

        var text = File.ReadAllText(paths.ScaleFix, Encoding.UTF8);
        if (WithoutScaleFix(text, material) is not { } json)
        {
            return null;
        }

        var removed = new JsonArray([.. ((JsonArray)PyJson.Parse(text)!)
            .Where(x => string.Equals((string?)x?["material"], material, StringComparison.Ordinal)).Select(x => x!.DeepClone())]);
        _writer.Write(paths.ScaleFix, new UTF8Encoding(false).GetBytes(json));
        return removed;
    }

    private void RestoreScaleFix(JsonArray entries)
    {
        var text = File.Exists(paths.ScaleFix) ? File.ReadAllText(paths.ScaleFix, Encoding.UTF8) : "[]";
        var a = (JsonArray)PyJson.Parse(text)!;
        foreach (var e in entries)
        {
            a.Add(e!.DeepClone());
        }

        var nl = text.Contains("\r\n", StringComparison.Ordinal) || !File.Exists(paths.ScaleFix) ? "\r\n" : "\n";
        _writer.Write(paths.ScaleFix, new UTF8Encoding(false).GetBytes(PyJson.Dumps(a, indent: 1).Replace("\n", nl, StringComparison.Ordinal)));
    }

    /// <summary>
    /// Takes the Poly Haven material out of the game for a switch to another source (image, addon): the recipe line is
    /// removed, the <c>pbr_surfaces</c> VMT moved to <c>removed\</c> (textures stay, nothing refers to them) and the task keys
    /// <c>polyhaven</c> / <c>polyhaven_predchozi</c> dropped – the history keeps the parameters for a new install. The caller
    /// holds the deploy lock, runs the pipeline and saves <paramref name="task"/>. Returns the VMT backup or null.
    /// </summary>
    public string? Withdraw(TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var mat = task.Material ?? throw new InvalidDataException("Task without material");
        if (FindRecipe(ReadRecipes(), mat) is { } line && RecipeAsset(line) is { } asset && asset != "-")
        {
            // the recipe line is what the game has: its gloss, environment and rotation go into the record
            var rec = DeployHistory.Find(task, InstalledKind.PolyHaven, asset);
            var tokens = line.Split('#', 2)[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            var fields = new JsonObject
            {
                ["otoceni"] = tokens.Contains("rot=90", StringComparer.Ordinal) ? 90 : 0,
                ["prostredi"] = tokens.Length > 3 && tokens[3] == "venku" ? "venku" : "uvnitr",
            };
            if ((RecipeTint(line) ?? (double?)rec?["lesk"]) is { } tint)
            {
                fields["lesk"] = tint;
            }

            DeployHistory.Append(task, InstalledKind.PolyHaven, asset, (string?)rec?["datum"] ?? Date(), fields);
        }

        WriteRecipe(mat, null);
        var vmt = Path.Combine(paths.CustomSrc, PolyHavenPaths.OutDir, "materials", mat.Replace('/', Path.DirectorySeparatorChar) + ".vmt");
        task.Root.Remove("polyhaven");
        task.Root.Remove(PreviousKey);
        return preserve.MoveAway(vmt);
    }

    private string Date() => time.GetLocalNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private void Mark(string taskPath, string state)
    {
        var t = TaskFile.Load(taskPath);
        t.StateText = state;
        t.Save(taskPath, _writer);
    }
}
