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

    /// <summary>Upscaler and prompt refinement (F5).</summary>
    [JsonPropertyName("ai")]
    public AiSettings Ai { get; set; } = new();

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

/// <summary>
/// AI settings (F5, decisions 12 Nov): upscaler model from the catalog, GPU on/off; the agent CLI (ADR-15/17) used for
/// prompt refinement and the app console – default the user's Claude Code CLI (subscription, no API key), Opus.
/// </summary>
public sealed class AiSettings
{
    [JsonPropertyName("upscalerModel")]
    public string UpscalerModel { get; set; } = "ultrasharp-v1";

    /// <summary>Upscayl resources folder (<c>bin\upscayl-bin.exe</c>, <c>models\</c>) for <c>upscayl</c> models.</summary>
    [JsonPropertyName("upscayl")]
    public string Upscayl { get; set; } = @"C:\Program Files\Upscayl\resources";

    [JsonPropertyName("gpu")]
    public bool Gpu { get; set; } = true;

    [JsonPropertyName("agent")]
    public AgentSettings Agent { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

/// <summary>Agent CLI profile (ADR-17): provider id (<c>claude</c>; others later), executable, model, extra arguments.</summary>
public sealed class AgentSettings
{
    [JsonPropertyName("provider")]
    public string Provider { get; set; } = "claude";

    /// <summary>Executable (found on PATH by default; an npm .cmd shim is resolved to its exe).</summary>
    [JsonPropertyName("executable")]
    public string Executable { get; set; } = "claude";

    /// <summary>Model alias or full name passed to the CLI.</summary>
    [JsonPropertyName("model")]
    public string Model { get; set; } = "opus";

    [JsonPropertyName("extraArgs")]
    public List<string> ExtraArgs { get; set; } = [];

    /// <summary>Refine the prompt of every new layer automatically after F7 (default off – the button in the detail).</summary>
    [JsonPropertyName("autoRefine")]
    public bool AutoRefine { get; set; }

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}
