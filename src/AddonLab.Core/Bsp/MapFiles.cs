using System.Collections.Concurrent;
using AddonLab.Core.GameFs;
using AddonLab.Core.Watch;

namespace AddonLab.Core.Bsp;

/// <summary>
/// <c>povrch.map_bsp(mp)</c>: <c>maps/&lt;mp&gt;.bsp</c> from the game view (custom_src first), else from the base.
/// Raw and ASCII-lower-cased bytes are cached per map (the oracle re-reads; results are identical).
/// </summary>
public sealed class MapFiles(GameFileSystem game, GameFileSystem baseFs)
{
    private readonly ConcurrentDictionary<string, byte[]?> _raw = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte[]?> _lower = new(StringComparer.Ordinal);

    public byte[]? Load(string map) => _raw.GetOrAdd(map, m =>
    {
        var rel = $"maps/{m}.bsp";
        var src = game.Winner(rel) ?? baseFs.Winner(rel);
        return src?.Read(rel);
    });

    /// <summary>Python <c>raw.lower()</c> of the map (for <c>pick_map</c>).</summary>
    public byte[]? LoadLower(string map) => _lower.GetOrAdd(map, m => Load(m) is { } raw ? ConsoleLogParser.AsciiLower(raw) : null);
}
