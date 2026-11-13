using AddonLab.Core.Py;
using AddonLab.Core.Tasks;

namespace AddonLab.Core.Events;

/// <summary>
/// The oracle's <c>POVRCH:</c> line texts (spec watcher.md §3) – not localized, exactly as <c>povrch.say</c>
/// (consumers: <c>out\povrch_watch.log</c>, <c>al watch --format=legacy</c>, Claude Code Monitor).
/// </summary>
public static class LegacyEventText
{
    public const string Prefix = "POVRCH: ";

    /// <summary>Text without the prefix, or null for events the oracle does not print.</summary>
    public static string? Format(AppEvent e) => e switch
    {
        OverlayFound o => $"PREKRYV nad {o.Base}: {string.Join(", ", o.Overlays)}",
        BlendFound b => $"{b.Base} je prolinaci (WorldVertexTransition): ukoly pro {string.Join(" + ", b.Layers)}",
        ReserveCandidates r => $"REZERVA {r.Material}: "
            + string.Join(", ", r.Candidates.Select(c => $"{c.Id} {c.Verdict ?? "None"} {PyFormat.Fixed(c.Corr, 2)}")),
        LayerWithoutHl2Texture l => $"{l.Material}: bez HL2 textury ({l.Reason}) – rucne",
        SampleAppended s => $"DALSI VZOREK {s.Material} (stav: {s.State ?? "None"}) -> {s.Folder}",
        TaskCreated t => $"UKOL {t.Base} (mapa {t.Map ?? "None"}, vrstvy: {string.Join(", ", t.Layers)}) -> {t.PromptPath}",
        Watch.WatcherStarted w => $"hlidam {w.Log} a {w.Surfaces} (F7 ve hre)",
        Watch.WatcherStopped => "hlidac zastaven",
        Watch.WatcherError { Sample: true } w => $"CHYBA vzorku {w.Material ?? "None"}: {w.Message}",
        Watch.WatcherError w => $"CHYBA: {w.Message}",
        Install.ProcessingStarted p => $"zpracovavam {p.Image} -> {p.Material}",
        Install.ProcessingFailed f => $"CHYBA {f.Material} – viz {f.Log}",
        Install.ImageDetected i => $"novy obrazek {i.Image} -> {i.Material}",
        Deploy.WaitingForGameExit w => $"hotovo ve zdroji: {string.Join(", ", w.Materials)} – nasadim po zavreni hry",
        Deploy.Deployed d => $"NASAZENO {string.Join(", ", d.Materials)}: {d.Result}",
        Deploy.DeployLocked l => $"NASAZENI BEZI: {l.Holder} od {l.Since} ({l.Material ?? "-"})",
        TaskStemCollision c => $"CHYBA {c.Material}: {c.Path} patri materialu {c.ExistingMaterial} – vrstva nezalozena",
        _ => null,
    };

    /// <summary>Full line with the <c>POVRCH: </c> prefix.</summary>
    public static string? Line(AppEvent e) => Format(e) is { } t ? Prefix + t : null;
}
