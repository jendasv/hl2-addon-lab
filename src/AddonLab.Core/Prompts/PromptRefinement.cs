using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using AddonLab.Core.Preservation;
using AddonLab.Core.Py;
using AddonLab.Core.Tasks;

namespace AddonLab.Core.Prompts;

/// <summary>What the refiner gets (PLAN §7.4): task layer, current prompt, analysis, images and guidelines (paths).</summary>
public sealed record RefineRequest(
    string TaskFolder,
    string Material,
    string Stem,
    string? Role,
    string CurrentPrompt,
    string CurrentNegative,
    string Analysis,
    IReadOnlyList<string> Images,
    string? Guidelines,
    string? Scale = null);

/// <summary>Structured answer of the refiner: prompt paragraphs, negative, note for the user.</summary>
public sealed record RefineAnswer(string Prompt, string Negative, string Note);

/// <summary>Refines a prompt (implementation: Claude Code CLI, <c>AddonLab.Ai</c>).</summary>
public interface IPromptRefiner
{
    Task<RefineAnswer> RefineAsync(RefineRequest request, CancellationToken cancellationToken);
}

/// <summary>Result of applying a proposal.</summary>
public enum ApplyOutcome
{
    Applied,

    /// <summary>The PROMPT block changed since the proposal was made – nothing written (offer a diff).</summary>
    Conflict,
    NoProposal,
    NoLayer,

    /// <summary>The layer already contains exactly the proposed block.</summary>
    AlreadyApplied,
}

/// <summary>
/// Prompt refinement workflow (PLAN §7.4): <see cref="RefineAsync"/> stores the answer as a proposal
/// <c>navrh_&lt;stem&gt;.json</c> next to the task (prompt.txt untouched); <see cref="Apply"/> – the user's confirmation –
/// replaces the layer's PROMPT…Negativně block only when it still has the hash the refiner saw (manual edits made in
/// the meantime are never overwritten) and updates <c>prompt_hash</c> in the task.
/// </summary>
/// <remarks><c>nearArea</c> = <c>out\near_area.json</c>: real size of one texture repetition for the prompt's scale (null = estimate).</remarks>
public sealed class PromptRefinement(IPromptRefiner refiner, PreservingWriter writer, TimeProvider time, string? nearArea = null)
{
    public static string ProposalPath(string taskFolder, string stem) => Path.Combine(taskFolder, $"navrh_{stem}.json");

    public static string TaskPath(string taskFolder, string stem) => Path.Combine(taskFolder, $"ukol_{stem}.json");

    /// <summary>Builds the request from a task folder and layer stem (images that exist, analysis JSON, current block).</summary>
    public static RefineRequest Request(string taskFolder, string stem, string? guidelines, string? nearArea = null)
    {
        var task = TaskFile.Load(TaskPath(taskFolder, stem));
        var prompt = PromptFile.Load(Path.Combine(taskFolder, "prompt.txt"));
        var material = task.Material ?? throw new InvalidOperationException("Task without material.");
        var layer = prompt.FindLayer(material) ?? throw new InvalidOperationException($"Layer {material} not in prompt.txt.");
        var (text, negative) = SplitPrompt(layer.PromptText ?? "");
        var images = new[] { "screen.jpg", $"hl2_{stem}.png", $"hra_{stem}.png" }
            .Select(f => Path.Combine(taskFolder, f)).Where(File.Exists).ToList();
        var analysis = task.Root["rozbor"] is { } r ? PyJson.Dumps(r, ensureAscii: false) : "{}";
        var tex = PromptScale.LayerTexture(layer.Text);
        var scale = tex is { } t ? PromptScale.ForRefiner(PromptScale.Tile(nearArea, material, t.W, t.H), !PromptScale.FixedLayout(layer.Text, text)) : null;
        return new RefineRequest(taskFolder, material, stem, task.Role, text, negative, analysis, images,
            guidelines is not null && File.Exists(guidelines) ? guidelines : null, scale);
    }

    public async Task<JsonObject> RefineAsync(string taskFolder, string stem, string? guidelines, string model, CancellationToken cancellationToken)
    {
        var request = Request(taskFolder, stem, guidelines, nearArea);
        var prompt = PromptFile.Load(Path.Combine(taskFolder, "prompt.txt"));
        var baseHash = prompt.FindLayer(request.Material)!.PromptHash;
        var answer = await refiner.RefineAsync(request, cancellationToken).ConfigureAwait(false);
        var proposal = new JsonObject
        {
            ["material"] = request.Material,
            ["model"] = model,
            ["datum"] = time.GetLocalNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            ["zaklad_hash"] = baseHash,
            ["prompt"] = answer.Prompt,
            ["negativ"] = answer.Negative,
            ["poznamka"] = answer.Note,
            ["obrazky"] = new JsonArray([.. request.Images.Select(i => (JsonNode)Path.GetFileName(i))]),
            ["blok"] = Block(answer, request.Images.Select(Path.GetFileName).OfType<string>().ToList(), time.GetLocalNow()),
        };
        var text = PyJson.Dumps(proposal, indent: 1, ensureAscii: false).Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n";
        writer.Write(ProposalPath(taskFolder, stem), new UTF8Encoding(false).GetBytes(text));
        return proposal;
    }

    public ApplyOutcome Apply(string taskFolder, string stem)
    {
        var proposalPath = ProposalPath(taskFolder, stem);
        if (!File.Exists(proposalPath))
        {
            return ApplyOutcome.NoProposal;
        }

        var proposal = (JsonObject)PyJson.Parse(File.ReadAllText(proposalPath, Encoding.UTF8))!;
        var promptPath = Path.Combine(taskFolder, "prompt.txt");
        var prompt = PromptFile.Load(promptPath);
        var material = (string)proposal["material"]!;
        if (prompt.FindLayer(material) is null)
        {
            return ApplyOutcome.NoLayer;
        }

        if (prompt.FindLayer(material)!.PromptText == (string)proposal["blok"]!)
        {
            return ApplyOutcome.AlreadyApplied;
        }

        if (!prompt.TryReplacePrompt(material, (string)proposal["zaklad_hash"]!, (string)proposal["blok"]!))
        {
            return ApplyOutcome.Conflict;
        }

        writer.Write(promptPath, prompt.ToBytes());
        var taskPath = TaskPath(taskFolder, stem);
        var task = TaskFile.Load(taskPath);
        task.PromptHash = prompt.HashOf(material);
        task.Save(taskPath, writer);
        proposal["pouzito"] = time.GetLocalNow().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        var text = PyJson.Dumps(proposal, indent: 1, ensureAscii: false).Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n";
        writer.Write(proposalPath, new UTF8Encoding(false).GetBytes(text));
        return ApplyOutcome.Applied;
    }

    /// <summary>
    /// The PROMPT…Negativně sub-block in the format of prompt.txt (CRLF, paragraphs separated by an empty line,
    /// negative on one line). Header: <c>PROMPT (upřesněno Claudem dd. mm. podle &lt;images&gt;)</c>.
    /// </summary>
    public static string Block(RefineAnswer answer, IReadOnlyList<string> images, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(answer);
        ArgumentNullException.ThrowIfNull(images);
        var paragraphs = Normalize(answer.Prompt).Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => string.Join(" ", p.Split('\n', StringSplitOptions.TrimEntries)));
        var source = images.Count > 0 ? " podle " + string.Join(", ", images) : "";
        var negative = string.Join(" ", Normalize(answer.Negative).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var sb = new StringBuilder();
        sb.Append(PromptFile.PromptPrefix).Append(" (upřesněno Claudem ").Append(now.ToString("dd'. 'MM'.'", CultureInfo.InvariantCulture))
            .Append(source).Append(")\r\n\r\n");
        sb.Append(string.Join("\r\n\r\n", paragraphs)).Append("\r\n\r\n");
        sb.Append(PromptFile.NegativePrefix).Append(' ').Append(negative).Append("\r\n");
        return sb.ToString();
    }

    /// <summary>Splits a PROMPT sub-block into prompt text (without the header line) and the negative.</summary>
    public static (string Prompt, string Negative) SplitPrompt(string block)
    {
        ArgumentNullException.ThrowIfNull(block);
        var lines = Normalize(block).Split('\n').ToList();
        var neg = lines.FindLastIndex(l => l.StartsWith(PromptFile.NegativePrefix, StringComparison.Ordinal));
        var negative = neg >= 0 ? lines[neg][PromptFile.NegativePrefix.Length..].Trim() : "";
        var body = lines.Skip(1).Take((neg >= 0 ? neg : lines.Count) - 1);
        return (string.Join("\n", body).Trim(), negative);
    }

    private static string Normalize(string s) => s.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
}
