using System.Text.Json;
using System.Text.Json.Serialization;
using AddonLab.Core.Relief;
using AddonLab.Core.Tasks;
using AddonLab.Host.Contract;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Host.Ui;

public sealed record ReliefMapView(
    [property: JsonPropertyName("map")] string Map,
    [property: JsonPropertyName("faces")] int Faces,
    [property: JsonPropertyName("native")] bool Native,
    [property: JsonPropertyName("selected")] bool Selected,
    [property: JsonPropertyName("built")] bool Built,
    [property: JsonPropertyName("sample")] bool Sample);

public sealed record GlossMaskView(
    [property: JsonPropertyName("cover")] double Cover,
    [property: JsonPropertyName("mean")] double Mean,
    [property: JsonPropertyName("dead")] bool Dead,
    [property: JsonPropertyName("smoothLow")] double SmoothLow,
    [property: JsonPropertyName("smoothHigh")] double SmoothHigh,
    [property: JsonPropertyName("suggestedLow")] double SuggestedLow,
    [property: JsonPropertyName("suggestedHigh")] double SuggestedHigh,
    [property: JsonPropertyName("subtleLow")] double SubtleLow,
    [property: JsonPropertyName("subtleHigh")] double SubtleHigh,
    [property: JsonPropertyName("subtleTint")] double SubtleTint,
    [property: JsonPropertyName("histogram")] IReadOnlyList<double> Histogram);

public sealed record ReliefInfoView(
    [property: JsonPropertyName("material")] string Material,
    [property: JsonPropertyName("supported")] bool Supported,
    [property: JsonPropertyName("reason")] string? Reason,
    [property: JsonPropertyName("asset")] string? Asset,
    [property: JsonPropertyName("env")] string Env,
    [property: JsonPropertyName("tint")] double Tint,
    [property: JsonPropertyName("glossLow")] double GlossLow,
    [property: JsonPropertyName("glossHigh")] double GlossHigh,
    [property: JsonPropertyName("glossExplicit")] bool GlossExplicit,
    [property: JsonPropertyName("mask")] GlossMaskView? Mask,
    [property: JsonPropertyName("variant")] string? Variant,
    [property: JsonPropertyName("sampleMap")] string? SampleMap,
    [property: JsonPropertyName("maps")] IReadOnlyList<ReliefMapView> Maps,
    [property: JsonPropertyName("secondsPerMap")] int SecondsPerMap,
    [property: JsonPropertyName("normalStrength")] double NormalStrength,
    [property: JsonPropertyName("envLocal")] bool EnvLocal,
    [property: JsonPropertyName("originalEnvmap")] bool OriginalEnvmap,
    [property: JsonPropertyName("glossAo")] bool GlossAo,
    [property: JsonPropertyName("deployed")] DeployedGlossView? Deployed,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("hasTask")] bool HasTask);

/// <summary>Measured deployed gloss (mask mean × tint).</summary>
public sealed record DeployedGlossView(
    [property: JsonPropertyName("maskMean")] double MaskMean,
    [property: JsonPropertyName("tint")] double Tint,
    [property: JsonPropertyName("strength")] double Strength,
    [property: JsonPropertyName("envmap")] string? Envmap);

/// <summary>Row of <c>relief.list</c>.</summary>
public sealed record MaterialGlossView(
    [property: JsonPropertyName("material")] string Material,
    [property: JsonPropertyName("asset")] string Asset,
    [property: JsonPropertyName("profile")] string? Profile,
    [property: JsonPropertyName("deployed")] DeployedGlossView Deployed,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("aoMask")] bool AoMask,
    [property: JsonPropertyName("folder")] string? Folder,
    [property: JsonPropertyName("area")] double Area,
    [property: JsonPropertyName("maps")] int Maps);

/// <summary>„Deployed material“ window: <c>relief.info</c>, <c>relief.apply</c> (spec ui-contract.md).</summary>
public static class ReliefMethods
{
    public static ReliefInfoView View(ReliefInfo i)
    {
        ArgumentNullException.ThrowIfNull(i);
        GlossMaskView? mask = i.Mask is { } m
            ? new GlossMaskView(m.Cover, m.Mean, m.Dead, m.SmoothP5, m.SmoothP95, m.Suggested.Low, m.Suggested.High, m.Subtle.Low, m.Subtle.High,
                m.SubtleTint, m.Histogram ?? [])
            : null;
        return new ReliefInfoView(i.Material, i.Supported, i.Reason, i.Asset, i.Env, i.Tint, i.GlossLow, i.GlossHigh, i.GlossExplicit, mask,
            i.Variant, i.SampleMap, i.Maps.Select(x => new ReliefMapView(x.Map, x.Faces, x.Native, x.Selected, x.Built, x.Sample)).ToList(),
            i.SecondsPerMap, i.NormalStrength, i.EnvLocal, i.OriginalEnvmap, i.GlossAo, Gloss(i.Deployed), i.State?.ToString(), i.HasTask);
    }

    public static DeployedGlossView? Gloss(DeployedGloss? d) =>
        d is null ? null : new DeployedGlossView(d.MaskMean, d.Tint, Math.Round(d.Strength, 4), d.Envmap);

    private static bool? Bool(JsonElement? p, string key) =>
        p is { } e && e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    /// <summary>Map names of <c>maps: [...]</c> in the request.</summary>
    public static IReadOnlyList<string> Maps(JsonElement? p) =>
        p is { } e && e.TryGetProperty("maps", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [];

    public static void Register(UiHost host, IServiceProvider services, TaskQueries queries,
        Func<string, Func<Task<OperationResult>>, Task<OperationResult>> exclusive)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentNullException.ThrowIfNull(exclusive);
        var relief = services.GetRequiredService<ReliefService>();
        // the task of the layer (folder + material); without folder the material's newest task, or none (list of materials)
        string? Task(JsonElement? p)
        {
            var material = UiHost.Str(p, "material");
            if (UiHost.OptStr(p, "folder") is { Length: > 0 } folder)
            {
                return queries.FindTask(folder, material) ?? throw new RpcException(RpcErrors.NotFound, material);
            }

            return queries.FindTask(material);
        }

        // reading ~80 maps the first time (then cached) – off the UI thread
        host.Register("relief.info", async (p, ct) =>
        {
            var task = Task(p);
            var material = UiHost.Str(p, "material");
            return await System.Threading.Tasks.Task.Run(() => View(task is null ? relief.InfoFor(material, null, false, ct) : relief.Info(task, ct)), ct)
                .ConfigureAwait(false);
        });
        host.Register("relief.list", async (_, ct) => await System.Threading.Tasks.Task.Run<object?>(() => relief.Survey(ct)
            .Select(r => new MaterialGlossView(r.Material, r.Asset, r.Profile, Gloss(r.Deployed)!, r.State.ToString(), r.AoMask,
                queries.FindTask(r.Material) is { } t ? Path.GetFileName(Path.GetDirectoryName(t)) : null, r.Area, r.Maps))
            .ToList(), ct).ConfigureAwait(false));
        // not through `exclusive` – it must get through while the apply holds the operation slot
        host.Register("relief.cancel", (_, _) => System.Threading.Tasks.Task.FromResult<object?>(new { state = relief.Cancel().ToString().ToLowerInvariant() }));
        host.Register("relief.apply", async (p, ct) =>
        {
            var task = Task(p);
            var tint = UiHost.OptNum(p, "tint") ?? throw new RpcException(RpcErrors.BadRequest, "tint");
            var req = new ReliefRequest(Maps(p), tint, UiHost.OptStr(p, "env") is "uvnitr" ? "uvnitr" : "venku",
                UiHost.OptNum(p, "glossLow"), UiHost.OptNum(p, "glossHigh"), UiHost.OptNum(p, "normalStrength"),
                Bool(p, "envLocal"), Bool(p, "glossAo"));
            var material = UiHost.Str(p, "material");
            return await exclusive(material, async () =>
            {
                var r = await relief.ApplyMaterialAsync(material, task, req, ct).ConfigureAwait(false);
                return new OperationResult(r.Status.ToString(), r.Summary, r.Preview);
            }).ConfigureAwait(false);
        });
    }
}
