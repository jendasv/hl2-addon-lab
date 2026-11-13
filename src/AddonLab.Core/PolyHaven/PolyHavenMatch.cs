namespace AddonLab.Core.PolyHaven;

/// <summary>What kind of surface a game material is – drives the candidates and the <c>surf.py</c> profile.</summary>
public sealed record SurfaceKind(string Family, bool Floor, IReadOnlyList<string> Keywords)
{
    /// <summary>Profile of <c>surfaces\profiles.txt</c> (same mapping as <c>surf.py PROFILE_OF</c>).</summary>
    public string Profile => (Family, Floor) switch
    {
        ("wood", true) => "wood_floor",
        ("wood", false) => "wood_wall",
        ("concrete", true) => "concrete_floor",
        ("concrete", false) => "concrete_wall",
        ("plaster", _) => "plaster",
        ("metal", _) => "metal",
        ("brick", _) or ("stone", _) => "concrete_wall",
        ("ground", _) => "ground",
        _ => "default",
    };
}

/// <summary>Candidate search in the Poly Haven catalog for a game material.</summary>
public static class PolyHavenMatch
{
    private static readonly string[] FloorWords = ["floor", "ground", "dirt", "mud", "gravel", "grass", "road", "sand", "path", "asphalt"];

    // material name part -> (family, catalog keywords); first match wins
    private static readonly (string Part, string Family, string[] Words)[] NameRules =
    [
        ("gravel", "ground", ["gravel", "pebbles", "ground"]),
        ("grass", "ground", ["grass", "ground"]),
        ("dirt", "ground", ["dirt", "ground", "soil"]),
        ("mud", "ground", ["mud", "dirt", "ground"]),
        ("sand", "ground", ["sand", "ground"]),
        ("cliff", "stone", ["rock", "cliff", "stone"]),
        ("rock", "stone", ["rock", "stone"]),
        ("asphalt", "concrete", ["asphalt", "road"]),
        ("road", "concrete", ["asphalt", "road"]),
        ("tarpaper", "roof", ["roof", "tar", "asphalt"]),
        ("roof", "roof", ["roof"]),
        ("tile", "stone", ["tiles", "floor"]),
        ("brick", "brick", ["brick", "wall"]),
        ("plank", "wood", ["wood", "planks"]),
    ];

    private static readonly Dictionary<string, (string Family, string[] Words)> FolderRules = new(StringComparer.Ordinal)
    {
        ["wood"] = ("wood", ["wood", "planks"]),
        ["metal"] = ("metal", ["metal", "rust"]),
        ["concrete"] = ("concrete", ["concrete"]),
        ["plaster"] = ("plaster", ["plaster", "wall"]),
        ["brick"] = ("brick", ["brick"]),
        ["stone"] = ("stone", ["stone", "rock"]),
        ["nature"] = ("ground", ["ground"]),
    };

    public static SurfaceKind Classify(string material)
    {
        ArgumentNullException.ThrowIfNull(material);
        var parts = material.ToLowerInvariant().Split('/');
        var name = parts[^1];
        var floor = FloorWords.Any(w => name.Contains(w, StringComparison.Ordinal));
        foreach (var (part, family, words) in NameRules)
        {
            if (name.Contains(part, StringComparison.Ordinal))
            {
                return new SurfaceKind(family, floor || family == "ground", words);
            }
        }

        if (FolderRules.TryGetValue(parts[0], out var r))
        {
            return new SurfaceKind(r.Family, floor || r.Family == "ground", r.Words);
        }

        return new SurfaceKind("other", floor, [parts[0]]);
    }

    /// <summary>
    /// Best candidates: with a query every word must occur in id, name, tags or categories; without one the material
    /// kind decides (keyword hits, floor/wall fit), ties by popularity. Assets without a real size are left out
    /// (<c>surf.py</c> needs <c>dimensions</c>).
    /// </summary>
    public static IReadOnlyList<PhAsset> Search(PolyHavenCatalog catalog, SurfaceKind kind, string? query, int limit)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(kind);
        var words = (query ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        static string Hay(PhAsset a) => string.Join(' ', new[] { a.Id, a.Name.ToLowerInvariant() }.Concat(a.Tags).Concat(a.Categories)).ToLowerInvariant();
        int Score(PhAsset a)
        {
            var terms = a.Tags.Concat(a.Categories).Select(x => x.ToLowerInvariant()).Append(a.Id).ToList();
            var s = kind.Keywords.Count(k => terms.Any(t => t.Contains(k, StringComparison.Ordinal))) * 10;
            var isFloor = terms.Contains("floor") || terms.Contains("ground");
            var isWall = terms.Contains("wall");
            s += kind.Floor ? (isFloor ? 8 : isWall ? -8 : 0) : (isWall ? 8 : isFloor ? -8 : 0);
            return s;
        }

        return catalog.Assets
            .Where(a => a.SizeM > 0)
            .Where(a => words.Length == 0 || words.All(w => Hay(a).Contains(w, StringComparison.Ordinal)))
            .Select(a => (a, s: Score(a)))
            .Where(x => words.Length > 0 || x.s > 0)
            .OrderByDescending(x => x.s).ThenByDescending(x => x.a.Downloads).ThenBy(x => x.a.Id, StringComparer.Ordinal)
            .Take(limit)
            .Select(x => x.a)
            .ToList();
    }
}
