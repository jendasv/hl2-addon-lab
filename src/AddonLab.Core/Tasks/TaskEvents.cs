using AddonLab.Core.Events;

namespace AddonLab.Core.Tasks;

/// <summary>Reserve candidate shown in the <see cref="ReserveCandidates"/> event.</summary>
public sealed record ReserveCandidate(string Id, string? Verdict, double Corr);

/// <summary>Info overlays drawn over the crosshair material (<c>PREKRYV nad …</c>).</summary>
public sealed record OverlayFound(string Base, IReadOnlyList<string> Overlays) : AppEvent;

/// <summary>
/// App deviation (19 Nov): <c>mat_crosshair</c> reported a material that is not where the view ray first hits the map
/// (d2_coast_07 deck: wood/woodfloor005a under the player, crosshair said the grass below) – the ray hit is used.
/// </summary>
public sealed record CrosshairCorrected(string Crosshair, string Material, double Distance) : AppEvent;

/// <summary>
/// App deviation (19 Nov): the sampled material is our map edit without an HL2 texture (<c>tools\bsp_rename.py</c>,
/// e.g. wood/woodfloor005n on the d2_coast_07 deck); the task is made for the HL2 material at the same place.
/// </summary>
public sealed record RenamedMaterialResolved(string Material, string Original, string Map) : AppEvent;

/// <summary>Blend material → one layer per texture (<c>… je prolinaci …</c>).</summary>
public sealed record BlendFound(string Base, IReadOnlyList<string> Layers) : AppEvent;

/// <summary>Reserve candidates of a new layer (max 3, <c>REZERVA …</c>).</summary>
public sealed record ReserveCandidates(string Material, IReadOnlyList<ReserveCandidate> Candidates) : AppEvent;

/// <summary>Layer without an HL2 texture – has to be done manually (<c>… bez HL2 textury … – rucne</c>).</summary>
public sealed record LayerWithoutHl2Texture(string Material, string Reason) : AppEvent;

/// <summary>A layer already has a task; only the sample was appended (<c>DALSI VZOREK …</c>).</summary>
public sealed record SampleAppended(string Material, string? State, string Folder) : AppEvent;

/// <summary>New layers were written into prompt.txt (<c>UKOL …</c>).</summary>
public sealed record TaskCreated(string Base, string? Map, IReadOnlyList<string> Layers, string PromptPath) : AppEvent;

/// <summary>
/// App deviation (spec tasks.md §4): <c>ukol_&lt;stem&gt;.json</c> of another material already exists – the layer is
/// not created instead of overwriting the other task.
/// </summary>
public sealed record TaskStemCollision(string Material, string ExistingMaterial, string Path) : AppEvent;
