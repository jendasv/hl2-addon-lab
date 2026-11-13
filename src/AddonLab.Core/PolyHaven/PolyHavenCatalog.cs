using System.Globalization;
using System.Text.Json;

namespace AddonLab.Core.PolyHaven;

/// <summary>One texture of the Poly Haven catalog (<c>api.polyhaven.com/assets?t=textures</c>, CC0).</summary>
public sealed record PhAsset(
    string Id,
    string Name,
    IReadOnlyList<string> Categories,
    IReadOnlyList<string> Tags,
    double SizeM,
    string Thumb,
    long Downloads)
{
    /// <summary>1k colour map for previews (the same file <c>surf.py</c> builds from, in 2k).</summary>
    public string Diffuse1k => $"https://dl.polyhaven.org/file/ph-assets/Textures/png/1k/{Id}/{Id}_diff_1k.png";

    public string Page => $"https://polyhaven.com/a/{Id}";
}

/// <summary>
/// The Poly Haven texture catalog. Source of truth for <c>tools\surf.py</c> is <c>work\pbr\ph_textures.json</c> (the raw
/// API answer, it reads <c>dimensions</c>); the app keeps a fresher copy in <c>out\app_polyhaven\catalog.json</c>.
/// Real size = max(dimensions) – the catalog sometimes has a wrong smaller axis (lessons/surfaces.md).
/// </summary>
public sealed class PolyHavenCatalog
{
    public const string ApiUrl = "https://api.polyhaven.com/assets?t=textures";

    private PolyHavenCatalog(IReadOnlyList<PhAsset> assets, string raw)
    {
        Assets = assets;
        Raw = raw;
    }

    public IReadOnlyList<PhAsset> Assets { get; }

    /// <summary>The JSON text the catalog was parsed from.</summary>
    public string Raw { get; }

    public PhAsset? Find(string id) => Assets.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.Ordinal));

    public static PolyHavenCatalog Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var doc = JsonDocument.Parse(json);
        var list = new List<PhAsset>();
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            var a = p.Value;
            if (a.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            static IReadOnlyList<string> Strings(JsonElement e, string name) =>
                e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
                    ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
                    : [];
            var size = a.TryGetProperty("dimensions", out var d) && d.ValueKind == JsonValueKind.Array
                ? d.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number).Select(x => x.GetDouble()).DefaultIfEmpty(0).Max() / 1000.0
                : 0;
            var thumb = a.TryGetProperty("thumbnail_url", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString()!
                : $"https://cdn.polyhaven.com/asset_img/thumbs/{p.Name}.png?width=256&height=256";
            list.Add(new PhAsset(
                p.Name,
                a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : p.Name,
                Strings(a, "categories"),
                Strings(a, "tags"),
                size,
                thumb,
                a.TryGetProperty("download_count", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetInt64() : 0));
        }

        return new PolyHavenCatalog(list, json);
    }

    /// <summary>
    /// Catalog from the app cache (younger than <paramref name="maxAge"/>), else from the API (stored in the cache), else
    /// the newest file that exists (offline). Null = no catalog at all.
    /// </summary>
    public static async Task<PolyHavenCatalog?> LoadAsync(string cacheFile, string fallbackFile, HttpClient http, TimeSpan maxAge,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (File.Exists(cacheFile) && now - File.GetLastWriteTimeUtc(cacheFile) < maxAge)
        {
            return Parse(await File.ReadAllTextAsync(cacheFile, cancellationToken).ConfigureAwait(false));
        }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
            req.Headers.UserAgent.ParseAdd("AddonLab/1.0");
            using var resp = await http.SendAsync(req, cancellationToken).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var json = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var catalog = Parse(json);
            if (catalog.Assets.Count > 0)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
                var tmp = cacheFile + ".part";
                await File.WriteAllTextAsync(tmp, json, cancellationToken).ConfigureAwait(false);
                File.Move(tmp, cacheFile, overwrite: true); // derived cache (re-downloadable), not project data
                return catalog;
            }
        }
        catch (HttpRequestException)
        {
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }

        foreach (var f in new[] { cacheFile, fallbackFile })
        {
            if (File.Exists(f))
            {
                return Parse(await File.ReadAllTextAsync(f, cancellationToken).ConfigureAwait(false));
            }
        }

        return null;
    }

    public static string FormatSize(double meters) => meters.ToString("0.##", CultureInfo.InvariantCulture);
}
