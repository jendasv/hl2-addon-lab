using System.Text.Json;
using System.Text.Json.Serialization;
using AddonLab.Ai.Models;
using AddonLab.Host.Contract;
using AddonLab.Host.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Host.Ui;

public sealed record PathsView(
    [property: JsonPropertyName("addonlabRoot")] string AddonlabRoot,
    [property: JsonPropertyName("customSrc")] string CustomSrc,
    [property: JsonPropertyName("game")] string Game,
    [property: JsonPropertyName("workshop")] string Workshop,
    [property: JsonPropertyName("tasks")] string Tasks,
    [property: JsonPropertyName("python")] string Python);

public sealed record AgentView(
    [property: JsonPropertyName("provider")] string Provider,
    [property: JsonPropertyName("executable")] string Executable,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("extraArgs")] IReadOnlyList<string> ExtraArgs,
    [property: JsonPropertyName("autoRefine")] bool AutoRefine = false);

public sealed record AiView(
    [property: JsonPropertyName("upscalerModel")] string UpscalerModel,
    [property: JsonPropertyName("upscayl")] string Upscayl,
    [property: JsonPropertyName("gpu")] bool Gpu,
    [property: JsonPropertyName("agent")] AgentView Agent);

/// <summary>Editable part of <c>app_settings.json</c> (language has its own message, secrets are write-only).</summary>
public sealed record SettingsView(
    [property: JsonPropertyName("paths")] PathsView Paths,
    [property: JsonPropertyName("ai")] AiView Ai);

public sealed record ModelView(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("upscayl")] bool Upscayl,
    [property: JsonPropertyName("sizeMb")] double SizeMb,
    [property: JsonPropertyName("license")] string License,
    [property: JsonPropertyName("state")] string State);

/// <summary><c>settings.get</c>: values, which paths exist, which secrets are stored (never their values), upscaler models.</summary>
public sealed record SettingsInfo(
    [property: JsonPropertyName("settings")] SettingsView Settings,
    [property: JsonPropertyName("missingPaths")] IReadOnlyList<string> MissingPaths,
    [property: JsonPropertyName("secrets")] IReadOnlyDictionary<string, bool> Secrets,
    [property: JsonPropertyName("models")] IReadOnlyList<ModelView> Models,
    [property: JsonPropertyName("file")] string File);

/// <summary>
/// Settings screen (F7e). Services read the settings when the app starts, so a saved change (except the language) takes
/// effect after a restart; <c>settings.save</c> keeps unknown keys (<c>Extra</c>) and stores API keys only DPAPI-protected.
/// </summary>
public static class SettingsMethods
{
    /// <summary>API keys the screen offers (stored in <see cref="AppSettings.Secrets"/>).</summary>
    public static readonly IReadOnlyList<string> SecretNames = ["openai"];

    public static SettingsView View(AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var p = s.Paths;
        var a = s.Ai;
        return new SettingsView(new PathsView(p.AddonlabRoot, p.CustomSrc, p.Game, p.Workshop, p.Tasks, p.Python),
            new AiView(a.UpscalerModel, a.Upscayl, a.Gpu, new AgentView(a.Agent.Provider, a.Agent.Executable, a.Agent.Model, a.Agent.ExtraArgs, a.Agent.AutoRefine)));
    }

    /// <summary>Keys of paths that do not exist (python and the agent executable are files, the rest folders).</summary>
    public static List<string> MissingPaths(SettingsView v)
    {
        ArgumentNullException.ThrowIfNull(v);
        var missing = new List<string>();
        void Dir(string key, string path)
        {
            if (!Directory.Exists(path))
            {
                missing.Add(key);
            }
        }

        Dir("paths.addonlabRoot", v.Paths.AddonlabRoot);
        Dir("paths.customSrc", v.Paths.CustomSrc);
        Dir("paths.game", v.Paths.Game);
        Dir("paths.workshop", v.Paths.Workshop);
        Dir("paths.tasks", v.Paths.Tasks);
        if (!File.Exists(v.Paths.Python))
        {
            missing.Add("paths.python");
        }

        Dir("ai.upscayl", v.Ai.Upscayl);
        return missing;
    }

    /// <summary>Applies the view onto stored settings (unknown keys and the language stay). Secrets: value = set, "" = remove, absent = keep.</summary>
    public static void Apply(AppSettings s, SettingsView v, IReadOnlyDictionary<string, string?>? secrets)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(v);
        if (ModelCatalog.All.All(m => !string.Equals(m.Id, v.Ai.UpscalerModel, StringComparison.Ordinal)))
        {
            throw new RpcException(RpcErrors.BadRequest, "ai.upscalerModel: " + v.Ai.UpscalerModel);
        }

        var p = s.Paths;
        (p.AddonlabRoot, p.CustomSrc, p.Game, p.Workshop, p.Tasks, p.Python) =
            (v.Paths.AddonlabRoot.Trim(), v.Paths.CustomSrc.Trim(), v.Paths.Game.Trim(), v.Paths.Workshop.Trim(), v.Paths.Tasks.Trim(), v.Paths.Python.Trim());
        var a = s.Ai;
        (a.UpscalerModel, a.Upscayl, a.Gpu) = (v.Ai.UpscalerModel, v.Ai.Upscayl.Trim(), v.Ai.Gpu);
        (a.Agent.Provider, a.Agent.Executable, a.Agent.Model) = (v.Ai.Agent.Provider.Trim(), v.Ai.Agent.Executable.Trim(), v.Ai.Agent.Model.Trim());
        a.Agent.ExtraArgs = v.Ai.Agent.ExtraArgs.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        a.Agent.AutoRefine = v.Ai.Agent.AutoRefine;
        foreach (var (name, value) in secrets ?? new Dictionary<string, string?>())
        {
            if (!SecretNames.Contains(name))
            {
                throw new RpcException(RpcErrors.BadRequest, "secret: " + name);
            }

            if (value is not null)
            {
                s.SetSecret(name, value.Trim());
            }
        }
    }

    public static void Register(UiHost host, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(services);
        var store = services.GetRequiredService<SettingsStore>();
        var ai = services.GetRequiredService<AiContext>();
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        async Task<SettingsInfo> Info(CancellationToken ct)
        {
            var s = store.Load();
            var view = View(s);
            var models = new List<ModelView>();
            foreach (var m in ModelCatalog.All)
            {
                var state = await ai.StateAsync(m, ct).ConfigureAwait(false);
                models.Add(new ModelView(m.Id, m.Name, m.IsUpscayl, Math.Round(m.Size / 1048576.0, 1), m.License, state.ToString()));
            }

            return new SettingsInfo(view, MissingPaths(view), SecretNames.ToDictionary(n => n, s.Secrets.ContainsKey, StringComparer.Ordinal),
                models, store.Path);
        }

        host.Register("settings.get", async (_, ct) => await Info(ct).ConfigureAwait(false));
        host.Register("settings.save", async (p, ct) =>
        {
            if (p is not { ValueKind: JsonValueKind.Object } o || !o.TryGetProperty("settings", out var sv)
                || sv.Deserialize<SettingsView>(json) is not { Paths: not null, Ai.Agent: not null } view)
            {
                throw new RpcException(RpcErrors.BadRequest, "settings");
            }

            var secrets = o.TryGetProperty("secrets", out var sec) && sec.ValueKind == JsonValueKind.Object
                ? sec.Deserialize<Dictionary<string, string?>>(json)
                : null;
            var s = store.Load();
            Apply(s, view, secrets);
            store.Save(s);
            return await Info(ct).ConfigureAwait(false);
        });
    }
}
