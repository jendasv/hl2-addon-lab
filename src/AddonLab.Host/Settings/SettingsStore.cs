using System.Text;
using System.Text.Json;
using AddonLab.Core.Preservation;
using AddonLab.Host.Localization;

namespace AddonLab.Host.Settings;

/// <summary>
/// Loads and saves <see cref="AppSettings"/>. Saving writes a temp file first; the previous version is moved away
/// through <see cref="Preserve"/> (CLAUDE rule 1), then the temp file takes its place.
/// UTF-8 without BOM, indent 2 (app-only file, no Python format to match).
/// </summary>
public sealed class SettingsStore(string path, Preserve preserve)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        IndentSize = 2,
    };

    private readonly Lock _gate = new();

    public string Path { get; } = path;

    /// <summary>Raised after a successful save (e.g. to tell the UI about a language changed from the CLI).</summary>
    public event EventHandler<AppSettings>? Saved;

    /// <summary>Returns stored settings or defaults when the file does not exist. Invalid values are normalized.</summary>
    public AppSettings Load()
    {
        lock (_gate)
        {
            return LoadFile(Path);
        }
    }

    /// <summary>Reads settings from <paramref name="path"/> without a store (bootstrap of DI).</summary>
    public static AppSettings LoadFile(string path)
    {
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllBytes(path), Json) ?? new AppSettings();
        settings.Paths ??= new AppPaths();
        settings.Secrets ??= new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Languages.IsSupported(settings.Language))
        {
            settings.Language = Languages.Default;
        }

        return settings;
    }

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var temp = Path + ".tmp";
            File.WriteAllBytes(temp, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(settings, Json)));
            preserve.MoveAway(Path);
            File.Move(temp, Path);
        }

        Saved?.Invoke(this, settings);
    }

    /// <summary>Changes the language and saves; returns false for an unsupported code (nothing is written).</summary>
    public bool SetLanguage(string code)
    {
        if (!Languages.IsSupported(code))
        {
            return false;
        }

        var settings = Load();
        if (string.Equals(settings.Language, code, StringComparison.Ordinal))
        {
            return true;
        }

        settings.Language = code;
        Save(settings);
        return true;
    }
}
