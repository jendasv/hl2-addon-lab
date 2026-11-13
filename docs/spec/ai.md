# AI – upscaler, model store, prompt refinement (F5)

Module `AddonLab.Ai` (+ `Core.Prompts.PromptRefinement`, `Imaging.Ssim`, `Host.AiContext`). No Python model apart from
the Upscayl call ([own-surface.md](own-surface.md) §5). Decisions of 12 Nov 2026 (PLAN §16 q. 3, 4).

## 1. Model store (`Ai.Models`, ADR-11)
- Catalog `Models\models.json` (embedded): `id, name, author, file, size, sha256, license, licenseUrl, page, urls[], scale`.
  Default upscaler `ultrasharp-v2` = **4x-UltraSharpV2 (DAT2), Kim2091, CC BY-NC-SA 4.0** (non-commercial),
  `4x-UltraSharpV2_fp32_op17.onnx`, 51 800 517 B, SHA-256 `6c0201e3…bf0a5` – size and hash taken from OpenModelDB
  (`OpenModelDB/open-model-database`, GitHub), i.e. independent of the download host.
- Folder `C:\addonlab\out\app_models\`. State: `Missing | Ready | Corrupt` (size, then SHA-256).
- Download only on an explicit request (UI button / `al model download [id] --yes`; without `--yes` it prints source,
  licence and size and exits with code 3). URLs are tried in order (mirrors); the data go to `<file>.part` with an
  incremental SHA-256; only a matching file is moved into place. A corrupt existing file is moved away via Preserve.
- `al model import <file> [--id]`: a file downloaded by hand (blocked host) – size + SHA-256 checked, copied.
- **Network trap [verified 12 Nov]:** `huggingface.co` is unreachable from this PC (TLS connection reset), `hf-mirror.com`
  redirects back to it (308). The model has to be downloaded in a browser / another network and imported.

## 2. Upscaler (`Ai.Upscaling.OnnxUpscaler`, ADR-5)
- ONNX Runtime 1.24 + DirectML (`Microsoft.ML.OnnxRuntime.DirectML`), GPU adapter 0; on failure (or `ai.gpu = false`) CPU.
  DirectML needs `EnableMemoryPattern = false`, sequential execution.
- Input = first model input, NCHW float RGB 0..1; output ×scale. Tiles of 192 px with 16 px context (clamped to the
  image), padded by mirror reflection to a multiple of 32; only the tile centre is written. Output byte = `round(v·255)`
  clamped.
- 4× model with output scale 2 → 2×2 area average (integer, half up) – the same as Upscayl `-s 2`.
- `IUpscaler` for OwnSurface: `AiContext.CreateUpscaler` opens the session lazily on the first upscale; a missing model
  fails with a localized message pointing to `al model download`. `al upscale <in> <out>` for manual tests.
- **Parity**: metric, not bytes – `Imaging.Ssim` (luma BT.601, Gaussian 11×11 σ 1.5, K1 0.01, K2 0.03, valid interior)
  against the corpus `up2.png` (Upscayl, **UltraSharp V1**); test `UpscalerParityTests` (cases with an upscale and
  without tile_prep), threshold 0.98. With V2 the threshold is informative – V2 deliberately looks different (PLAN F5).

## 3. Prompt refinement (`Core.Prompts.PromptRefinement`, `Ai.Claude.ClaudeCliRefiner`, PLAN §7.4)
**Deviation from PLAN §7.4 (user decision 12 Nov):** not the Claude API but the user's **Claude Code CLI** (subscription,
no API key, no extra cost). Manual trigger only (button / `al prompt refine <material>`). Model from the settings
(`ai.agent.model`, default `opus`), executable `ai.agent.executable` (default `claude`) – see §4.

- Request: task layer (`ukol_<stem>.json` + `prompt.txt` layer by material), current PROMPT text (without the header
  line) and negative, `rozbor` as JSON, images that exist (`screen.jpg`, `hl2_<stem>.png`, `hra_<stem>.png`), guidelines
  `C:\addonlab\lessons\surfaces.md` (read by Claude – always the current file, instead of an embedded system prompt).
- Call: `claude -p --model <m> --output-format json --json-schema <schema> --allowedTools Read --add-dir <task folder>
  [--add-dir <lessons>]`, request text (resource `Claude\refine_instructions.txt`, Czech – it is prompt content) on
  stdin (UTF-8), working directory `%TEMP%\addonlab_claude` (outside `C:\addonlab` → no project CLAUDE.md is loaded),
  timeout 10 min. Schema `{prompt, negativ, poznamka}` (strings, all required).
- Result: `structured_output` of the JSON result; `is_error` or missing structured output → error with the result tail.
- Executable: full `.exe` path, or PATH with `.exe`; an npm `.cmd` shim → the `"%dp0%\…\claude.exe"` it calls
  (`Process` cannot start `.cmd` without a shell and JSON arguments would not survive `cmd.exe`).
- **Proposal** `navrh_<stem>.json` next to the task (new file; UTF-8 without BOM, CRLF, indent 1):
  `material, model, datum, zaklad_hash` (hash of the PROMPT sub-block the refiner saw), `prompt, negativ, poznamka,
  obrazky, blok` (+ `pouzito` after applying). prompt.txt is not touched.
- **Block**: `PROMPT (upřesněno Claudem dd. mm. podle <images>)`, empty line, paragraphs (split on empty lines, inner
  newlines → space) separated by an empty line, empty line, `Negativně: <negative on one line>`; CRLF.
- **Apply** (`al prompt apply <material>` = the user's confirmation): `PromptFile.TryReplacePrompt` with `zaklad_hash` –
  already equal to the proposal → `AlreadyApplied`; replaced only when the block is still what the refiner saw; otherwise `Conflict`, nothing written (PLAN §7.3: manual
  edits are never overwritten). prompt.txt and the task are written through PreservingWriter; `prompt_hash` updated.

## 4. Agent CLI layer and console (`Ai.Agents`, ADR-17/18)
- `IAgentProvider`: `Headless(AgentCall)` (stdin request, JSON schema, read-only dirs, work dir) → `ParseHeadless` →
  structured `JsonObject`; `Interactive(workDir, dirs)` → process for a console session (no redirection);
  `InstructionFiles` (Claude: `CLAUDE.md`). `AgentProviders.Create(profile)` by `provider` id; unknown id → error
  listing the supported ones. Only `claude` (`ClaudeCodeProvider`) exists now.
- Settings `ai.agent`: `provider` (`claude`), `executable` (`claude`, PATH / npm shim resolved), `model` (`opus`),
  `extraArgs` (appended to every call). Replaces the earlier `ai.claudeCli` / `ai.claudeModel` (same day, no users).
- `AgentPromptRefiner` = §3 on top of any provider (work dir `%TEMP%\addonlab_agent`).
- **Workspace** `C:\addonlab\out\app_agent\`: instruction files = provider's names + `AGENTS.md`, text from the
  resource `Agents\agent_workspace.md` (Czech – it is the agent's working document; placeholders: file, language, al
  path, tasks, surfaces, custom, lessons), CRLF, UTF-8 without BOM, written through PreservingWriter (only on change).
  The folder lies outside `C:\addonlab\app` → the development CLAUDE.md is not loaded, `C:\addonlab\CLAUDE.md` (project rules) is.
- `al agent [--prepare]`: writes the workspace and starts the interactive session in the terminal (with `--add-dir`
  tasks and surfaces). The GUI console (F7) runs the same `Interactive` process in a ConPTY pseudo console + xterm.js.

## 5. Two upscalers (ADR-19, 13 Nov)
- Catalog entries have `kind`: `onnx` (downloaded file, `OnnxUpscaler`) or `upscayl` (`file` = ncnn model name of the
  installed Upscayl, nothing to download; `size`/`sha256` empty).
- `ultrasharp-v1` (`upscayl`, default): `upscayl-bin -i <in> -o <out> -m <ai.upscayl>\models -n ultrasharp-4x -s 2 -f png`
  – the exact call of `own_surface.py`; parity test = pixel-identical to the corpus `up2.png`.
- `ultrasharp-v2` (`onnx`): §1; compared visually (SSIM 0.72–0.83 vs V1 is expected, not a failure).
- Choice: setting `ai.upscalerModel`; per call `al upscale --model <id>`, per surface `al surface build --upscaler <id>`.
  `al model download|import` only for `onnx` entries; `al model list` marks the current one with `*`.
- ONNX Runtime log level = error (its warnings on stderr broke PowerShell callers).

- **Refine instructions (13 Nov)**: the agent writes a detailed, self-contained prompt (material, layout and scale in % of
  the image and cm, colours, wear, surface structure; 4–6 paragraphs, 2K quality) that works without the attached image.
- **Automatic refinement** (setting `ai.agent.autoRefine`, default off): `Host/Ui/AutoRefiner` subscribes to
  `TaskCreated` (GUI window only), refines each new layer one by one and applies the proposal (hash check – edits made
  meanwhile are kept; a conflict leaves the proposal in the detail). Events `PromptRefineStarted`, `PromptRefined`
  (outcome), `PromptRefineFailed`. The setting is read per task, no restart needed.
