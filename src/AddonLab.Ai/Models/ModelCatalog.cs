using System.Text.Json;
using System.Text.Json.Serialization;

namespace AddonLab.Ai.Models;

/// <summary>
/// A downloadable model (ADR-11): source, licence, size and SHA-256 come from the catalog shipped with the app
/// (<c>models.json</c>; SHA-256 taken from OpenModelDB, independent of the download host). Several URLs = mirrors.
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
    [property: JsonPropertyName("scale")] int Scale);

public static class ModelCatalog
{
    public const string DefaultUpscaler = "ultrasharp-v2";

    private static readonly Lazy<IReadOnlyList<ModelInfo>> Items = new(() =>
    {
        using var s = typeof(ModelCatalog).Assembly.GetManifestResourceStream("AddonLab.Ai.Models.models.json")
            ?? throw new InvalidOperationException("Model catalog resource missing.");
        return JsonSerializer.Deserialize<List<ModelInfo>>(s) ?? [];
    });

    public static IReadOnlyList<ModelInfo> All => Items.Value;

    public static ModelInfo? Find(string id) => All.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal));
}
