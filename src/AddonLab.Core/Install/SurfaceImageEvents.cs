using AddonLab.Core.Events;

namespace AddonLab.Core.Install;

/// <summary>
/// A generator image of a layer was saved into <c>surfaces\</c> (paste, drop, region crop); <paramref name="Source"/> =
/// a pasted source <c>&lt;stem&gt;_zdroj_NN.png</c> for the region editor, not an installable image.
/// </summary>
public sealed record SurfaceImageSaved(string Material, string Image, bool Source) : AppEvent;

/// <summary>A generator image of a layer was moved to <c>removed\</c> (<paramref name="Backup"/>) – nothing is deleted.</summary>
public sealed record SurfaceImageRemoved(string Material, string Image, string Backup) : AppEvent;
