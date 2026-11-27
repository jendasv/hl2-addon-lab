using System.Text.Json.Serialization;
using AddonLab.Core.Install;
using AddonLab.Core.Reserve;
using AddonLab.Core.Tasks;
using AddonLab.Host.Contract;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Host.Ui;

/// <summary>A tile of the dialog "Install from addon" (<see cref="AddonCandidate"/> for the UI; the verdict is localized).</summary>
public sealed record AddonCandidateView(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("url")] string? Url,
    [property: JsonPropertyName("w")] int W,
    [property: JsonPropertyName("h")] int H,
    [property: JsonPropertyName("hl2W")] int Hl2W,
    [property: JsonPropertyName("curW")] int CurW,
    [property: JsonPropertyName("corr")] double? Corr,
    [property: JsonPropertyName("verdict")] string? Verdict,
    [property: JsonPropertyName("verdictLabel")] string? VerdictLabel,
    [property: JsonPropertyName("fromReserve")] bool FromReserve,
    [property: JsonPropertyName("complete")] bool Complete,
    [property: JsonPropertyName("missing")] IReadOnlyList<string> Missing,
    [property: JsonPropertyName("deployed")] bool Deployed,
    [property: JsonPropertyName("folder")] string? Folder);

/// <summary>Dialog "Install from addon" (user 26 Nov): <c>addons.candidates</c>, <c>addons.preview2k</c>, <c>addons.install</c>.</summary>
public static class AddonCandidateMethods
{
    public static IReadOnlyList<AddonCandidateView> Views(AddonCandidates candidates, TaskQueries queries, string taskPath, string language)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(queries);
        var folder = Path.GetFileName(Path.GetDirectoryName(taskPath)!);
        return candidates.List(taskPath).Select(c => new AddonCandidateView(c.Id, c.Title,
            c.Preview is null ? null : queries.FileUrl(folder, Path.GetFileName(c.Preview)), c.W, c.H, c.Hl2W, c.CurW, c.Corr, c.Verdict,
            c.Verdict is null ? null : EventText.VerdictLabel(c.Verdict, language), c.FromReserve, c.Complete, c.Missing, c.Deployed, c.Folder)).ToList();
    }

    public static void Register(UiHost host, IServiceProvider services, TaskQueries queries, Func<string> language,
        Func<string, Func<Task<OperationResult>>, Task<OperationResult>> exclusive)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentNullException.ThrowIfNull(language);
        ArgumentNullException.ThrowIfNull(exclusive);
        var candidates = services.GetRequiredService<AddonCandidates>();
        var surfaceSwitch = services.GetRequiredService<SurfaceSwitch>();
        string Task(System.Text.Json.JsonElement? p)
        {
            var material = UiHost.Str(p, "material");
            return queries.FindTask(UiHost.Str(p, "folder"), material) ?? throw new RpcException(RpcErrors.NotFound, material);
        }

        // decoding the textures takes a moment (first open of a layer): off the UI thread
        host.Register("addons.candidates", (p, ct) =>
        {
            var task = Task(p);
            return System.Threading.Tasks.Task.Run<object?>(() => Views(candidates, queries, task, language()), ct);
        });
        host.Register("addons.preview2k", (p, ct) =>
        {
            var task = Task(p);
            var id = UiHost.Str(p, "id");
            return System.Threading.Tasks.Task.Run<object?>(() =>
            {
                var png = candidates.Preview(task, id, AddonCandidates.CompareSize) ?? throw new RpcException(RpcErrors.NotFound, id);
                var folder = Path.GetFileName(Path.GetDirectoryName(task)!);
                // what the game shows now at the same size: the user compares which one is better
                var current = candidates.CurrentPreview(task);
                return new
                {
                    url = queries.FileUrl(folder, Path.GetFileName(png)),
                    current = current is null ? null : queries.FileUrl(folder, Path.GetFileName(current)),
                };
            }, ct);
        });
        host.Register("addons.install", async (p, ct) =>
        {
            var task = Task(p);
            var id = UiHost.Str(p, "id");
            return await exclusive(TaskFile.Load(task).Material ?? id, async () =>
            {
                var r = await surfaceSwitch.InstallFromWorkshopAsync(task, candidates, id, ct).ConfigureAwait(false);
                return new OperationResult(r.Status.ToString(), r.Summary, r.Preview);
            }).ConfigureAwait(false);
        });
    }
}
