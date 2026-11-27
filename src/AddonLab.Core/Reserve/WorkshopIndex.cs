using AddonLab.Core.GameFs;

namespace AddonLab.Core.Reserve;

/// <summary>
/// A workshop addon (<c>workshop\content\220\&lt;id&gt;</c>): its files as a search path (<c>*_dir.vpk</c>, else the folder –
/// like <c>rezerva.open_addon</c>) and the title (name of its <c>*.txt</c> file, e.g. <c>4k_bills</c>).
/// </summary>
public sealed record WorkshopAddon(string Id, string? Title, Source Source, long Stamp);

/// <summary>
/// The addons of the Steam workshop folder, indexed in memory (all VPK directories together are ~2 MB, so a full scan
/// is well under a second). An addon is read again only when its VPK directory (or folder) changed.
/// </summary>
public sealed class WorkshopIndex(string workshopRoot)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, WorkshopAddon> _addons = new(StringComparer.Ordinal);

    public string Root => workshopRoot;

    /// <summary>Addons in id order (ordinal); unreadable VPKs are skipped.</summary>
    public IReadOnlyList<WorkshopAddon> Addons()
    {
        if (!Directory.Exists(workshopRoot))
        {
            return [];
        }

        lock (_gate)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dir in Directory.EnumerateDirectories(workshopRoot))
            {
                var id = Path.GetFileName(dir);
                seen.Add(id);
                var vpk = Directory.EnumerateFiles(dir, "*_dir.vpk").Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                var stamp = vpk is null ? Directory.GetLastWriteTimeUtc(dir).Ticks : File.GetLastWriteTimeUtc(vpk).Ticks ^ new FileInfo(vpk).Length;
                if (_addons.TryGetValue(id, out var known) && known.Stamp == stamp)
                {
                    continue;
                }

                try
                {
                    var source = vpk is null
                        ? new Source("ws" + id, SourceKind.Dir, dir, rel => !rel.StartsWith("materials/", StringComparison.Ordinal))
                        : new Source("ws" + id, SourceKind.Vpk, vpk);
                    var title = Directory.EnumerateFiles(dir, "*.txt").Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).FirstOrDefault();
                    _addons[id] = new WorkshopAddon(id, title, source, stamp);
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                {
                    _addons.Remove(id); // a broken or half-downloaded addon is no candidate
                }
            }

            foreach (var gone in _addons.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                _addons.Remove(gone);
            }

            return _addons.Values.OrderBy(a => a.Id, StringComparer.Ordinal).ToList();
        }
    }

    public WorkshopAddon? Find(string id) => Addons().FirstOrDefault(a => a.Id == id);

    /// <summary>Addons with the material's VMT or the layer's base texture.</summary>
    public IReadOnlyList<WorkshopAddon> Candidates(string material, string baseTexture)
    {
        var vmt = VmtRel(material);
        var vtf = VtfRel(baseTexture);
        return Addons().Where(a => a.Source.Files.ContainsKey(vmt) || a.Source.Files.ContainsKey(vtf)).ToList();
    }

    /// <summary><c>materials/&lt;material&gt;.vmt</c>, normalized.</summary>
    public static string VmtRel(string material) => GamePath.Norm("materials/" + material + ".vmt");

    /// <summary><c>materials/&lt;texture&gt;.vtf</c>, normalized (a name with <c>.vtf</c> is accepted).</summary>
    public static string VtfRel(string texture)
    {
        var t = GamePath.Norm(texture);
        if (t.EndsWith(".vtf", StringComparison.Ordinal))
        {
            t = t[..^4];
        }

        return "materials/" + t + ".vtf";
    }
}
