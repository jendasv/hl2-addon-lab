using AddonLab.Core.Events;

namespace AddonLab.Core.Prompts;

/// <summary>Automatic refinement of a new layer's prompt started (setting <c>ai.agent.autoRefine</c>).</summary>
public sealed record PromptRefineStarted(string Material) : AppEvent;

/// <summary>Automatic refinement finished; <paramref name="Outcome"/> = result of applying the proposal.</summary>
public sealed record PromptRefined(string Material, ApplyOutcome Outcome) : AppEvent;

/// <summary>Automatic refinement failed – the task keeps the template prompt (the button still works).</summary>
public sealed record PromptRefineFailed(string Material, string Message) : AppEvent;
