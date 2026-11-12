using System.Globalization;

namespace AddonLab.Core.Preservation;

/// <summary>Roots used by <see cref="Preserve"/>.</summary>
/// <param name="AddonlabRoot">Project root, e.g. <c>C:\addonlab</c>; backups go to <c>&lt;root&gt;\removed\prepsano</c>.</param>
/// <param name="CustomRoot">Addon source (<c>srclib.CUSTOM</c>), e.g. <c>C:\addonlab\custom_src</c>.</param>
public sealed record PreserveOptions(string AddonlabRoot, string CustomRoot);

/// <summary>
/// The only place where an existing file is moved away before it is overwritten (CLAUDE rule 1: nothing is deleted).
/// Port of <c>srclib.preserve</c> (spec gamefs.md §8) with the app extensions:
/// <list type="bullet">
/// <item>files under <c>CustomRoot</c> → <c>removed\prepsano\&lt;yyyyMMdd&gt;\&lt;path relative to CustomRoot&gt;</c> (same as the oracle);</item>
/// <item>other files under <c>AddonlabRoot</c> → <c>removed\prepsano\&lt;yyyyMMdd&gt;\_app\&lt;path relative to AddonlabRoot&gt;</c>;</item>
/// <item>name collision → <c>.HHmmss</c>, further collision → <c>.HHmmss_2</c>, <c>_3</c>… (the oracle would overwrite).</item>
/// </list>
/// The move keeps the file's last write time (same volume).
/// </summary>
public sealed class Preserve
{
    /// <summary>Subfolder for files outside <c>CustomRoot</c>.</summary>
    public const string AppSubfolder = "_app";

    private readonly string _root;
    private readonly string _custom;
    private readonly string _target;
    private readonly TimeProvider _time;

    public Preserve(PreserveOptions options, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        _root = Normalize(options.AddonlabRoot);
        _custom = Normalize(options.CustomRoot);
        _target = Path.Combine(_root, "removed", "prepsano");
        _time = time;
    }

    /// <summary>
    /// Moves <paramref name="path"/> into the backup folder.
    /// Returns the backup path, or <c>null</c> when the file does not exist (nothing to preserve).
    /// </summary>
    /// <exception cref="ArgumentException">The file lies outside <c>AddonlabRoot</c> and <c>CustomRoot</c>
    /// (the app never overwrites such files) or inside the backup folder itself.</exception>
    public string? MoveAway(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var full = Path.GetFullPath(path);
        if (!File.Exists(full))
        {
            return null;
        }

        if (IsUnder(full, _target))
        {
            throw new ArgumentException($"File is already in the backup folder: {full}", nameof(path));
        }

        string relative;
        if (IsUnder(full, _custom))
        {
            relative = Path.GetRelativePath(_custom, full);
        }
        else if (IsUnder(full, _root))
        {
            relative = Path.Combine(AppSubfolder, Path.GetRelativePath(_root, full));
        }
        else
        {
            throw new ArgumentException($"File is outside the project roots: {full}", nameof(path));
        }

        var now = _time.GetLocalNow();
        var day = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var destination = Path.Combine(_target, day, relative);
        if (File.Exists(destination) || Directory.Exists(destination))
        {
            var stamped = destination + "." + now.ToString("HHmmss", CultureInfo.InvariantCulture);
            destination = stamped;
            for (var n = 2; File.Exists(destination) || Directory.Exists(destination); n++)
            {
                destination = stamped + "_" + n.ToString(CultureInfo.InvariantCulture);
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Move(full, destination);
        return destination;
    }

    private static string Normalize(string dir) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));

    /// <summary>Case-insensitive prefix test on whole path segments (Windows file system semantics).</summary>
    private static bool IsUnder(string file, string dir) =>
        file.Length > dir.Length
        && file.StartsWith(dir, StringComparison.OrdinalIgnoreCase)
        && (file[dir.Length] == Path.DirectorySeparatorChar || file[dir.Length] == Path.AltDirectorySeparatorChar);
}
