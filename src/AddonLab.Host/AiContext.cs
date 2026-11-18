using AddonLab.Ai.Agents;
using AddonLab.Ai.Prompts;
using AddonLab.Ai.Models;
using AddonLab.Ai.Upscaling;
using AddonLab.Core.Preservation;
using AddonLab.Core.Prompts;
using AddonLab.Core.Surface;
using AddonLab.Host.Localization;
using AddonLab.Host.Settings;

namespace AddonLab.Host;

/// <summary>AI services of the app: model store (<c>out\app_models</c>) and the upscaler from the settings.</summary>
public sealed class AiContext(AppSettings settings, Preserve preserve, HttpClient http)
{
    public ModelStore Models { get; } = new(Path.Combine(settings.Paths.AddonlabRoot, "out", "app_models"), preserve, http);

    public AiSettings Settings => settings.Ai;

    /// <summary>Guidelines for surfaces (<c>lessons\surfaces.md</c>) – read by Claude, always the current version.</summary>
    public string Guidelines => Path.Combine(settings.Paths.AddonlabRoot, "lessons", "surfaces.md");

    /// <summary>The agent CLI from the settings (ADR-17; default Claude Code).</summary>
    public IAgentProvider Agent => AgentProviders.Create(new AgentProfile(
        settings.Ai.Agent.Provider, settings.Ai.Agent.Executable, settings.Ai.Agent.Model, settings.Ai.Agent.ExtraArgs));

    /// <summary>Prompt refinement through the agent CLI (decision 12 Nov).</summary>
    public PromptRefinement CreateRefinement(PreservingWriter writer, TimeProvider time) =>
        new(new AgentPromptRefiner(Agent), writer, time, NearArea);

    /// <summary><c>out\near_area.json</c> – size of one texture repetition per material in the maps (prompt scale).</summary>
    public string NearArea => Path.Combine(settings.Paths.AddonlabRoot, "out", "near_area.json");

    /// <summary>Console workspace <c>out\app_agent</c> (ADR-17).</summary>
    public AgentWorkspaceInfo Workspace(string alPath, string language) => new(
        Path.Combine(settings.Paths.AddonlabRoot, "out", "app_agent"), alPath, language, settings.Paths.Tasks,
        Path.Combine(settings.Paths.AddonlabRoot, "surfaces"), settings.Paths.CustomSrc, Guidelines);

    /// <summary>Upscayl runner for an <c>upscayl</c> catalog entry.</summary>
    public UpscaylUpscaler Upscayl(ModelInfo model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return new UpscaylUpscaler(settings.Ai.Upscayl, model.File);
    }

    /// <summary>State of a catalog entry: ONNX = file in the store; Upscayl = installed exe + model.</summary>
    public async Task<ModelState> StateAsync(ModelInfo model, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.IsUpscayl
            ? Upscayl(model).Available ? ModelState.Ready : ModelState.Missing
            : await Models.StateAsync(model, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where the model lives (file or Upscayl folder) – for messages.</summary>
    public string LocationOf(ModelInfo model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.IsUpscayl ? Upscayl(model).ModelsDir : Models.PathOf(model);
    }

    /// <summary>
    /// Upscaler created on first use (loading an ONNX session takes seconds); <paramref name="modelId"/> overrides the
    /// setting (choice per surface). A missing model fails with a localized message.
    /// </summary>
    public IUpscaler CreateUpscaler(string language, string? modelId = null) => new LazyUpscaler(this, language, modelId);

    public async Task<IUpscaler> OpenUpscalerAsync(string language, string? modelId, CancellationToken cancellationToken)
    {
        var id = modelId ?? settings.Ai.UpscalerModel;
        var model = ModelCatalog.Find(id) ?? throw new InvalidOperationException(Text.Get("error.model.unknown", language, id));
        if (await StateAsync(model, cancellationToken).ConfigureAwait(false) != ModelState.Ready)
        {
            throw new InvalidOperationException(Text.Get(model.IsUpscayl ? "error.model.upscayl" : "error.model.missing", language, model.Id, LocationOf(model)));
        }

        return model.IsUpscayl ? Upscayl(model) : new OnnxUpscaler(Models.PathOf(model), model.Scale, 2, settings.Ai.Gpu);
    }

    private sealed class LazyUpscaler(AiContext ai, string language, string? modelId) : IUpscaler
    {
        public async Task UpscaleAsync(string input, string output, CancellationToken cancellationToken)
        {
            var up = await ai.OpenUpscalerAsync(language, modelId, cancellationToken).ConfigureAwait(false);
            try
            {
                await up.UpscaleAsync(input, output, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                (up as IDisposable)?.Dispose();
            }
        }
    }
}
