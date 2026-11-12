using System.Text.Json.Serialization;

namespace AddonLab.Host.Settings;

/// <summary>
/// Content of <c>C:\addonlab\out\app_settings.json</c> (spec formats.md §9). New file, no Python model.
/// API keys are stored only as DPAPI-protected base64 in <see cref="Secrets"/> (ADR-8).
/// </summary>
public sealed class AppSettings
{
    public const int CurrentVersion = 1;

    [JsonPropertyName("version")]
    public int Version { get; set; } = CurrentVersion;

    /// <summary>UI and CLI language (ADR-14); <c>en</c> by default.</summary>
    [JsonPropertyName("language")]
    public string Language { get; set; } = Localization.Languages.Default;

    [JsonPropertyName("paths")]
    public AppPaths Paths { get; set; } = new();

    /// <summary>Name → DPAPI (CurrentUser) protected value, base64. Use <see cref="SecretProtector"/>.</summary>
    [JsonPropertyName("secrets")]
    public Dictionary<string, string> Secrets { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Unknown keys from newer versions or manual edits are kept on save.</summary>
    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

/// <summary>Paths of the environment (CLAUDE.md "Hra a prostředí"); defaults match this PC's layout.</summary>
public sealed class AppPaths
{
    [JsonPropertyName("addonlabRoot")]
    public string AddonlabRoot { get; set; } = @"C:\addonlab";

    [JsonPropertyName("customSrc")]
    public string CustomSrc { get; set; } = @"C:\addonlab\custom_src";

    [JsonPropertyName("game")]
    public string Game { get; set; } = @"C:\Program Files (x86)\Steam\steamapps\sourcemods\HL2MMod_HL2";

    [JsonPropertyName("workshop")]
    public string Workshop { get; set; } = @"C:\Program Files (x86)\Steam\steamapps\workshop\content\220";

    /// <summary>Task folders (one F7 sample = one folder); shared with the legacy watcher until F8.</summary>
    [JsonPropertyName("tasks")]
    public string Tasks { get; set; } = @"C:\addonlab\app\data\povrchy";

    [JsonPropertyName("python")]
    public string Python { get; set; } = @"C:\Program Files\LibreOffice\program\python.exe";

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}
