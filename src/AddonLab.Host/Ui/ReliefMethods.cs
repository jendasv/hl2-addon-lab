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
    [property: JsonPropertyName("envLocal")] bool EnvLocal);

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
            i.SecondsPerMap, i.NormalStrength, i.EnvLocal);
    }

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
        string Task(JsonElement? p)
        {
            var material = UiHost.Str(p, "material");
            return queries.FindTask(UiHost.Str(p, "folder"), material) ?? throw new RpcException(RpcErrors.NotFound, material);
        }

        // reading ~80 maps the first time (then cached) – off the UI thread
        host.Register("relief.info", async (p, ct) =>
        {
            var task = Task(p);
            return await System.Threading.Tasks.Task.Run(() => View(relief.Info(task, ct)), ct).ConfigureAwait(false);
        });
        // not through `exclusive` – it must get through while the apply holds the operation slot
        host.Register("relief.cancel", (_, _) => System.Threading.Tasks.Task.FromResult<object?>(new { state = relief.Cancel().ToString().ToLowerInvariant() }));
        host.Register("relief.apply", async (p, ct) =>
        {
            var task = Task(p);
            var tint = UiHost.OptNum(p, "tint") ?? throw new RpcException(RpcErrors.BadRequest, "tint");
            var req = new ReliefRequest(Maps(p), tint, UiHost.OptStr(p, "env") is "uvnitr" ? "uvnitr" : "venku",
                UiHost.OptNum(p, "glossLow"), UiHost.OptNum(p, "glossHigh"), UiHost.OptNum(p, "normalStrength"),
                p is { } e && e.TryGetProperty("envLocal", out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : null);
            return await exclusive(TaskFile.Load(task).Material ?? task, async () =>
            {
                var r = await relief.ApplyAsync(task, req, ct).ConfigureAwait(false);
                return new OperationResult(r.Status.ToString(), r.Summary, r.Preview);
            }).ConfigureAwait(false);
        });
    }
}
