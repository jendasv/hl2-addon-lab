using System.Diagnostics;
using AddonLab.Core.Events;

namespace AddonLab.Core.Deploy;

/// <summary>Is the game running (process <c>hl2.exe</c>)?</summary>
public interface IGameProcess
{
    bool IsRunning();
}

public sealed class GameProcess : IGameProcess
{
    public bool IsRunning()
    {
        var ps = Process.GetProcessesByName("hl2");
        foreach (var p in ps)
        {
            p.Dispose();
        }

        return ps.Length > 0;
    }
}

public enum DeployStatus
{
    Deployed,
    GameRunning,
    Locked,
    StepFailed,
    IncompleteAsset,
    InvalidVmt,
    Mismatch,
}

/// <summary>Result of a deploy: status, oracle-like summary (<c>last</c> of vpk_build or <c>CHYBA script: last</c>), steps.</summary>
public sealed record DeployOutcome(
    DeployStatus Status,
    string Summary,
    IReadOnlyList<StepResult> Steps,
    DeployLockInfo? Holder = null,
    IReadOnlyList<string>? Missing = null,
    string? ArchivedLog = null)
{
    public bool Ok => Status == DeployStatus.Deployed;
}

public sealed record WaitingForGameExit(IReadOnlyList<string> Materials) : AppEvent;

public sealed record DeployLocked(string? Holder, string? Since, string? Material) : AppEvent;

public sealed record DeployStepDone(string Script, int ExitCode, string Last) : AppEvent;

/// <summary>A pipeline step started (<c>check_all.py pred</c>, <c>surf.py build …</c>, <c>vpk_build.py nasad</c>…).</summary>
public sealed record DeployStepStarted(string Script, IReadOnlyList<string> Args) : AppEvent;

public sealed record Deployed(IReadOnlyList<string> Materials, string Result) : AppEvent;

public sealed record DeployFailed(IReadOnlyList<string> Materials, DeployStatus Status, string Summary) : AppEvent;

/// <summary>
/// Deploy of <c>custom_src</c> into the game (PLAN §10, spec deploy.md §2), always under <see cref="DeployLock"/> and only
/// with the game closed: mask_audit → scale_fix_update | make_fixes → check_all po (incomplete asset of a deployed
/// material = stop) → vpk_build nasad --ok (must end with "lisi se 0") → archive console.log.
/// </summary>
public sealed class DeployService(DeployLock deployLock, PythonPipeline pipeline, IGameProcess game, IEventBus events, TimeProvider time)
{
    public DeployLock Lock => deployLock;

    public PythonPipeline Pipeline => pipeline;

    public IGameProcess Game => game;

    /// <summary>Takes the lock or reports <see cref="DeployLocked"/> and returns null.</summary>
    public DeployLockHandle? TryLock(string holder, string? material, out DeployLockInfo? lockedBy)
    {
        lockedBy = null;
        try
        {
            return deployLock.Acquire(holder, material);
        }
        catch (DeployLockedException ex)
        {
            lockedBy = ex.Holder;
            events.Publish(new DeployLocked(ex.Holder.Holder, ex.Holder.Since, ex.Holder.Material));
            return null;
        }
    }

    /// <summary>Full deploy with its own lock.</summary>
    public async Task<DeployOutcome> DeployAsync(string holder, IReadOnlyList<string> materials, bool fullScale, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(materials);
        if (game.IsRunning())
        {
            events.Publish(new WaitingForGameExit(materials));
            return new DeployOutcome(DeployStatus.GameRunning, "hra bezi", []);
        }

        using var handle = TryLock(holder, materials.Count == 1 ? materials[0] : null, out var by);
        if (handle is null)
        {
            return new DeployOutcome(DeployStatus.Locked, by!.Message, [], by);
        }

        return await RunLockedAsync(handle, materials, fullScale, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The pipeline under a lock that the caller already holds (InstallService: check_all pred → processing → this).</summary>
    /// <remarks><c>beforePack</c> is called right before packing the VPK (the point of no return); may throw
    /// <see cref="OperationCanceledException"/> to stop. With it, packing ignores the cancellation token:
    /// a half-packed VPK must never be left behind.</remarks>
    public async Task<DeployOutcome> RunLockedAsync(DeployLockHandle handle, IReadOnlyList<string> materials, bool fullScale, CancellationToken cancellationToken,
        Action? beforePack = null)
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(materials);
        var steps = new List<StepResult>();

        var ct = cancellationToken;
        async Task<StepResult?> Step(string script, params string[] args)
        {
            var r = await pipeline.RunAsync(script, args, handle.Token, ct).ConfigureAwait(false);
            steps.Add(r);
            events.Publish(new DeployStepDone(script, r.ExitCode, r.Last));
            return r.Ok ? r : null;
        }

        DeployOutcome Fail(DeployStatus status, string summary, IReadOnlyList<string>? missing = null)
        {
            events.Publish(new DeployFailed(materials, status, summary));
            return new DeployOutcome(status, summary, steps, Missing: missing);
        }

        foreach (var (script, args) in new[] { ("mask_audit.py", Array.Empty<string>()), (fullScale ? "scale_fix_update.py" : "make_fixes.py", []) })
        {
            if (await Step(script, args).ConfigureAwait(false) is null)
            {
                return Fail(DeployStatus.StepFailed, $"CHYBA tools/{script}: {steps[^1].Last}");
            }
        }

        if (await Step("check_all.py", "po").ConfigureAwait(false) is not { } po)
        {
            return Fail(DeployStatus.StepFailed, $"CHYBA tools/check_all.py: {steps[^1].Last}");
        }

        var missing = PythonPipeline.MissingTextures(po.Stdout);
        var ours = materials.Select(PythonPipeline.VmtOf).Intersect(missing, StringComparer.OrdinalIgnoreCase).ToList();
        if (ours.Count > 0)
        {
            return Fail(DeployStatus.IncompleteAsset, "chybejici textury: " + string.Join(", ", ours), ours);
        }

        // any unreadable VMT stops the deploy (baseline 13 Nov = 0): the engine would show the checkerboard
        if (PythonPipeline.InvalidVmtCount(po.Stdout) is > 0)
        {
            var bad = Pipeline.InvalidVmts();
            return Fail(DeployStatus.InvalidVmt, "neplatne VMT: " + string.Join(", ", bad.Take(5)) + (bad.Count > 5 ? ", ..." : ""), bad);
        }

        if (game.IsRunning())
        {
            events.Publish(new WaitingForGameExit(materials));
            return new DeployOutcome(DeployStatus.GameRunning, "hra bezi", steps);
        }

        if (beforePack is not null)
        {
            beforePack();
            ct = CancellationToken.None;
        }

        if (await Step("vpk_build.py", "nasad", "--ok").ConfigureAwait(false) is not { } vpk)
        {
            return Fail(DeployStatus.StepFailed, $"CHYBA tools/vpk_build.py: {steps[^1].Last}");
        }

        // "beze zmeny": nothing to pack (e.g. re-processing produced identical files) -> nasad skips its check, run it alone
        if (vpk.Last == PythonPipeline.NothingToPack)
        {
            if (await Step("vpk_build.py", "kontrola").ConfigureAwait(false) is not { } check)
            {
                return Fail(DeployStatus.Mismatch, steps[^1].Last);
            }

            vpk = check;
        }

        if (!PythonPipeline.DeployMatches(vpk.Last))
        {
            return Fail(DeployStatus.Mismatch, vpk.Last);
        }

        var archived = game.IsRunning() ? null : pipeline.ArchiveConsoleLog(time.GetLocalNow());
        events.Publish(new Deployed(materials, vpk.Last));
        return new DeployOutcome(DeployStatus.Deployed, vpk.Last, steps, ArchivedLog: archived, Missing: missing);
    }
}
