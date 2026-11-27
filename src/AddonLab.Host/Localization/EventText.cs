using AddonLab.Core.Deploy;
using AddonLab.Core.Events;
using AddonLab.Core.Install;
using AddonLab.Core.Py;
using AddonLab.Core.Tasks;
using AddonLab.Core.Watch;

namespace AddonLab.Host.Localization;

/// <summary>Localized texts of Core events and task states (ADR-14: Core sends codes, the edge translates).</summary>
public static class EventText
{
    /// <summary>Localized one-line text of an event (key <c>event.&lt;Code&gt;</c>); unknown events → the code.</summary>
    public static string Format(AppEvent e, string language)
    {
        ArgumentNullException.ThrowIfNull(e);
        string T(params object?[] a) => Text.Get("event." + e.Code, language, a);
        return e switch
        {
            OverlayFound o => T(o.Base, string.Join(", ", o.Overlays)),
            CrosshairCorrected c => T(c.Crosshair, c.Material, PyFormat.Fixed(c.Distance, 0)),
            RenamedMaterialResolved r => T(r.Material, r.Original, r.Map),
            BlendFound b => T(b.Base, string.Join(" + ", b.Layers)),
            ReserveCandidates r => T(r.Material, string.Join(", ", r.Candidates.Select(c =>
                $"{c.Id} {VerdictLabel(c.Verdict, language)} {PyFormat.Fixed(c.Corr, 2)}"))),
            LayerWithoutHl2Texture l => T(l.Material, l.Reason),
            SampleAppended s => T(s.Material, StateLabel(TaskState.Parse(s.State), language), s.Folder),
            TaskCreated t => T(t.Base, t.Map ?? "-", string.Join(", ", t.Layers), t.PromptPath),
            TaskStemCollision c => T(c.Material, c.Path, c.ExistingMaterial),
            ImageDetected i => T(i.Image, i.Material),
            ProcessingStarted p => T(p.Image, p.Material),
            ProcessingFailed f => T(f.Material, f.Log, f.Message),
            WatcherStarted w => T(w.Log, w.Surfaces),
            WatcherStopped => T(),
            WatcherError w => T(w.Material ?? "-", w.Message),
            WaitingForGameExit w => T(string.Join(", ", w.Materials)),
            DeployLocked l => T(l.Holder, l.Since, l.Material ?? "-"),
            DeployStepDone d => T(d.Script, d.ExitCode, d.Last),
            DeployStepStarted s => T(s.Script, string.Join(' ', s.Args)),
            Deployed d => T(string.Join(", ", d.Materials), d.Result),
            DeployFailed d => T(string.Join(", ", d.Materials), d.Status, d.Summary),
            AddonLab.Core.PolyHaven.PolyHavenDeployed p => T(p.Material, p.Asset),
            AddonLab.Core.PolyHaven.PolyHavenGlossChanged p => T(p.Material, p.Tint.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)),
            AddonLab.Core.PolyHaven.PolyHavenReverted p => T(p.Material, p.Restored),
            AddonReinstalled a => T(a.Material, a.Addon),
            AddonInstalled a => T(a.Material, a.Addon, a.WorkshopId),
            AddonLab.Core.Relief.ReliefApplied r => T(r.Material, r.Variant, r.Maps),
            AddonLab.Core.Relief.ReliefCancelled c => T(c.Material, c.Restored, c.Ok ? 1 : 0),
            AddonLab.Core.Relief.GlossRangeAdjusted g => T(g.Material, g.Low.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                g.High.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)),
            AddonLab.Core.Prompts.PromptRefineStarted p => T(p.Material),
            AddonLab.Core.Prompts.PromptRefined p => T(p.Material, Text.Get("event.PromptRefined." + p.Outcome, language)),
            AddonLab.Core.Prompts.PromptRefineFailed p => T(p.Material, p.Message),
            SurfaceImageSaved s => T(s.Image, s.Material),
            SurfaceImageRemoved r => T(r.Image, r.Material, r.Backup),
            _ => e.Code,
        };
    }

    /// <summary>Localized label of a task state (state values themselves are data – formats.md §3).</summary>
    public static string StateLabel(TaskState state, string language)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Kind == TaskStateKind.Unknown
            ? state.Text
            : Text.Get("task.state." + state.Kind, language, state.Detail);
    }

    /// <summary>Localized label of a reserve verdict (<c>LEPSI</c>, <c>JINY OBSAH</c>, …); unknown → as is.</summary>
    public static string VerdictLabel(string? verdict, string language) => verdict switch
    {
        "LEPSI" => Text.Get("reserve.verdict.better", language),
        "JINY OBSAH" => Text.Get("reserve.verdict.differentContent", language),
        "ROZMAZANA" => Text.Get("reserve.verdict.blurry", language),
        "NEPRINOS" => Text.Get("reserve.verdict.noGain", language),
        "NOVA" => Text.Get("reserve.verdict.notInHl2", language),
        "CHYBA" => Text.Get("reserve.verdict.error", language),
        null => "-",
        _ => verdict,
    };
}
