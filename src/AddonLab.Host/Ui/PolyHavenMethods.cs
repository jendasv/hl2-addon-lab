using System.Text.Json.Serialization;
using AddonLab.Core.PolyHaven;
using AddonLab.Core.Tasks;
using AddonLab.Host.Contract;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Host.Ui;

public sealed record PhAssetView(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("sizeM")] double SizeM,
    [property: JsonPropertyName("thumb")] string Thumb,
    [property: JsonPropertyName("diffuse")] string Diffuse,
    [property: JsonPropertyName("page")] string Page,
    [property: JsonPropertyName("tags")] IReadOnlyList<string> Tags);

/// <summary>Gloss of the layer (<see cref="GlossInfo"/>): current deployed tint, default for a new apply, profile tint, HL2 original glossy.</summary>
public sealed record PhGlossView(
    [property: JsonPropertyName("current")] double? Current,
    [property: JsonPropertyName("default")] double Default,
    [property: JsonPropertyName("profile")] double Profile,
    [property: JsonPropertyName("original")] bool? Original);

public sealed record PhSearchResult(
    [property: JsonPropertyName("supported")] bool Supported,
    [property: JsonPropertyName("family")] string Family,
    [property: JsonPropertyName("floor")] bool Floor,
    [property: JsonPropertyName("profile")] string Profile,
    [property: JsonPropertyName("tileM")] double TileM,
    [property: JsonPropertyName("tileEstimated")] bool TileEstimated,
    [property: JsonPropertyName("conflicts")] IReadOnlyList<string> Conflicts,
    [property: JsonPropertyName("current")] string? Current,
    [property: JsonPropertyName("catalog")] bool Catalog,
    [property: JsonPropertyName("previous")] string? Previous,
    [property: JsonPropertyName("gloss")] PhGlossView Gloss,
    [property: JsonPropertyName("assets")] IReadOnlyList<PhAssetView> Assets);

/// <summary>Poly Haven dialog (ADR-20): <c>polyhaven.search</c>, <c>polyhaven.apply</c>, <c>polyhaven.gloss</c>, <c>polyhaven.revert</c>.</summary>
public static class PolyHavenMethods
{
    public static PhAssetView View(PhAsset a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return new PhAssetView(a.Id, a.Name, a.SizeM, a.Thumb, a.Diffuse1k, a.Page, a.Tags);
    }

    /// <summary>Catalog loader shared by the GUI and the CLI (app cache 1 day, then API, offline the surf.py copy).</summary>
    public static Task<PolyHavenCatalog?> LoadCatalogAsync(IServiceProvider services, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(services);
        var ph = services.GetRequiredService<PolyHavenInstall>();
        return PolyHavenCatalog.LoadAsync(ph.Paths.AppCatalog, ph.Paths.SurfCatalog, services.GetRequiredService<HttpClient>(),
            TimeSpan.FromDays(1), DateTimeOffset.UtcNow, ct);
    }

    public static PhSearchResult Search(PolyHavenInstall ph, PolyHavenCatalog? catalog, string taskPath, string? query, int limit = 48)
    {
        ArgumentNullException.ThrowIfNull(ph);
        var task = TaskFile.Load(taskPath);
        var mat = task.Material ?? string.Empty;
        var kind = PolyHavenMatch.Classify(mat);
        var tile = ph.Tile(mat);
        var assets = catalog is null ? [] : PolyHavenMatch.Search(catalog, kind, query, limit).Select(View).ToList();
        return new PhSearchResult(PolyHavenInstall.Supported(task), kind.Family, kind.Floor, kind.Profile, tile.Meters, tile.Estimated,
            ph.Conflicts(mat).Select(c => c.Addon).ToList(), (string?)task.Root["polyhaven"]?["asset"], catalog is not null, Previous(task),
            ph.Gloss(mat, kind.Profile) is var g ? new PhGlossView(g.Current, g.Default, g.ProfileTint, g.OriginalGloss) : null!, assets);
    }

    /// <summary>What a revert would bring back (null = nothing to revert): the previous Poly Haven asset, the previous winner addon or HL2.</summary>
    public static string? Previous(TaskFile task)
    {
        ArgumentNullException.ThrowIfNull(task);
        return task.Root[PolyHavenInstall.PreviousKey] is not System.Text.Json.Nodes.JsonObject p
            ? null
            : (string?)p["asset"] is { } a ? "Poly Haven " + a : (string?)p["vitez"] ?? "HL2";
    }

    /// <summary>Rewrites the deployed-look preview of a layer whose Poly Haven asset is deployed (size from the catalog).</summary>
    public static async Task<string?> RefreshPreviewAsync(PolyHavenInstall ph, string taskPath, IServiceProvider services, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ph);
        if ((string?)TaskFile.Load(taskPath).Root["polyhaven"]?["asset"] is not { } id)
        {
            return null;
        }

        var catalog = await LoadCatalogAsync(services, ct).ConfigureAwait(false);
        return catalog?.Find(id) is { } a ? ph.WritePreview(taskPath, a.SizeM) : null;
    }

    public static void Register(UiHost host, IServiceProvider services, TaskQueries queries,
        Func<string, Func<Task<OperationResult>>, Task<OperationResult>> exclusive)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentNullException.ThrowIfNull(exclusive);
        var ph = services.GetRequiredService<PolyHavenInstall>();
        PolyHavenCatalog? cached = null;
        async Task<PolyHavenCatalog?> Catalog(CancellationToken ct) => cached ??= await LoadCatalogAsync(services, ct).ConfigureAwait(false);
        string Task(System.Text.Json.JsonElement? p)
        {
            var material = UiHost.Str(p, "material");
            return queries.FindTask(UiHost.Str(p, "folder"), material) ?? throw new RpcException(RpcErrors.NotFound, material);
        }

        host.Register("polyhaven.search", async (p, ct) =>
            Search(ph, await Catalog(ct).ConfigureAwait(false), Task(p), UiHost.OptStr(p, "query")));
        host.Register("polyhaven.apply", async (p, ct) =>
        {
            var task = Task(p);
            var id = UiHost.Str(p, "asset");
            var catalog = await Catalog(ct).ConfigureAwait(false) ?? throw new RpcException("noCatalog", PolyHavenCatalog.ApiUrl);
            var asset = catalog.Find(id) ?? throw new RpcException(RpcErrors.NotFound, id);
            var env = UiHost.OptStr(p, "env") is "venku" ? "venku" : "uvnitr";
            return await exclusive(TaskFile.Load(task).Material ?? id, async () =>
            {
                var r = await ph.ApplyAsync(task, asset, catalog, UiHost.Flag(p, "rotate"), env, UiHost.OptNum(p, "tint"), ct).ConfigureAwait(false);
                return new OperationResult(r.Status.ToString(), r.Summary, r.Preview);
            }).ConfigureAwait(false);
        });
        host.Register("polyhaven.gloss", async (p, ct) =>
        {
            var task = Task(p);
            var tint = UiHost.OptNum(p, "tint") ?? throw new RpcException(RpcErrors.BadRequest, "tint");
            return await exclusive(TaskFile.Load(task).Material ?? task, async () =>
            {
                var r = await ph.SetGlossAsync(task, tint, ct).ConfigureAwait(false);
                return new OperationResult(r.Status.ToString(), r.Summary, r.Preview);
            }).ConfigureAwait(false);
        });
        host.Register("polyhaven.revert", async (p, ct) =>
        {
            var task = Task(p);
            var t = TaskFile.Load(task);
            if (!PolyHavenInstall.CanRevert(t))
            {
                throw new RpcException("nothingToRevert", t.Material ?? task);
            }

            return await exclusive(t.Material ?? task, async () =>
            {
                var r = await ph.RevertAsync(task, ct).ConfigureAwait(false);
                await RefreshPreviewAsync(ph, task, services, ct).ConfigureAwait(false);
                return new OperationResult(r.Status.ToString(), r.Summary, r.Preview);
            }).ConfigureAwait(false);
        });
    }
}
