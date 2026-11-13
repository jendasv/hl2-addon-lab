using System.Text.Json;
using System.Text.Json.Serialization;

namespace AddonLab.Ai.Models;

/// <summary>
/// A downloadable model (ADR-11): source, licence, size and SHA-256 come from the catalog shipped with the app
/// (<c>models.json</c>; SHA-256 taken from OpenModelDB, independent of the download host). Several URLs = mirrors.
/// <see cref="Kind"/>: <c>onnx</c> = downloaded file run by ONNX Runtime; <c>upscayl</c> = model of the installed
/// Upscayl (<see cref="File"/> = ncnn model name, nothing to download).
/// </summary>
public sealed record ModelInfo(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("author")] string Author,
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("license")] string License,
    [property: JsonPropertyName("licenseUrl")] string LicenseUrl,
    [property: JsonPropertyName("page")] string Page,
    [property: JsonPropertyName("urls")] IReadOnlyList<string> Urls,
    [property: JsonPropertyName("scale")] int Scale,
    [property: JsonPropertyName("kind")] string Kind = ModelInfo.Onnx)
{
    public const string Onnx = "onnx";
    public const string Upscayl = "upscayl";

    public bool IsUpscayl => string.Equals(Kind, Upscayl, StringComparison.Ordinal);
}

public static class ModelCatalog
{
    /// <summary>Default = today's pipeline (V1 through Upscayl, fast); V2 (ONNX) is selectable (decision 13 Nov).</summary>
    public const string DefaultUpscaler = "ultrasharp-v1";

    public const string OnnxUpscaler = "ultrasharp-v2";

    private static readonly Lazy<IReadOnlyList<ModelInfo>> Items = new(() =>
    {
        using var s = typeof(ModelCatalog).Assembly.GetManifestResourceStream("AddonLab.Ai.Models.models.json")
            ?? throw new InvalidOperationException("Model catalog resource missing.");
        return JsonSerializer.Deserialize<List<ModelInfo>>(s) ?? [];
    });

    public static IReadOnlyList<ModelInfo> All => Items.Value;

    public static ModelInfo? Find(string id) => All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal));
}
