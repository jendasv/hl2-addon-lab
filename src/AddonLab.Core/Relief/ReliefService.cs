using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.GameFs;
using AddonLab.Core.Install;
using AddonLab.Core.PolyHaven;
using AddonLab.Core.Preservation;
using AddonLab.Core.Tasks;

namespace AddonLab.Core.Relief;

/// <summary>One map that uses the material: faces of the original + of the variant, bump state, selection.</summary>
public sealed record ReliefMap(string Map, int Faces, int VariantFaces, int VariantBumped, bool Native, bool Selected, bool Built, bool Sample);

/// <summary>Everything the „deployed material“ window shows (<see cref="ReliefService.Info"/>).</summary>
public sealed record ReliefInfo(
    string Material,
    bool Supported,
    string? Reason,
    string? Asset,
    string Env,
    double Tint,
    double GlossLow,
    double GlossHigh,
    bool GlossExplicit,
    GlossMaskStats? Mask,
    string? Variant,
    string? SampleMap,
    IReadOnlyList<ReliefMap> Maps,
    int SecondsPerMap);

/// <summary>What the window applies: maps with the relief variant, gloss, environment, optional gloss mask range.</summary>
public sealed record ReliefRequest(IReadOnlyList<string> Maps, double Tint, string Env, double? GlossLow = null, double? GlossHigh = null);

public sealed record ReliefApplied(string Material, string Variant, int Maps) : AppEvent;

/// <summary>Gloss mask range set automatically (the asset's smoothness is outside the profile range → mask was empty).</summary>
public sealed record GlossRangeAdjusted(string Material, double Low, double High) : AppEvent;

/// <summary>
/// The „deployed material“ window (19. 11.): gloss, environment and gloss mask range of a deployed Poly Haven material,
/// and relief (normal map in light) for maps whose faces have no bump lightmaps – a same-length variant renamed in the
/// chosen maps, bump lightmaps by vrad (tools/bsp_bump.py, ~3 min per map, once), the variant's VMT built from the
/// original's recipe (the material is built once and reused in every further map).
/// </summary>
public sealed class ReliefService(PolyHavenInstall ph, Func<GameFileSystem> game, DeployService deploy, Preserve preserve, IEventBus events,
    TimeProvider time)
{
    public const int SecondsPerMap = 180;

    private readonly PreservingWriter _writer = new(preserve);

    private string Root => ph.Paths.AddonlabRoot;

    private string ConfigPath => ReliefConfig.PathIn(Root);

    private MapMaterialIndex Index => new(Path.Combine(Root, "out", "app_relief", "map_index.json"));

    public ReliefInfo Info(string taskPath, CancellationToken cancellationToken)
    {
        var task = TaskFile.Load(taskPath);
        var mat = (task.Material ?? throw new InvalidDataException($"Task without material: {taskPath}")).ToLowerInvariant();
        var line = PolyHavenInstall.FindRecipe(ReadText(ph.Paths.Recipes), mat);
        var profiles = ReadText(ph.Paths.Profiles);
        string? reason = line is null ? "noRecipe" : ph.Winner(mat) is not PolyHavenPaths.OutDir ? "notWinner" : null;
        var asset = line is null ? null : RecipeOptions.Asset(line);
        var (lo, hi, expl) = line is null ? (RecipeOptions.SurfGlossLow, RecipeOptions.SurfGlossHigh, false) : RecipeOptions.GlossRange(line, profiles);
        var tint = line is null ? 0 : RecipeOptions.Number(line, "tint")
            ?? PolyHavenInstall.ProfileTint(profiles, RecipeOptions.Profile(line) ?? "default");
        GlossMaskStats? mask = asset is not null && GlossMask.RoughPath(Root, asset) is { } rough ? GlossMask.Analyze(rough, lo, hi) : null;

        var fs = game();
        var index = Index.Build(fs, cancellationToken);
        var entries = ReliefConfig.Load(ConfigPath);
        var entry = entries.GetValueOrDefault(mat);
        var variant = entry?.Variant ?? ReliefConfig.VariantName(mat, n =>
            fs.Exists($"materials/{n}.vmt") || entries.Values.Any(e => e.Variant == n) || entries.ContainsKey(n)
            || index.Values.Any(m => m.ContainsKey(n)));
        var sample = task.Map?.ToLowerInvariant();
        var maps = new List<ReliefMap>();
        foreach (var (map, mats) in index)
        {
            var o = mats.GetValueOrDefault(mat);
            var v = variant is null ? default : mats.GetValueOrDefault(variant);
            if (o.Faces + v.Faces == 0)
            {
                continue;
            }

            var selected = entry?.Maps.Contains(map) == true;
            maps.Add(new ReliefMap(map, o.Faces + v.Faces, v.Faces, v.Bumped, o.Faces > 0 && o.Bumped == o.Faces && v.Faces == 0,
                selected, v.Faces > 0 && v.Bumped == v.Faces, map == sample));
        }

        return new ReliefInfo(mat, reason is null, reason, asset, line is null ? "venku" : RecipeOptions.Env(line), tint, lo, hi, expl, mask,
            variant, sample, maps, SecondsPerMap);
    }

    public async Task<InstallOutcome> ApplyAsync(string taskPath, ReliefRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var task = TaskFile.Load(taskPath);
        var mat = (task.Material ?? throw new InvalidDataException($"Task without material: {taskPath}")).ToLowerInvariant();
        if (PolyHavenInstall.FindRecipe(ReadText(ph.Paths.Recipes), mat) is not { } line)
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

        var pre = await deploy.Pipeline.RunAsync("check_all.py", ["pred"], handle.Token, cancellationToken).ConfigureAwait(false);
        if (!pre.Ok)
        {
            return new InstallOutcome(InstallStatus.ProcessingFailed, "check_all.py pred: " + pre.Last);
        }

        // 1. recipe: gloss, environment, gloss mask range (explicit, or automatic when the mask would be empty)
        var tint = Math.Round(Math.Clamp(request.Tint, 0, 1), 2, MidpointRounding.ToEven);
        var env = request.Env == "uvnitr" ? "uvnitr" : "venku";
        var newLine = RecipeOptions.WithEnv(RecipeOptions.With(line, "tint", tint), env);
        if (request.GlossLow is { } gl && request.GlossHigh is { } gh && gh > gl)
        {
            newLine = RecipeOptions.With(RecipeOptions.With(newLine, "gloss_low", gl), "gloss_high", gh);
        }

        var autoAfterBuild = request.GlossLow is null && tint > 0 && AutoRange(mat, ref newLine) is null;
        WriteRecipe(mat, newLine);

        // 2. relief.json: the variant in the chosen maps (only maps that can take it: the original without bump lightmaps)
        var root = ReliefConfig.LoadRoot(ConfigPath);
        var entries = ReliefConfig.Entries(root);
        var old = entries.GetValueOrDefault(mat);
        var wanted = request.Maps.Select(m => m.ToLowerInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        string? variant = old?.Variant;
        if (wanted.Count > 0 && variant is null)
        {
            var info = Info(taskPath, cancellationToken);
            variant = info.Variant;
            var native = info.Maps.Where(m => m.Native).Select(m => m.Map).ToHashSet(StringComparer.Ordinal);
            wanted = wanted.Where(m => !native.Contains(m)).ToList();
        }

        if (wanted.Count > 0 && variant is null)
        {
            return new InstallOutcome(InstallStatus.ProcessingFailed, "zadne volne jmeno varianty pro " + mat);
        }

        var changedMaps = (old?.Maps ?? []).Union(wanted, StringComparer.Ordinal)
            .Except((old?.Maps ?? []).Intersect(wanted, StringComparer.Ordinal), StringComparer.Ordinal).ToList();
        if (variant is not null && (old is not null || wanted.Count > 0))
        {
            ReliefConfig.Save(ConfigPath, ReliefConfig.With(root, mat, variant, wanted), _writer);
        }

        // 3. maps renamed (only the changed ones), WVT patches of the new map copies
        if (changedMaps.Count > 0)
        {
            foreach (var (script, args) in new[] { ("bsp_rename.py", new[] { "--map=" + string.Join(',', changedMaps) }), ("bsp_wvt_scale.py", Array.Empty<string>()) })
            {
                var r = await Step(handle, script, args, cancellationToken).ConfigureAwait(false);
                if (!r.Ok)
                {
                    return Fail(taskPath, $"{script}: {r.Last}");
                }
            }
        }

        // 4. textures + VMT of the material and its variant (surf.py builds the variant from the original's recipe)
        if (await Build(handle, mat, variant is not null && wanted.Count > 0 ? variant : null, cancellationToken).ConfigureAwait(false) is { } err)
        {
            return Fail(taskPath, "surf.py: " + err);
        }

        if (autoAfterBuild && AutoRange(mat, ref newLine) is not null)
        {
            WriteRecipe(mat, newLine);
            if (await Build(handle, mat, variant is not null && wanted.Count > 0 ? variant : null, cancellationToken).ConfigureAwait(false) is { } err2)
            {
                return Fail(taskPath, "surf.py: " + err2);
            }
        }

        // 5. bump lightmaps (vrad only for maps whose input changed – cached otherwise)
        foreach (var map in wanted)
        {
            var r = await Step(handle, "bsp_bump.py", ["--map=" + map], cancellationToken).ConfigureAwait(false);
            if (!r.Ok)
            {
                return Fail(taskPath, $"bsp_bump.py {map}: {r.Last}");
            }
        }

        var materials = variant is not null && wanted.Count > 0 ? new[] { mat, variant } : new[] { mat };
        var d = await deploy.RunLockedAsync(handle, materials, fullScale: false, cancellationToken).ConfigureAwait(false);
        if (d.Status == DeployStatus.GameRunning)
        {
            return new InstallOutcome(InstallStatus.WaitingForGame, d.Summary, null, d);
        }

        var t = TaskFile.Load(taskPath);
        if (t.Root["polyhaven"] is JsonObject p)
        {
            p["lesk"] = tint;
            p["prostredi"] = env;
        }

        if (variant is not null)
        {
            t.Root["relief"] = new JsonObject
            {
                ["varianta"] = variant,
                ["mapy"] = new JsonArray(wanted.Select(m => (JsonNode?)JsonValue.Create(m)).ToArray()),
            };
        }

        var stamp = time.GetLocalNow().ToString("dd. MM. HH:mm", CultureInfo.InvariantCulture);
        t.StateText = d.Ok
            ? $"NASAZENO {stamp} (Poly Haven {RecipeOptions.Asset(newLine)}, lesk {tint.ToString("0.00", CultureInfo.InvariantCulture)}, relief map {wanted.Count}; {d.Summary})"
            : $"CHYBA nasazeni ({d.Summary})";
        t.Save(taskPath, _writer);
        if (d.Ok && variant is not null)
        {
            events.Publish(new ReliefApplied(mat, variant, wanted.Count));
        }

        return new InstallOutcome(d.Ok ? InstallStatus.Deployed : InstallStatus.DeployFailed, d.Summary, null, d);
    }

    /// <summary>
    /// When the asset's roughness is known and the line's mask range would give an empty mask, sets the suggested range
    /// into <paramref name="line"/> and returns it; null = nothing changed (range fine, or roughness not downloaded yet).
    /// </summary>
    private (double Low, double High)? AutoRange(string mat, ref string line)
    {
        if (RecipeOptions.Asset(line) is not { } asset || GlossMask.RoughPath(Root, asset) is not { } rough)
        {
            return null;
        }

        var (lo, hi, _) = RecipeOptions.GlossRange(line, ReadText(ph.Paths.Profiles));
        var stats = GlossMask.Analyze(rough, lo, hi);
        if (!stats.Dead)
        {
            return null;
        }

        var s = stats.Suggested;
        line = RecipeOptions.With(RecipeOptions.With(line, "gloss_low", s.Low), "gloss_high", s.High);
        events.Publish(new GlossRangeAdjusted(mat, s.Low, s.High));
        return s;
    }

    private async Task<StepResult> Step(DeployLockHandle handle, string script, IReadOnlyList<string> args, CancellationToken ct)
    {
        var r = await deploy.Pipeline.RunAsync(script, args, handle.Token, ct).ConfigureAwait(false);
        events.Publish(new DeployStepDone(script, r.ExitCode, r.Last));
        return r;
    }

    /// <summary>surf.py build of the material (and its variants); null = OK, else the failing line.</summary>
    private async Task<string?> Build(DeployLockHandle handle, string mat, string? variant, CancellationToken ct)
    {
        var r = await Step(handle, "surf.py", ["build", mat, "--no-checks"], ct).ConfigureAwait(false);
        var lines = r.Stdout.Split('\n').Select(l => l.Trim()).ToList();
        foreach (var m in variant is null ? [mat] : new[] { mat, variant })
        {
            var l = lines.FirstOrDefault(x => x.StartsWith(m + " ", StringComparison.Ordinal));
            if (!r.Ok || l is null || !l.Contains(" OK ", StringComparison.Ordinal))
            {
                return l ?? r.Last;
            }
        }

        return null;
    }

    private InstallOutcome Fail(string taskPath, string error)
    {
        var t = TaskFile.Load(taskPath);
        t.StateText = $"CHYBA relief ({error})";
        t.Save(taskPath, _writer);
        return new InstallOutcome(InstallStatus.ProcessingFailed, error);
    }

    private void WriteRecipe(string material, string line)
    {
        var text = ReadText(ph.Paths.Recipes);
        var updated = PolyHavenInstall.UpsertRecipe(text, material, line);
        if (updated != text)
        {
            _writer.Write(ph.Paths.Recipes, new UTF8Encoding(false).GetBytes(updated));
        }
    }

    private static string ReadText(string path) => File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : string.Empty;
}
