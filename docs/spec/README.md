# Specifications of ported modules (F0)

The source of truth is the oracle code (state as of 12 Nov 2026):
`C:\addonlab\app\legacy\povrch.py`, `C:\addonlab\tools\own_surface.py`, `tile_prep.py`, `srclib.py`, `vtf2png.py`,
`ai_package.py` (`decode_alpha`), `texture_detail.py` (`mip_offsets`, `dxt_color_block`), `own_alpha.py`
(`bilinear`, `write_rgba`), `pbrtool\pbrtool.cs`. The specs describe **behaviour including traps and oddities** that the
port must preserve (ADR-4: 1:1 port). Where C# deliberately deviates, it is listed as a "Deviation" in the respective
spec together with the reason.

Czech strings in quotes or code blocks are **data** produced by the oracle (file contents, log lines, state values) and
must stay byte-identical – they are not translated.

| spec | C# module (PLAN §4) | Python |
|---|---|---|
| [formats.md](formats.md) | `Core.Tasks.TaskFile`, `PromptFile`, state files | JSON / prompt.txt / VMT / state |
| [pyformat.md](pyformat.md) | `Core.PyFormat`, `Core.PyJson` | `json.dumps`, `repr(float)`, `%` formatting, `round` |
| [gamefs.md](gamefs.md) | `Core.GameFs`, `Core.Preserve` | `srclib.FileSystem`, `Source`, `VPK`, `base_sources`, `custom_addons`, `decode_text`, `vtf_info`, `preserve` |
| [imaging.md](imaging.md) | `Imaging.Vtf`, `Imaging.Png`, `Imaging.Vtf.Alpha`, `Imaging.TilePrep`, `Imaging.Pbr` | `vtf2png`, `texture_detail`, `ai_package.decode_alpha`, `tile_prep`, `own_alpha`, `pbrtool.cs` |
| [console-log.md](console-log.md) | `Core.Watch.ConsoleLogParser`, watcher state | `samples_from`, `read_log`, `base_material`, `pick_map`, `step` (log part) |
| [bsp.md](bsp.md) | `Core.Bsp` | `lump`, `map_faces`, `face_ray`, `cone`, `view_dir`, `overlays_at`, `map_bsp` |
| [analysis.md](analysis.md) | `Core.Analysis` | `analyze`, `category`, `ratio`, `recipe` |
| [prompts.md](prompts.md) | `Core.Prompts.Template`, `PromptFile` (blocks, PLAN §7.3) | `SLOVA`, `KAT`, `prompt_text`, prompt.txt assembly in `make_task` |
| [tasks.md](tasks.md) | `Core.Tasks` | `make_task`, `tasks`, state machine |
| [own-surface.md](own-surface.md) | `Core.Surface.OwnSurface`, `Core.Surface.Vmt` | `own_surface.py` |
| [reserve.md](reserve.md) | `Core.Reserve` | `rezerva()` in povrch.py, `rezerva.py`, `install_rezerva.py` |
| [watcher.md](watcher.md) | `Core.Watch.F7Watcher`, `ImageDetector`, `IEventBus` | `step`, `main`, `process_image`, `POVRCH:` events |
| [deploy.md](deploy.md) | `Core.Deploy.PythonPipeline`, deploy lock | `deploy`, `check_all`, `mask_audit`, `make_fixes`, `scale_fix_update`, `vpk_build` (not ported – ADR-10) |
| [ai.md](ai.md) | `Ai.Models`, `Ai.Upscaling`, `Ai.Claude`, `Core.Prompts.PromptRefinement` | Upscayl call only (F5) |
| [parity.md](parity.md) | `tests\…Parity` | `legacy\korpus\make_corpus.py`, `app\parity\` |

## Coverage of PLAN §4
Every row of the §4 table has a spec above. `Core.Deploy.PythonPipeline` is not ported; its spec describes the call
interface. `Ai.Upscaler` and `Ai.Claude` have no Python model apart from the Upscayl call – the F5 spec is [ai.md](ai.md).

## General porting rules (summary of `app\CLAUDE.md`)
- Invariant culture, ordinal sorting, Python `round` = banker's rounding, `//` and `%` = floor semantics, `int` → `long` for offsets.
- Output texts and JSON reproduced byte for byte – rules in [pyformat.md](pyformat.md).
- No file is deleted or overwritten without `Preserve` (exceptions are named explicitly in the specs – the oracle itself
  rewrites `ukol_*.json`, `povrch_state.json`, `own_surfaces.json`, `scale_fix.json` without a backup).
- UI texts are localized (ADR-14); oracle data strings are not.
