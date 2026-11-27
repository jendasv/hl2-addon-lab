using System.Globalization;
using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.PolyHaven;
using AddonLab.Core.Preservation;
using AddonLab.Core.Reserve;
using AddonLab.Core.Tasks;
using AddonLab.Imaging.Png;
using AddonLab.Imaging.Vtf;

namespace AddonLab.Core.Install;

/// <summary>An addon's version of a layer was installed again (its files back from <c>removed\</c>, ours moved away).</summary>
public sealed record AddonReinstalled(string Material, string Addon) : AppEvent;

/// <summary>A workshop addon's version of a layer was installed (into <c>custom_src\hd_ws_&lt;id&gt;</c>) and deployed.</summary>
public sealed record AddonInstalled(string Material, string Addon, string WorkshopId) : AppEvent;

/// <summary>
/// Switching the layer between the sources of the card "Installed surfaces" (user 26 Nov): what would win over the target
/// is moved to <c>removed\</c> through Preserve (never deleted) and the files of an addon that a switch moved are recorded
/// in the history (<see cref="DeployHistory"/>), so the addon can come back. Image and Poly Haven installs run their own
/// services; this class adds what they need to win and the addon install.
/// </summary>
public sealed class SurfaceSwitch(SurfaceSources sources, PolyHavenInstall polyHaven, DeployService deploy, Preserve preserve, IEventBus events,
    TimeProvider time)
{
    private readonly PreservingWriter _writer = new(preserve);

    public SurfaceSources Sources => sources;

    /// <summary>
    /// Before deploying our image (caller holds the deploy lock): VMTs that win and do not use the layer's base texture
    /// (Poly Haven's – withdrawn with its recipe line –, an addon's with its own texture names) are moved away, so the
    /// texture in <c>hd_aa_vlastni_povrchy</c> is what the game shows. Returns the moved files.
    /// </summary>
    public IReadOnlyList<string> ClearForImage(string taskPath)
    {
        var task = TaskFile.Load(taskPath);
        var mat = task.Material ?? throw new InvalidDataException($"Task without material: {taskPath}");
        var tex = SurfaceSources.BaseTexture(task);
        var moved = new List<string>();
        sources.NoteCurrent(task, Date());
        foreach (var addon in sources.Addons().Where(a => !Is(a, SurfaceSources.FixesAddon)))
        {
            var vmt = sources.FilePath(addon, SurfaceSources.VmtRel(mat));
            if (!File.Exists(vmt))
            {
                continue;
            }

            if (Is(addon, DeployHistory.OwnAddon))
            {
                break;
            }

            if (Is(addon, DeployHistory.PolyHavenAddon))
            {
                polyHaven.Withdraw(task);
                moved.Add(vmt);
                continue;
            }

            if (string.Equals(SurfaceSources.VmtKey(vmt, "$basetexture"), tex, StringComparison.OrdinalIgnoreCase))
            {
                break; // it shows our texture (ours is ahead of every addon but 0_*)
            }

            if (preserve.MoveAway(vmt) is { } backup)
            {
                DeployHistory.SetBackup(task, vmt, backup);
                moved.Add(vmt);
            }
        }

        if (moved.Count > 0)
        {
            task.Save(taskPath, _writer);
        }

        return moved;
    }

    /// <summary>
    /// Installs the addon's version of the layer again: deploy lock → check_all pred → the addon's files back from their
    /// backups (copies – the backups stay) → what would win over the addon moved away (VMTs ahead of it, our textures of the
    /// names its VMT uses; Poly Haven withdrawn) → the pipeline with the full scale fix (the addon's HD textures need their
    /// own) → check that the addon wins → state and history.
    /// </summary>
    public async Task<InstallOutcome> ReinstallAddonAsync(string taskPath, string addon, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(addon);
        var u = TaskFile.Load(taskPath);
        var mat = u.Material ?? throw new InvalidDataException($"Task without material: {taskPath}");
        if (DeployHistory.Find(u, InstalledKind.Addon, addon) is not { } record)
        {
            return new InstallOutcome(InstallStatus.ProcessingFailed, $"addon {addon} neni v evidenci nasazeni vrstvy");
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
        var task = TaskFile.Load(taskPath);
        sources.NoteCurrent(task, Date());

        // 1. the addon's files back (a file that is there again is left alone)
        foreach (var (path, backup) in DeployHistory.Files(record))
        {
            if (!File.Exists(path) && backup is not null && File.Exists(backup))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.Copy(backup, path);
                DeployHistory.SetBackup(task, path, null);
            }
        }

        var files = sources.AddonFiles(addon, task);
        if (files.Count == 0)
        {
            task.Save(taskPath, _writer);
            return new InstallOutcome(InstallStatus.ProcessingFailed, $"addon {addon} uz nema soubory materialu {mat} (ani zalohy)");
        }

        return await WinAndDeployAsync(taskPath, task, addon, handle, () => new AddonReinstalled(mat, addon), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// "Install from addon" (user 26 Nov): deploy lock → check_all pred → completeness → the addon's VMT and textures
    /// from the workshop into <c>custom_src\hd_ws_&lt;id&gt;</c> (a file already there is preserved first; phase 4 copies of the
    /// same names in <c>0_tex</c> moved away, like <c>install_rezerva.py</c>) → what wins over it moved away → the pipeline
    /// with the full scale fix → check that the addon wins → history. Afterwards it is an ordinary addon tile.
    /// </summary>
    public async Task<InstallOutcome> InstallFromWorkshopAsync(string taskPath, AddonCandidates candidates, string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentException.ThrowIfNullOrEmpty(id);
        var u = TaskFile.Load(taskPath);
        var mat = u.Material ?? throw new InvalidDataException($"Task without material: {taskPath}");
        if (candidates.Workshop.Find(id) is not { } ws)
        {
            return new InstallOutcome(InstallStatus.ProcessingFailed, $"addon {id} neni ve workshopu");
        }

        var plan = candidates.Files(ws, u);
        if (plan.Files.Count == 0)
        {
            return new InstallOutcome(InstallStatus.ProcessingFailed, $"addon {id} nema soubory materialu {mat}");
        }

        if (plan.Missing.Count > 0)
        {
            return new InstallOutcome(InstallStatus.ProcessingFailed, $"addon {id} je neuplny (chybi {string.Join(", ", plan.Missing)})");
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
        var task = TaskFile.Load(taskPath);
        sources.NoteCurrent(task, Date());

        var addon = AddonCandidates.FolderOf(id);
        var copied = new List<string>();
        foreach (var rel in plan.Files)
        {
            var file = rel.Replace('/', Path.DirectorySeparatorChar);
            Move(task, Path.Combine(sources.CustomSrc, SurfaceSources.Phase4Addon, file));
            var target = sources.FilePath(addon, file);
            _writer.Write(target, ws.Source.Read(rel));
            copied.Add(target);
        }

        DeployHistory.NoteAddon(task, addon, copied, Date());
        return await WinAndDeployAsync(taskPath, task, addon, handle, () => new AddonInstalled(mat, addon, id), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Shared end of an addon install: what would win over <paramref name="addon"/> moved away, the pipeline with the full
    /// scale fix, the check that the addon wins, state, history and the deployed-look preview.
    /// </summary>
    private async Task<InstallOutcome> WinAndDeployAsync(string taskPath, TaskFile task, string addon, DeployLockHandle handle, Func<AppEvent> done,
        CancellationToken cancellationToken)
    {
        var mat = task.Material!;

        // 2. what wins over the addon
        var vmtRel = SurfaceSources.VmtRel(mat);
        var addonVmt = sources.FilePath(addon, vmtRel);
        var ownVmt = File.Exists(addonVmt);
        var tex = SurfaceSources.BaseTexture(task);
        var textures = ownVmt ? SurfaceSources.Textures(addonVmt) : new[] { tex, (string?)task.Root["rozbor"]?["bump"] }.OfType<string>().ToList();
        var ahead = sources.Addons().TakeWhile(a => !Is(a, addon)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // VMTs: Poly Haven (ours) is withdrawn wherever it stands; with its own VMT every other one ahead of it moves away;
        // without, every VMT that does not just name the HL2 texture (ours carries the scale of our image, other addons
        // their own textures) until one that does – that one shows the addon's texture
        var settled = false;
        foreach (var other in sources.Addons().Where(a => !Is(a, SurfaceSources.FixesAddon) && !Is(a, addon)))
        {
            var vmt = sources.FilePath(other, vmtRel);
            if (!File.Exists(vmt))
            {
                continue;
            }

            if (Is(other, DeployHistory.PolyHavenAddon))
            {
                polyHaven.Withdraw(task);
                continue;
            }

            if (settled || (ownVmt && !ahead.Contains(other)))
            {
                continue;
            }

            if (!ownVmt && !Is(other, DeployHistory.OwnAddon)
                && string.Equals(SurfaceSources.VmtKey(vmt, "$basetexture"), tex, StringComparison.OrdinalIgnoreCase))
            {
                settled = true;
                continue;
            }

            Move(task, vmt);
        }

        // textures of the same names ahead of it (not 0_tex: phase 4 copies of addon textures, kept by phase4_keep)
        foreach (var other in ahead.Where(a => !Is(a, SurfaceSources.FixesAddon) && !Is(a, SurfaceSources.Phase4Addon)))
        {
            foreach (var t in textures)
            {
                Move(task, sources.FilePath(other, SurfaceSources.VtfRel(t)));
            }
        }

        task.Save(taskPath, _writer);
        var d = await deploy.RunLockedAsync(handle, [mat], fullScale: true, cancellationToken).ConfigureAwait(false);
        if (d.Status == DeployStatus.GameRunning)
        {
            return new InstallOutcome(InstallStatus.WaitingForGame, d.Summary, null, d);
        }

        var t2 = TaskFile.Load(taskPath);
        var now = sources.Current(t2);
        var stamp = time.GetLocalNow().ToString("dd. MM. HH:mm", CultureInfo.InvariantCulture);
        if (d.Ok && !(now.Kind == InstalledKind.Addon && Is(now.Addon, addon)))
        {
            t2.StateText = $"CHYBA nasazeni addonu {addon}: vyhrava {now.Addon ?? "HL2"}";
            t2.Save(taskPath, _writer);
            return new InstallOutcome(InstallStatus.DeployFailed, $"nasazeno, ale material {mat} bere hra z {now.Addon ?? "HL2"}, ne z {addon}", null, d);
        }

        if (d.Ok)
        {
            DeployHistory.Append(t2, InstalledKind.Addon, addon, Date());
        }

        t2.StateText = d.Ok ? $"NASAZENO {stamp} (addon {addon}; {d.Summary})" : $"CHYBA nasazeni ({d.Summary})";
        t2.Save(taskPath, _writer);
        var preview = d.Ok ? WritePreview(taskPath, t2, addon) : null;
        if (d.Ok)
        {
            events.Publish(done());
        }

        return new InstallOutcome(d.Ok ? InstallStatus.Deployed : InstallStatus.DeployFailed, d.Summary, preview, d);
    }

    /// <summary>
    /// <c>novy_&lt;stem&gt;.png</c> (the "deployed look" preview of the detail) from the addon's base texture; the old one
    /// goes to <c>removed\</c>. Null when the addon has no readable base texture.
    /// </summary>
    public string? WritePreview(string taskPath, TaskFile task, string addon)
    {
        ArgumentNullException.ThrowIfNull(task);
        var vtf = sources.AddonBaseTexture(addon, task);
        if (!File.Exists(vtf))
        {
            return null;
        }

        byte[] encoded;
        try
        {
            encoded = PngCodec.EncodeRgb(VtfDecoder.Decode(File.ReadAllBytes(vtf), 1024).Image);
        }
#pragma warning disable CA1031 // an unreadable addon texture leaves the old preview; the deploy itself is done
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }

        var png = Path.Combine(Path.GetDirectoryName(taskPath)!, $"novy_{task.Stem}.png");
        _writer.Write(png, encoded);
        return png;
    }

    private void Move(TaskFile task, string path)
    {
        if (File.Exists(path) && preserve.MoveAway(path) is { } backup)
        {
            DeployHistory.SetBackup(task, path, backup);
        }
    }

    private string Date() => time.GetLocalNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static bool Is(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
