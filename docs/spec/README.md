# Specifikace portovaných modulů (F0)

Zdroj pravdy je kód orákula (stav 12. 11. 2026):
`C:\addonlab\app\legacy\povrch.py`, `C:\addonlab\tools\own_surface.py`, `tile_prep.py`, `srclib.py`, `vtf2png.py`,
`ai_package.py` (`decode_alpha`), `texture_detail.py` (`mip_offsets`, `dxt_color_block`), `own_alpha.py`
(`bilinear`, `write_rgba`), `pbrtool\pbrtool.cs`. Spec popisuje **chování včetně pastí a podivností**, které port musí
zachovat (ADR-4: port 1:1). Kde se C# záměrně odchýlí, je to v kapitole „Odchylky“ dané spec se zdůvodněním.

| spec | modul C# (PLAN §4) | Python |
|---|---|---|
| [formats.md](formats.md) | `Core.Tasks.TaskFile`, `PromptFile`, stavové soubory | JSON/prompt.txt/VMT/state |
| [pyformat.md](pyformat.md) | `Core.PyFormat`, `Core.PyJson` | `json.dumps`, `repr(float)`, `%`-formát, `round` |
| [gamefs.md](gamefs.md) | `Core.GameFs`, `Core.Preserve` | `srclib.FileSystem`, `Source`, `VPK`, `base_sources`, `custom_addons`, `decode_text`, `vtf_info`, `preserve` |
| [imaging.md](imaging.md) | `Imaging.Vtf`, `Imaging.Png`, `Imaging.Vtf.Alpha`, `Imaging.TilePrep`, `Imaging.Pbr` | `vtf2png`, `texture_detail`, `ai_package.decode_alpha`, `tile_prep`, `own_alpha`, `pbrtool.cs` |
| [console-log.md](console-log.md) | `Core.Watch.ConsoleLogParser`, stav hlídače | `samples_from`, `read_log`, `base_material`, `pick_map`, `step` (log část) |
| [bsp.md](bsp.md) | `Core.Bsp` | `lump`, `map_faces`, `face_ray`, `cone`, `view_dir`, `overlays_at`, `map_bsp` |
| [analysis.md](analysis.md) | `Core.Analysis` | `analyze`, `category`, `ratio`, `recipe` |
| [prompts.md](prompts.md) | `Core.Prompts.Template`, `PromptFile` (bloky §7.3) | `SLOVA`, `KAT`, `prompt_text`, skládání prompt.txt v `make_task` |
| [tasks.md](tasks.md) | `Core.Tasks` | `make_task`, `tasks`, stavový automat |
| [own-surface.md](own-surface.md) | `Core.Surface.OwnSurface`, `Core.Surface.Vmt` | `own_surface.py` |
| [reserve.md](reserve.md) | `Core.Reserve` | `rezerva()` v povrch.py, `rezerva.py`, `install_rezerva.py` |
| [watcher.md](watcher.md) | `Core.Watch.F7Watcher`, `ImageDetector`, `IEventBus` | `step`, `main`, `process_image`, události `POVRCH:` |
| [deploy.md](deploy.md) | `Core.Deploy.PythonPipeline`, zámek nasazení | `deploy`, `check_all`, `mask_audit`, `make_fixes`, `scale_fix_update`, `vpk_build` (neportuje se – ADR-10) |
| [parity.md](parity.md) | `tests\…Parity` | `legacy\korpus\make_corpus.py`, `app\parity\` |

## Pokrytí modulů z PLAN §4
Každý řádek tabulky §4 má spec výše. `Core.Deploy.PythonPipeline` se neportuje, spec popisuje rozhraní volání.
`Ai.Upscaler`, `Ai.Claude` nemají Python vzor kromě volání Upscaylu – jejich kontrakt je v [own-surface.md](own-surface.md) §Upscale
a v PLAN §7.4; podrobná spec vznikne v F5 (rozhodnutí o modelu – PLAN §16 ot. 3).

## Obecné zásady portu (shrnutí z `app\CLAUDE.md`)
- Kultura invariantní, řazení ordinal, Python `round` = banker's, `//` a `%` = floor, `int` → `long` u offsetů.
- Výstupní texty a JSON napodobit bajtově – pravidla v [pyformat.md](pyformat.md).
- Žádný soubor se nemaže ani nepřepisuje bez `Preserve` (výjimky jsou v jednotlivých spec výslovně uvedené –
  orákulum samo přepisuje `ukol_*.json`, `povrch_state.json`, `own_surfaces.json`, `scale_fix.json` bez zálohy).
