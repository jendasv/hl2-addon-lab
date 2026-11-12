namespace AddonLab.Core.GameFs;

/// <summary>
/// Game folders (port of the <c>srclib</c> constants; spec gamefs.md §1). Defaults match this PC; the app passes the
/// values from its settings.
/// </summary>
public sealed record GameLayout(string Steamapps, string AddonlabRoot)
{
    public static GameLayout Default { get; } = new(@"C:\Program Files (x86)\Steam\steamapps", @"C:\addonlab");

    public string Mod => Path.Combine(Steamapps, "sourcemods", "HL2MMod_HL2");

    public string MmodBase => Path.Combine(Steamapps, "sourcemods", "HL2MMod");

    public string GameCustom => Path.Combine(Mod, "custom");

    public string Pak => Path.Combine(Mod, "addonlab_vpk", "pak_dir.vpk");

    public string SourceTree => Path.Combine(AddonlabRoot, "custom_src");

    public string Hl2 => Path.Combine(Steamapps, "common", "Half-Life 2");

    public string Sdk => Path.Combine(Steamapps, "common", "Source SDK Base 2013 Singleplayer");

    /// <summary><c>srclib.CUSTOM</c>: custom_src when the pak and custom_src exist, otherwise the game's custom folder.</summary>
    public string Custom => File.Exists(Pak) && Directory.Exists(SourceTree) ? SourceTree : GameCustom;

    /// <summary>
    /// <c>srclib.custom_addons()</c>: subfolders of <see cref="Custom"/> sorted by lower-case name (stable, ordinal).
    /// </summary>
    public IReadOnlyList<string> CustomAddons()
    {
        var root = Custom;
        if (!Directory.Exists(root))
        {
            return [];
        }

        return Directory.EnumerateDirectories(root)
            .Select(Path.GetFileName)
            .OfType<string>()
            .OrderBy(n => n.ToLowerInvariant(), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Specification of <c>srclib.base_sources()</c> in priority order: (label, kind, path).</summary>
    public IReadOnlyList<(string Label, SourceKind Kind, string Path)> BaseSpec()
    {
        var spec = new List<(string, SourceKind, string)>
        {
            ("mod:scripts-root", SourceKind.Dir, Path.Combine(Mod, "scripts")),
            ("mod:loose", SourceKind.Dir, Mod),
            ("mod:VPKs/Art", SourceKind.Vpk, Path.Combine(Mod, "VPKs", "Art_dir.vpk")),
            ("mod:VPKs/Misc", SourceKind.Vpk, Path.Combine(Mod, "VPKs", "Misc_dir.vpk")),
            ("mmod:VPKs/Art", SourceKind.Vpk, Path.Combine(MmodBase, "VPKs", "Art_dir.vpk")),
            ("mmod:VPKs/Audio", SourceKind.Vpk, Path.Combine(MmodBase, "VPKs", "Audio_dir.vpk")),
            ("mmod:VPKs/Misc", SourceKind.Vpk, Path.Combine(MmodBase, "VPKs", "Misc_dir.vpk")),
            ("mmod:loose", SourceKind.Dir, MmodBase),
        };
        foreach (var (root, tag) in new[] { (Hl2, "hl2"), (Sdk, "sdk") })
        {
            foreach (var v in new[] { "hl2_sound_vo_english", "hl2_pak", "hl2_textures", "hl2_sound_misc", "hl2_misc" })
            {
                spec.Add(($"{tag}:{v}", SourceKind.Vpk, Path.Combine(root, "hl2", v + "_dir.vpk")));
            }

            spec.Add(($"{tag}:platform_misc", SourceKind.Vpk, Path.Combine(root, "platform", "platform_misc_dir.vpk")));
        }

        foreach (var (root, tag) in new[] { (Hl2, "hl2"), (Sdk, "sdk") })
        {
            spec.Add(($"{tag}:hl2-loose", SourceKind.Dir, Path.Combine(root, "hl2")));
            spec.Add(($"{tag}:platform-loose", SourceKind.Dir, Path.Combine(root, "platform")));
        }

        return spec;
    }

    /// <summary><c>srclib.base_sources()</c>: existing sources only, with the oracle's folder filters.</summary>
    public IReadOnlyList<Source> BaseSources()
    {
        var result = new List<Source>();
        foreach (var (label, kind, path) in BaseSpec())
        {
            var exists = kind == SourceKind.Dir ? Directory.Exists(path) : File.Exists(path);
            if (!exists)
            {
                continue;
            }

            Func<string, bool>? exclude = label switch
            {
                // custom/ and VPKs/ are search paths of their own, not part of "."
                "mod:loose" => k => StartsWithAny(k, "custom/", "vpks/", "save/", "screenshots/", "addonlab_vpk/"),
                "mmod:loose" => k => StartsWithAny(k, "vpks/", "bin/", "bin_episodic/"),
                _ => null,
            };
            result.Add(new Source(label, kind, path, exclude));
        }

        return result;
    }

    /// <summary>What the game sees according to the oracle: custom addons (custom_src) followed by the base.</summary>
    public GameFileSystem GameFs(IReadOnlyList<Source>? baseSources = null) =>
        new(CustomAddons().Select(a => new Source(a, SourceKind.Dir, Path.Combine(Custom, a)))
            .Concat(baseSources ?? BaseSources()));

    /// <summary>The HL2 base only (originals).</summary>
    public GameFileSystem BaseFs(IReadOnlyList<Source>? baseSources = null) => new(baseSources ?? BaseSources());

    private static bool StartsWithAny(string s, params string[] prefixes) =>
        prefixes.Any(p => s.StartsWith(p, StringComparison.Ordinal));
}
