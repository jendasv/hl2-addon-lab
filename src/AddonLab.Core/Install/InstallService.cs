using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.Preservation;
using AddonLab.Core.Py;
using AddonLab.Core.Surface;
using AddonLab.Core.Tasks;
using AddonLab.Imaging.Png;
using AddonLab.Imaging.Vtf;

namespace AddonLab.Core.Install;

/// <summary>A generator image for a task layer (<c>surfaces\&lt;stem&gt;_NN.png</c>).</summary>
public sealed record ImageCandidate(string TaskPath, string Material, string Stem, string Image, string Key);

public sealed record ImageDetected(string Image, string Material) : AppEvent;

public sealed record ProcessingStarted(string Image, string Material) : AppEvent;

public sealed record ProcessingFailed(string Material, string Log, string Message) : AppEvent;

public enum InstallStatus
{
    Deployed,
    Processed,
    WaitingForGame,
    Locked,
    ProcessingFailed,
    DeployFailed,

    /// <summary>Stopped by the user and undone (the game has the state from before).</summary>
    Cancelled,
}

public sealed record InstallOutcome(InstallStatus Status, string Summary, string? Preview = null, DeployOutcome? Deploy = null);

/// <summary>Paths of the install: generator images, addon source, the watcher state with <c>obrazky</c>.</summary>
public sealed record InstallPaths(string Surfaces, string CustomSrc, string StateFile, string TasksRoot);

/// <summary>
/// Install of a generator image by a button (PLAN §6.2, ADR-12, spec watcher.md §2): deploy lock → check_all pred →
/// OwnSurface → preview <c>novy_&lt;stem&gt;.png</c> → task state → (game closed and not "process only") the deploy
/// pipeline under the same lock → <c>NASAZENO …</c>. Nothing is processed automatically – images are only detected.
/// </summary>
public sealed partial class InstallService(
    InstallPaths paths,
    DeployService deploy,
    Func<string?, OwnSurface> ownSurface,
    PreservingWriter writer,
    IEventBus events,
    TimeProvider time,
    SurfaceSwitch? surfaceSwitch = null)
{
    public const string Holder = "app";

    /// <summary>Key in the task JSON: the last processing needs <c>scale_fix_update</c> (app addition, legacy keeps unknown keys).</summary>
    public const string FullScaleKey = "plne_meritko";

    public static readonly TimeSpan MinAge = TimeSpan.FromSeconds(3);

    public InstallPaths Paths => paths;

    /// <summary>
    /// Images matching a layer (<c>re.match(re.escape(soubor) + r"_\d+\.png$", f, re.I)</c>, older than 3 s) that were not
    /// processed yet (key <c>"&lt;file&gt;|&lt;int mtime&gt;"</c> not in <c>obrazky</c>).
    /// </summary>
    /// <summary>
    /// The texture has a fixed layout mapped onto the geometry (analysis <c>bezesva</c> false – door, window, trim): the
    /// edge blend must not crop and rescale it (user 18 Nov, plasterwall029e).
    /// </summary>
    public static bool KeepsLayout(TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task.Root["rozbor"]?["bezesva"] is JsonValue v && v.TryGetValue(out bool seamless) && !seamless;
    }

    public IReadOnlyList<ImageCandidate> Scan()
    {
        var result = new List<ImageCandidate>();
        if (!Directory.Exists(paths.Surfaces))
        {
            return result;
        }

        var seen = LoadState()["obrazky"] as JsonObject;
        var files = Directory.EnumerateFiles(paths.Surfaces).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        var now = time.GetUtcNow();
        foreach (var taskPath in TaskFile.Discover(paths.TasksRoot))
        {
            var u = TaskFile.Load(taskPath);
            if (u.Stem is not { } stem || u.Material is not { } mat)
            {
                continue;
            }

            var re = new Regex("^" + Regex.Escape(stem) + @"_\d+\.png\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            foreach (var f in files.Where(f => re.IsMatch(f!)))
            {
                var full = Path.Combine(paths.Surfaces, f!);
                var mtime = File.GetLastWriteTimeUtc(full);
                if (now - mtime <= MinAge)
                {
                    continue;
                }

                var key = $"{f}|{((DateTimeOffset)mtime).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}";
                if (seen?.ContainsKey(key) != true)
                {
                    result.Add(new ImageCandidate(taskPath, mat, stem, full, key));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Publishes <see cref="ImageDetected"/> for new candidates (UI: "ready to install"); <paramref name="image"/> = only
    /// that file (an image just saved by the app – detected once it is older than <see cref="MinAge"/>).
    /// </summary>
    public IReadOnlyList<ImageCandidate> Detect(string? image = null)
    {
        var found = Scan().Where(c => image is null || string.Equals(c.Image, image, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var c in found)
        {
            events.Publish(new ImageDetected(Path.GetFileName(c.Image), c.Material));
        }

        return found;
    }

    /// <summary>Installs <paramref name="image"/> for the task layer in <paramref name="taskPath"/>.</summary>
    /// <param name="taskPath">The layer's <c>ukol_&lt;stem&gt;.json</c>.</param>
    /// <param name="image">Generator image (<c>surfaces\&lt;stem&gt;_NN.png</c> or any PNG).</param>
    /// <param name="processOnly">Only process and preview, no deploy.</param>
    /// <param name="upscaler">Upscaler id for this surface (ADR-19); null = from the settings.</param>
    /// <param name="cancellationToken">Cancels the processing / pipeline step.</param>
    public async Task<InstallOutcome> InstallAsync(string taskPath, string image, bool processOnly, string? upscaler, CancellationToken cancellationToken)
    {
        var u = TaskFile.Load(taskPath);
        var mat = u.Material ?? throw new InvalidDataException($"Task without material: {taskPath}");
        var stem = u.Stem ?? throw new InvalidDataException($"Task without soubor: {taskPath}");
        using var handle = deploy.TryLock(Holder, mat, out var by);
        if (handle is null)
        {
            return new InstallOutcome(InstallStatus.Locked, by!.Message);
        }

        var dir = Path.GetDirectoryName(taskPath)!;
        if (!processOnly && IsProcessed(u, Path.GetFileName(image)))
        {
            // the source in custom_src is already this image ("process only" before): deploy only, no second processing
            return await DeployProcessedAsync(handle, taskPath, u, mat, PreviewOf(dir, stem), cancellationToken).ConfigureAwait(false);
        }

        await deploy.Pipeline.RunAsync("check_all.py", ["pred"], handle.Token, cancellationToken).ConfigureAwait(false);
        events.Publish(new ProcessingStarted(Path.GetFileName(image), mat));
        var logPath = Path.Combine(dir, $"zpracovani_{stem}.log");
        OwnSurfaceResult r;
        try
        {
            r = await ownSurface(upscaler).RunAsync(image, mat, u.Options, cancellationToken, KeepsLayout(u)).ConfigureAwait(false);
            writer.Write(logPath, PyText.Encode(r.Log, PyText.Utf8)); // text mode -> CRLF like the oracle
        }
        catch (OwnSurfaceException ex)
        {
            writer.Write(logPath, PyText.Encode(ex.Log + ex.Message + "\n", PyText.Utf8));
            u.StateText = TaskState.ProcessingError(stem);
            u.Save(taskPath, writer);
            events.Publish(new ProcessingFailed(mat, logPath, ex.Message));
            return new InstallOutcome(InstallStatus.ProcessingFailed, ex.Message);
        }

        var preview = WritePreview(u, dir, stem);
        u.StateText = TaskState.SourceReadyText;
        u.Image = Path.GetFileName(image);
        if (r.FullScale)
        {
            u.Root[FullScaleKey] = true;
        }
        else
        {
            u.Root.Remove(FullScaleKey);
        }

        u.Save(taskPath, writer);
        MarkSeen(image, mat);
        UpdatePrompt(taskPath, u, "zpracováno, čeká na nasazení");
        if (processOnly)
        {
            return new InstallOutcome(InstallStatus.Processed, r.Color, preview);
        }

        return await DeployProcessedAsync(handle, taskPath, u, mat, preview, cancellationToken, r.Color).ConfigureAwait(false);
    }

    /// <summary>Whether <paramref name="imageName"/> is the task's processed source still waiting for a deploy.</summary>
    public static bool IsProcessed(string taskPath, string imageName) => IsProcessed(TaskFile.Load(taskPath), imageName);

    private static bool IsProcessed(TaskFile u, string imageName) =>
        u.State.Kind == TaskStateKind.SourceReady && string.Equals(u.Image, imageName, StringComparison.OrdinalIgnoreCase);

    private static string? PreviewOf(string dir, string stem) =>
        Path.Combine(dir, $"novy_{stem}.png") is var p && File.Exists(p) ? p : null;

    private async Task<InstallOutcome> DeployProcessedAsync(DeployLockHandle handle, string taskPath, TaskFile u, string mat, string? preview,
        CancellationToken cancellationToken, string? color = null)
    {
        if (deploy.Game.IsRunning())
        {
            events.Publish(new WaitingForGameExit([mat]));
            return new InstallOutcome(InstallStatus.WaitingForGame, color ?? mat, preview);
        }

        surfaceSwitch?.ClearForImage(taskPath); // Poly Haven / an addon VMT would win over our texture
        var d = await deploy.RunLockedAsync(handle, [mat], (bool?)u.Root[FullScaleKey] == true, cancellationToken).ConfigureAwait(false);
        MarkDeployed([taskPath], d);
        return new InstallOutcome(d.Ok ? InstallStatus.Deployed : d.Status == DeployStatus.GameRunning ? InstallStatus.WaitingForGame : InstallStatus.DeployFailed,
            d.Summary, preview, d);
    }

    /// <summary>Tasks processed but not deployed yet (state <c>zdroj hotov, ceka na nasazeni</c>).</summary>
    public IReadOnlyList<string> Pending() =>
        TaskFile.Discover(paths.TasksRoot).Where(p => TaskFile.Load(p).State.Kind == TaskStateKind.SourceReady).ToList();

    /// <summary>Deploys all pending tasks at once (oracle: the watcher deploys everything pending when the game is closed).</summary>
    public async Task<DeployOutcome> DeployPendingAsync(CancellationToken cancellationToken)
    {
        var pending = Pending();
        var tasks = pending.Select(TaskFile.Load).ToList();
        var full = tasks.Any(t => (bool?)t.Root[FullScaleKey] == true);
        var materials = tasks.Select(t => t.Material!).Distinct(StringComparer.Ordinal).ToList();
        if (deploy.Game.IsRunning())
        {
            events.Publish(new WaitingForGameExit(materials));
            return new DeployOutcome(DeployStatus.GameRunning, "hra bezi", []);
        }

        // like DeployService.DeployAsync, but under the lock our textures are made to win first
        using var handle = deploy.TryLock(Holder, materials.Count == 1 ? materials[0] : null, out var by);
        if (handle is null)
        {
            return new DeployOutcome(DeployStatus.Locked, by!.Message, [], by);
        }

        foreach (var p in pending)
        {
            surfaceSwitch?.ClearForImage(p);
        }

        var d = await deploy.RunLockedAsync(handle, materials, full, cancellationToken).ConfigureAwait(false);
        MarkDeployed(pending, d);
        return d;
    }

    private void MarkDeployed(IEnumerable<string> taskPaths, DeployOutcome d)
    {
        if (d.Status is not (DeployStatus.Deployed or DeployStatus.StepFailed or DeployStatus.Mismatch or DeployStatus.IncompleteAsset or DeployStatus.InvalidVmt))
        {
            return; // game running / locked: stays pending
        }

        var stamp = time.GetLocalNow().ToString("dd. MM. HH:mm", CultureInfo.InvariantCulture);
        foreach (var p in taskPaths)
        {
            var u = TaskFile.Load(p);
            if (d.Ok && u.Image is { } image)
            {
                DeployHistory.Append(u, InstalledKind.Image, image, time.GetLocalNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            }

            u.StateText = d.Ok ? $"NASAZENO {stamp} ({d.Summary})" : $"CHYBA nasazeni ({d.Summary})";
            u.Save(p, writer);
            UpdatePrompt(p, u, d.Ok ? $"nasazeno {stamp}" : "chyba nasazení – viz stav úkolu");
        }
    }

    /// <summary>Next free <c>surfaces\&lt;stem&gt;_NN.png</c> (max existing number + 1, two digits).</summary>
    public string NextImageName(string stem)
    {
        var re = new Regex("^" + Regex.Escape(stem) + @"_(\d+)\.png\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var max = Directory.Exists(paths.Surfaces)
            ? Directory.EnumerateFiles(paths.Surfaces).Select(f => re.Match(Path.GetFileName(f))).Where(m => m.Success)
                .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max()
            : 0;
        return $"{stem}_{(max + 1).ToString("D2", CultureInfo.InvariantCulture)}.png";
    }

    /// <summary>
    /// prompt.txt of the task: <c>Poslední obrázek: &lt;image&gt; – &lt;status&gt;</c> and <c>Ulož jako</c> → next free file, so a
    /// new version is not saved over / without a number (user 13 Nov). Only these lines change, through Preserve.
    /// </summary>
    private void UpdatePrompt(string taskPath, TaskFile u, string status)
    {
        var pt = Path.Combine(Path.GetDirectoryName(taskPath)!, "prompt.txt");
        if (u.Material is not { } mat || u.Stem is not { } stem || u.Image is not { } img || !File.Exists(pt))
        {
            return;
        }

        var pf = PromptFile.Load(pt);
        if (pf.TrySetImageLines(mat, stem, NextImageName(stem), $"{img} – {status}"))
        {
            writer.Write(pt, pf.ToBytes());
        }
    }

    /// <summary>Preview from the processed VTF (<c>rozbor.basetex</c>, mip ≤ 1024) like <c>process_image</c>.</summary>
    private string? WritePreview(TaskFile u, string dir, string stem)
    {
        var basetex = (string?)u.Root["rozbor"]?["basetex"] ?? u.Material;
        var vtf = Path.Combine(paths.CustomSrc, "hd_aa_vlastni_povrchy", "materials", basetex!.Replace('/', Path.DirectorySeparatorChar) + ".vtf");
        if (!File.Exists(vtf))
        {
            return null;
        }

        var png = Path.Combine(dir, $"novy_{stem}.png");
        writer.Write(png, PngCodec.EncodeRgb(VtfDecoder.Decode(File.ReadAllBytes(vtf), 1024).Image));
        return png;
    }

    private JsonObject LoadState() =>
        File.Exists(paths.StateFile) && PyJson.Parse(File.ReadAllText(paths.StateFile)) is JsonObject o ? o : [];

    /// <summary>Records the image in <c>obrazky</c> (after success – an error stays retryable; spec watcher.md §2).</summary>
    private void MarkSeen(string image, string material)
    {
        var state = LoadState();
        if (state["obrazky"] is not JsonObject seen)
        {
            seen = [];
            state["obrazky"] = seen;
        }

        var mtime = ((DateTimeOffset)File.GetLastWriteTimeUtc(image)).ToUnixTimeSeconds();
        seen[$"{Path.GetFileName(image)}|{mtime.ToString(CultureInfo.InvariantCulture)}"] = material;
        Directory.CreateDirectory(Path.GetDirectoryName(paths.StateFile)!);
        File.WriteAllBytes(paths.StateFile, PyText.Encode(PyJson.Dumps(state, indent: 1, ensureAscii: true), PyText.Utf8));
    }
}
