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

/// <summary>
/// Deploys a Poly Haven material for a layer (ADR-20): deploy lock → check_all pred → recipe line in
/// <c>surfaces\recipes.txt</c> (+ the asset in <c>surf.py</c>'s catalog) → competing VMTs ahead of <c>pbr_surfaces</c>
/// moved to <c>removed\</c> and the material's old scale fix dropped from <c>scale_fix.json</c> (its 0_fixes copy would
/// win) → <c>surf.py build &lt;mat&gt; --no-checks</c> → the standard pipeline → check that <c>pbr_surfaces</c> wins.
/// </summary>
public sealed class PolyHavenInstall(PolyHavenPaths paths, DeployService deploy, Preserve preserve, IEventBus events, TimeProvider time)
{
    private readonly PreservingWriter _writer = new(preserve);

    public PolyHavenPaths Paths => paths;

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

    public async Task<InstallOutcome> ApplyAsync(string taskPath, PhAsset asset, PolyHavenCatalog catalog, bool rotate, string env,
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
        EnsureSurfCatalog(asset, catalog);
        WriteRecipe(mat, asset.Id, PolyHavenMatch.Classify(mat).Profile, env, rotate);
        DropScaleFix(mat);
        foreach (var c in Conflicts(mat))
        {
            preserve.MoveAway(c.Path);
        }

        var build = await deploy.Pipeline.RunAsync("surf.py", ["build", mat, "--no-checks"], handle.Token, cancellationToken).ConfigureAwait(false);
        events.Publish(new DeployStepDone("surf.py", build.ExitCode, build.Last));
        var line = build.Stdout.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(mat + " ", StringComparison.Ordinal)) ?? build.Last;
        if (!build.Ok || !line.Contains(" OK ", StringComparison.Ordinal))
        {
            Mark(taskPath, $"CHYBA Poly Haven {asset.Id} ({line})");
            return new InstallOutcome(InstallStatus.ProcessingFailed, "surf.py: " + line);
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
            ["datum"] = time.GetLocalNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
        };
        t.StateText = d.Ok ? $"NASAZENO {stamp} (Poly Haven {asset.Id}; {d.Summary})" : $"CHYBA nasazeni ({d.Summary})";
        t.Save(taskPath, _writer);
        if (d.Ok)
        {
            events.Publish(new PolyHavenDeployed(mat, asset.Id));
        }

        return new InstallOutcome(d.Ok ? InstallStatus.Deployed : InstallStatus.DeployFailed, d.Summary, null, d);
    }

    /// <summary>Upserts the recipe line of <paramref name="material"/> (other lines and comments untouched).</summary>
    public static string UpsertRecipe(string text, string material, string line)
    {
        ArgumentNullException.ThrowIfNull(text);
        var nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var i = lines.FindIndex(l =>
        {
            var code = l.Split('#', 2)[0].Trim();
            return code.Length > 0 && string.Equals(code.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0], material, StringComparison.OrdinalIgnoreCase);
        });
        if (i >= 0)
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

    public static string RecipeLine(string material, string asset, string profile, string env, bool rotate, DateTimeOffset now) =>
        string.Format(CultureInfo.InvariantCulture, "{0,-30} {1,-26} {2,-15} {3,-7}{4}  # AddonLab {5:dd. MM.}",
            material, asset, profile, env, rotate ? "  rot=90" : string.Empty, now);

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

    private void WriteRecipe(string material, string asset, string profile, string env, bool rotate)
    {
        var text = File.Exists(paths.Recipes) ? File.ReadAllText(paths.Recipes, Encoding.UTF8) : string.Empty;
        var updated = UpsertRecipe(text, material, RecipeLine(material, asset, profile, env, rotate, time.GetLocalNow()));
        _writer.Write(paths.Recipes, new UTF8Encoding(false).GetBytes(updated));
    }

    private void DropScaleFix(string material)
    {
        if (File.Exists(paths.ScaleFix) && WithoutScaleFix(File.ReadAllText(paths.ScaleFix, Encoding.UTF8), material) is { } json)
        {
            _writer.Write(paths.ScaleFix, new UTF8Encoding(false).GetBytes(json));
        }
    }

    private void Mark(string taskPath, string state)
    {
        var t = TaskFile.Load(taskPath);
        t.StateText = state;
        t.Save(taskPath, _writer);
    }
}
