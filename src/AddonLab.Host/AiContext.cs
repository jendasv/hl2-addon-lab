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
        new(new AgentPromptRefiner(Agent), writer, time);

    /// <summary>Console workspace <c>out\app_agent</c> (ADR-17).</summary>
    public AgentWorkspaceInfo Workspace(string alPath, string language) => new(
        Path.Combine(settings.Paths.AddonlabRoot, "out", "app_agent"), alPath, language, settings.Paths.Tasks,
        Path.Combine(settings.Paths.AddonlabRoot, "surfaces"), settings.Paths.CustomSrc, Guidelines);

    /// <summary>
    /// Upscaler created on first use (loading the session takes seconds); a missing or corrupt model fails with a
    /// localized message pointing to <c>al model download</c>.
    /// </summary>
    public IUpscaler CreateUpscaler(string language) => new LazyUpscaler(this, language);

    public async Task<OnnxUpscaler> OpenUpscalerAsync(string language, CancellationToken cancellationToken)
    {
        var model = ModelCatalog.Find(settings.Ai.UpscalerModel)
            ?? throw new InvalidOperationException(Text.Get("error.model.unknown", language, settings.Ai.UpscalerModel));
        if (await Models.StateAsync(model, cancellationToken).ConfigureAwait(false) != ModelState.Ready)
        {
            throw new InvalidOperationException(Text.Get("error.model.missing", language, model.Id));
        }

        return new OnnxUpscaler(Models.PathOf(model), model.Scale, 2, settings.Ai.Gpu);
    }

    private sealed class LazyUpscaler(AiContext ai, string language) : IUpscaler
    {
        public async Task UpscaleAsync(string input, string output, CancellationToken cancellationToken)
        {
            using var up = await ai.OpenUpscalerAsync(language, cancellationToken).ConfigureAwait(false);
            await up.UpscaleAsync(input, output, cancellationToken).ConfigureAwait(false);
        }
    }
}
