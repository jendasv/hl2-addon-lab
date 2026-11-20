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
    int SecondsPerMap,
    double NormalStrength = 1.0,
    bool EnvLocal = true,
    bool OriginalEnvmap = false,
    bool GlossAo = false,
    DeployedGloss? Deployed = null,
    GlossState? State = null,
    bool HasTask = true);

/// <summary>What the window applies: maps, gloss, environment, gloss mask range, relief strength (recipe <c>normal_strength</c>, 1 = the asset's normal map; null = unchanged).</summary>
public sealed record ReliefRequest(IReadOnlyList<string> Maps, double Tint, string Env, double? GlossLow = null, double? GlossHigh = null,
    double? NormalStrength = null, bool? EnvLocal = null, bool? GlossAo = null);

public sealed record ReliefApplied(string Material, string Variant, int Maps) : AppEvent;

/// <summary>A cancelled apply was undone (<paramref name="Restored"/> files put back; <paramref name="Ok"/> = the rebuild steps passed).</summary>
public sealed record ReliefCancelled(string Material, int Restored, bool Ok) : AppEvent;

/// <summary>Answer of <see cref="ReliefService.Cancel"/>.</summary>
public enum ReliefCancel
{
    /// <summary>The running apply stops and is undone.</summary>
    Cancelling,

    /// <summary>Nothing is running.</summary>
    Idle,

    /// <summary>The VPK is being packed – too late, the deploy finishes.</summary>
    Packing,
}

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

    private readonly Lock _gate = new();

    private CancellationTokenSource? _running;

    private bool _packing;

    private string Root => ph.Paths.AddonlabRoot;

    private string ConfigPath => ReliefConfig.PathIn(Root);

    private MapMaterialIndex Index => new(Path.Combine(Root, "out", "app_relief", "map_index.json"));

    /// <summary>Gloss mask range the „spáry matné“ option writes (recipe gloss_ao_low/high; chimney bricks 19 Nov).</summary>
    public const double AoLow = 0.75;

    public const double AoHigh = 0.90;

    public ReliefInfo Info(string taskPath, CancellationToken cancellationToken)
    {
        var task = TaskFile.Load(taskPath);
        var mat = (task.Material ?? throw new InvalidDataException($"Task without material: {taskPath}")).ToLowerInvariant();
        return InfoFor(mat, task.Map?.ToLowerInvariant(), true, cancellationToken);
    }

    /// <summary>Every deployed Poly Haven material measured against the reference (the „Poly Haven materials“ list).</summary>
    /// <remarks>Sorted by area in the maps, largest first (user 20 Nov); the first call scans all maps (~10 s, then cached).</remarks>
    public IReadOnlyList<MaterialGloss> Survey(CancellationToken cancellationToken)
    {
        var fs = game();
        return DeployedGlossReader.WithArea(DeployedGlossReader.Survey(ReadText(ph.Paths.Recipes), ph.Paths.CustomSrc), fs,
            Index.Build(fs, cancellationToken));
    }

    /// <summary>The window for a material – with or without an F7 task (<paramref name="sample"/> = the task's map).</summary>
    public ReliefInfo InfoFor(string material, string? sample, bool hasTask, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(material);
        var mat = material.ToLowerInvariant();
        var line = PolyHavenInstall.FindRecipe(ReadText(ph.Paths.Recipes), mat);
        var profiles = ReadText(ph.Paths.Profiles);
        string? reason = line is null ? "noRecipe" : ph.Winner(mat) is not PolyHavenPaths.OutDir ? "notWinner" : null;
        var asset = line is null ? null : RecipeOptions.Asset(line);
        var (lo, hi, expl) = line is null ? (RecipeOptions.SurfGlossLow, RecipeOptions.SurfGlossHigh, false) : RecipeOptions.GlossRange(line, profiles);
        var tint = line is null ? 0 : RecipeOptions.Number(line, "tint")
            ?? PolyHavenInstall.ProfileTint(profiles, RecipeOptions.Profile(line) ?? "default");
        var deployed = DeployedGlossReader.Read(ph.Paths.CustomSrc, mat);
        GlossMaskStats? mask = asset is not null && GlossMask.RoughPath(Root, asset) is { } rough ? GlossMask.Analyze(rough, lo, hi) : null;

        var fs = game();
        var index = Index.Build(fs, cancellationToken);
        var entries = ReliefConfig.Load(ConfigPath);
        var entry = entries.GetValueOrDefault(mat);
        var variant = entry?.Variant ?? ReliefConfig.VariantName(mat, n =>
            fs.Exists($"materials/{n}.vmt") || entries.Values.Any(e => e.Variant == n) || entries.ContainsKey(n)
            || index.Values.Any(m => m.ContainsKey(n)));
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
            variant, sample, maps, SecondsPerMap, line is null ? 1.0 : RecipeOptions.Number(line, "normal_strength") ?? 1.0,
            line is null || RecipeOptions.Option(line, "env_local") != "0",
            DeployedGlossReader.OriginalHasEnvmap(fs, mat), line is not null && RecipeOptions.Option(line, "gloss_ao_low") is not null,
            deployed, deployed is null ? null : DeployedGlossReader.Classify(deployed, line is null ? null : RecipeOptions.Profile(line)), hasTask);
    }

    /// <summary>
    /// Stops a running <see cref="ApplyAsync"/> (user 19 Nov: „stop the install, the surface stays as before Apply“):
    /// the running script is killed and everything the apply changed is restored. Not possible once the VPK is being
    /// packed – from then on the game sees the new state and the deploy finishes (seconds).
    /// </summary>
    public ReliefCancel Cancel()
    {
        lock (_gate)
        {
            if (_running is null)
            {
                return ReliefCancel.Idle;
            }

            if (_packing)
            {
                return ReliefCancel.Packing;
            }

            _running.Cancel();
            return ReliefCancel.Cancelling;
        }
    }

    public Task<InstallOutcome> ApplyAsync(string taskPath, ReliefRequest request, CancellationToken cancellationToken)
    {
        var task = TaskFile.Load(taskPath);
        var mat = task.Material ?? throw new InvalidDataException($"Task without material: {taskPath}");
        return ApplyMaterialAsync(mat, taskPath, request, cancellationToken);
    }

    /// <summary>Apply for a material; <paramref name="taskPath"/> null = no F7 task (its state is then not written).</summary>
    public async Task<InstallOutcome> ApplyMaterialAsync(string material, string? taskPath, ReliefRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(material);
        var mat = material.ToLowerInvariant();
        var sample = taskPath is null ? null : TaskFile.Load(taskPath).Map?.ToLowerInvariant();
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

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_gate)
        {
            _running = cts;
            _packing = false;
        }

        var progress = new ApplyProgress();
        Undo? undo = null;
        try
        {
            var pre = await deploy.Pipeline.RunAsync("check_all.py", ["pred"], handle.Token, cts.Token).ConfigureAwait(false);
            if (!pre.Ok)
            {
                return new InstallOutcome(InstallStatus.ProcessingFailed, "check_all.py pred: " + pre.Last);
            }

            // what the apply is going to change – before the first write (the variant decides which files are touched)
            var root = ReliefConfig.LoadRoot(ConfigPath);
            var old = ReliefConfig.Entries(root).GetValueOrDefault(mat);
            var wanted = request.Maps.Select(m => m.ToLowerInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            var variant = old?.Variant;
            if (wanted.Count > 0 && variant is null)
            {
                var info = InfoFor(mat, sample, taskPath is not null, cts.Token);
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
            undo = Undo.Take(UndoFiles(mat, variant));
            return await ApplyCoreAsync(taskPath, request, handle, mat, line, root, old, wanted, variant, changedMaps, progress, cts)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return await RollbackAsync(handle, mat, undo, progress).ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _running = null;
                _packing = false;
            }
        }
    }

    private async Task<InstallOutcome> ApplyCoreAsync(string? taskPath, ReliefRequest request, DeployLockHandle handle, string mat, string line,
        JsonObject root, ReliefEntry? old, List<string> wanted, string? variant, List<string> changedMaps, ApplyProgress progress,
        CancellationTokenSource cts)
    {
        var ct = cts.Token;

        // 1. recipe: gloss, environment, gloss mask range (explicit, or automatic when the mask would be empty)
        var tint = Math.Round(Math.Clamp(request.Tint, 0, 1), 2, MidpointRounding.ToEven);
        var env = request.Env == "uvnitr" ? "uvnitr" : "venku";
        var newLine = RecipeOptions.WithEnv(RecipeOptions.With(line, "tint", tint), env);
        if (request.GlossLow is { } gl && request.GlossHigh is { } gh && gh > gl)
        {
            newLine = RecipeOptions.With(RecipeOptions.With(newLine, "gloss_low", gl), "gloss_high", gh);
        }

        if (request.NormalStrength is { } ns)
        {
            // 1 = the asset's own normal map: no option in the recipe (surf.py default)
            var k = Math.Round(Math.Clamp(ns, 0.5, 5), 2, MidpointRounding.ToEven);
            newLine = RecipeOptions.With(newLine, "normal_strength", k == 1 ? null : k.ToString("0.0#", CultureInfo.InvariantCulture));
        }

        if (request.EnvLocal is { } local)
        {
            // env_local=0: fixed cubemap even when the HL2 original reflects the map's cubemap (20 Nov reference floors)
            newLine = RecipeOptions.With(newLine, "env_local", local ? null : "0");
        }

        if (request.GlossAo is { } ao)
        {
            // joints matte: mask × AO (recipe gloss_ao_low/high, pbrtool); off = the options removed
            newLine = RecipeOptions.With(RecipeOptions.With(newLine, "gloss_ao_low", ao ? AoLow.ToString("0.00", CultureInfo.InvariantCulture) : null),
                "gloss_ao_high", ao ? AoHigh.ToString("0.00", CultureInfo.InvariantCulture) : null);
        }

        var autoAfterBuild = request.GlossLow is null && tint > 0 && AutoRange(mat, ref newLine) is null;
        WriteRecipe(mat, newLine);

        // 2. relief.json: the variant in the chosen maps (only maps that can take it: the original without bump lightmaps)
        if (variant is not null && (old is not null || wanted.Count > 0))
        {
            ReliefConfig.Save(ConfigPath, ReliefConfig.With(root, mat, variant, wanted), _writer);
        }

        // 3. maps renamed (only the changed ones), WVT patches of the new map copies
        if (changedMaps.Count > 0)
        {
            progress.Maps = changedMaps;
            foreach (var (script, args) in new[] { ("bsp_rename.py", new[] { "--map=" + string.Join(',', changedMaps) }), ("bsp_wvt_scale.py", Array.Empty<string>()) })
            {
                var r = await Step(handle, script, args, ct).ConfigureAwait(false);
                if (!r.Ok)
                {
                    return Fail(taskPath, $"{script}: {r.Last}");
                }
            }
        }

        // 4. textures + VMT of the material and its variant (surf.py builds the variant from the original's recipe)
        if (await Build(handle, mat, variant is not null && wanted.Count > 0 ? variant : null, ct).ConfigureAwait(false) is { } err)
        {
            return Fail(taskPath, "surf.py: " + err);
        }

        if (autoAfterBuild && AutoRange(mat, ref newLine) is not null)
        {
            WriteRecipe(mat, newLine);
            if (await Build(handle, mat, variant is not null && wanted.Count > 0 ? variant : null, ct).ConfigureAwait(false) is { } err2)
            {
                return Fail(taskPath, "surf.py: " + err2);
            }
        }

        // 5. bump lightmaps (vrad only for maps whose input changed – cached otherwise)
        foreach (var map in wanted)
        {
            progress.Fixes = true;
            var r = await Step(handle, "bsp_bump.py", ["--map=" + map], ct).ConfigureAwait(false);
            if (!r.Ok)
            {
                return Fail(taskPath, $"bsp_bump.py {map}: {r.Last}");
            }
        }

        // 6. pipeline; packing the VPK is the point of no return (the cancel button is refused from then on)
        progress.Fixes = true;
        var materials = variant is not null && wanted.Count > 0 ? new[] { mat, variant } : new[] { mat };
        var d = await deploy.RunLockedAsync(handle, materials, fullScale: false, ct, beforePack: () =>
        {
            lock (_gate)
            {
                ct.ThrowIfCancellationRequested();
                _packing = true;
            }
        }).ConfigureAwait(false);
        if (d.Status == DeployStatus.GameRunning)
        {
            return new InstallOutcome(InstallStatus.WaitingForGame, d.Summary, null, d);
        }

        if (taskPath is null)
        {
            if (d.Ok && variant is not null)
            {
                events.Publish(new ReliefApplied(mat, variant, wanted.Count));
            }

            return new InstallOutcome(d.Ok ? InstallStatus.Deployed : InstallStatus.DeployFailed, d.Summary, null, d);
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

    /// <summary>What a cancelled apply had already touched beyond the snapshot files.</summary>
    private sealed class ApplyProgress
    {
        /// <summary>Maps re-renamed by bsp_rename (their copies are rebuilt from the restored relief.json).</summary>
        public List<string> Maps { get; set; } = [];

        /// <summary>bsp_bump / make_fixes may have run – 0_fixes is regenerated from the restored inputs.</summary>
        public bool Fixes { get; set; }
    }

    /// <summary>Files an apply writes (recipe, relief config, map lists, the material's and the variant's VMT and textures).</summary>
    private IEnumerable<string> UndoFiles(string mat, string? variant)
    {
        yield return ph.Paths.Recipes;
        yield return ConfigPath;
        foreach (var f in new[] { "bsp_rename.json", "bsp_wvt.json", "bsp_bump.json", "phase4_keep.txt" })
        {
            yield return Path.Combine(Root, "out", f);
        }

        var dir = Path.Combine(ph.Paths.CustomSrc, PolyHavenPaths.OutDir, "materials");
        foreach (var m in variant is null ? [mat] : new[] { mat, variant })
        {
            yield return Path.Combine(dir, m.Replace('/', Path.DirectorySeparatorChar) + ".vmt");
            var tag = m.Replace('/', '_');
            foreach (var suffix in new[] { "", "_normal", "_mask" })
            {
                yield return Path.Combine(dir, PolyHavenPaths.OutDir, tag + suffix + ".vtf");
            }
        }
    }

    /// <summary>Contents of files before the apply (null = the file did not exist).</summary>
    private sealed class Undo(Dictionary<string, byte[]?> files)
    {
        public IReadOnlyDictionary<string, byte[]?> Files => files;

        public static Undo Take(IEnumerable<string> paths) =>
            new(paths.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(p => p, p => File.Exists(p) ? File.ReadAllBytes(p) : null,
                StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Puts back what the cancelled apply changed: the snapshot files (the newer versions go to removed\ – nothing is
    /// deleted), then the map copies of the touched maps and 0_fixes from the restored inputs. The VPK was not packed,
    /// so the game still has the state from before Apply.
    /// </summary>
    private async Task<InstallOutcome> RollbackAsync(DeployLockHandle handle, string mat, Undo? undo, ApplyProgress progress)
    {
        var restored = 0;
        foreach (var (path, bytes) in undo?.Files ?? new Dictionary<string, byte[]?>())
        {
            if (bytes is not null)
            {
                restored += _writer.Write(path, bytes).Written ? 1 : 0;
            }
            else if (preserve.MoveAway(path) is not null)
            {
                restored++;
            }
        }

        var steps = new List<(string, string[])>();
        if (progress.Maps.Count > 0)
        {
            steps.Add(("bsp_rename.py", ["--map=" + string.Join(',', progress.Maps)]));
            steps.Add(("bsp_wvt_scale.py", []));
        }

        if (progress.Fixes || progress.Maps.Count > 0)
        {
            steps.Add(("make_fixes.py", []));
        }

        foreach (var (script, args) in steps)
        {
            var r = await Step(handle, script, args, CancellationToken.None).ConfigureAwait(false);
            if (!r.Ok)
            {
                events.Publish(new ReliefCancelled(mat, restored, false));
                return new InstallOutcome(InstallStatus.Cancelled, $"CHYBA vraceni: {script}: {r.Last}");
            }
        }

        events.Publish(new ReliefCancelled(mat, restored, true));
        return new InstallOutcome(InstallStatus.Cancelled, $"vraceno do stavu pred Pouzit (souboru {restored}, hra beze zmeny)");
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

    private InstallOutcome Fail(string? taskPath, string error)
    {
        if (taskPath is null)
        {
            return new InstallOutcome(InstallStatus.ProcessingFailed, error);
        }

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
