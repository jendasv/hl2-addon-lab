# Parity – corpus and parity tests

## 1. Generator
`C:\addonlab\app\legacy\korpus\make_corpus.py` (Python oracle, LibreOffice 3.8):
```
"C:\Program Files\LibreOffice\program\python.exe" app\legacy\korpus\make_corpus.py                 → app\parity\korpus\
… make_corpus.py --casti=log,bsp --out=<folder>                                                    → selected parts only
… make_corpus.py --casti=own --own=wood/woodfloor007a,overlays/gravelpath01a                      → selected recipes only
… make_corpus.py --overit                                                                          → 2 runs (parity\overeni_a, _b) + parity\overeni.json
```
It does **not** modify the shared tools or `legacy\povrch.py` (F0 decision: instead of an output-root parameter in the
oracle code, the corpus is a wrapper that redirects global paths – `povrch.UKOLY/SURF/SHOTS/STATE`,
`own_surface.ROOT/DEST/MEMORY`, `srclib.CUSTOM` only during own, `srclib.preserve` disabled; time frozen at
12 Nov 2026 12:00:00). The generator is part of the Python oracle (`legacy\`) and keeps its Czech names; corpus file
names and JSON keys are a test-data format.
Reads: the game, `custom_src`, `measure\`, `surfaces\`, `out\rezerva`, `out\scale_fix.json`, `out\phase4_keep.txt`,
`out\own_surfaces.json` (recipes), `removed\uklid_20261112\work\` (inputs of older recipes). Writes only into `app\parity\`.
Duration: ~15 min (own ~8 min, images ~4 min).

## 2. Content of `app\parity\korpus\`
| path | content | C# module |
|---|---|---|
| `korpus.json` | version, parts, frozen time, **input fingerprint** (`custom_src` path+size+mtime, game VPKs) | – |
| `manifest.json` | SHA-256 of all files (text files after normalization §3) | – |
| `log\samples\<log>.json` | `samples_from(lines, 0)` + `base_material` + `pick_map` | ConsoleLogParser |
| `log\step\<log>.json` | watcher simulation line by line, scenarios A (from start), B (first start halfway), C (truncate and regrow) | F7Watcher (log part) |
| `log\umele\*.log(.json)` | synthetic logs (patch, F6 + maps, data beyond 12 lines, numbers `.5`/`-0`, two samples) | ConsoleLogParser |
| `log\base_material.json` | all materials of 4 maps → `base_material` | |
| `bsp\<map>_faces.json` | `map_faces` (normal, dist, points, material) – d2_coast_07, d1_trainstation_01, d1_canals_01, d3_c17_01 | Bsp |
| `bsp\<map>_rays.json` | 40 rays/map (input `eye`, `ang` as double repr), `face_ray`, `cone`, `overlays_at`; overlay points (origin, ±15/17 units) | Bsp |
| `bsp\vzorky_f7.json` | ray and overlays for the real F7 samples | Bsp |
| `analyza\analyza.json` | `analyze`, `category`, `recipe` and `prompt_text` (normal_z None/0/0.71/1), reserve | Analysis, Template, Reserve |
| `analyza\ratio.json`, `category.json` | value grids | Analysis |
| `ukoly\povrchy\…` | result of `make_task` for 8 F7 samples, a repeat, 2 manual tasks | Tasks, PromptFile, TaskFile |
| `ukoly\udalosti.json` | inputs and `POVRCH:` lines of each call | IEventBus legacy texts |
| `ukoly\_vstup_screenshots\` | substitute screenshots (deterministic bytes, mtime = frozen time − 10 s) | |
| `obraz\vtf.json`, `obraz\vtf\*.vtf` | 38 VTFs (3 of each base format + samples): `vtf_info`, `mip_offsets`, `decode` (16/512/4096), `decode_alpha` | Imaging.Vtf |
| `obraz\png.json` | `write_png` and `read_png_any` (all `surfaces\*.png`) | Imaging.Png |
| `obraz\tile_prep.json`, `obraz\tile_prep\` | `auto_crop`, `prep`, `repeat` | Imaging.TilePrep |
| `own\<tex>\root\…` | own_surface: `custom_src\hd_aa_vlastni_povrchy\…` (VTF, VMT), `work\own_*\` (pbrtool intermediates), `out\own_surfaces.json` | OwnSurface, Pbr, Vmt |
| `own\<tex>\vystup.txt`, `own\prehled.json` | stdout, options, result, removed scale_fix records, upscale flag | |

## 3. Comparison rules (parity tests, `Category=Parity`)
- **Path normalization**: in text files (`.txt .json .vmt .log`) the absolute path of the corpus root (also in the JSON
  `\\` form) is replaced by `<KORPUS>`; the C# test generates into its own temp folder and normalizes the same way.
- **Byte for byte**: JSON, prompt.txt, VMT, VTF, printed output (after masking times `\d+ s`); `vtf/*.vtf` inputs are copies.
- **Pixels, not bytes**: PNGs from `write_png`/`write_rgba`/GDI+ – compare `rgb_sha256` (SHA-256 of the RGB rows
  concatenated) and size; reason: zlib 1.2 vs. zlib-ng deflate ([imaging.md](imaging.md) §5).
- **By metric**: `work\…\up2.png` (Upscayl) – SSIM ≥ 0.98 (F5). Steps after the upscale are tested with the corpus `up2.png` as input.
- **Set of lines**: lines appended to `phase4_keep.txt` (Python set order) – the corpus only keeps the count before the run.
- **Time**: the app under test gets a `TimeProvider` frozen at `2026-11-12 12:00:00` local time (`datum` values,
  `screen_120000.jpg`, `12. 11.` in the VMT).
- **Culture**: run all parity tests under `cs-CZ`, `de-AT`, `en-US` – identical results. Also with UI language en and cs
  (ADR-14) – oracle data must not depend on the UI language.

## 4. Stale corpus
The corpus reflects the state of the game and `custom_src` at creation time (`hra_*` analysis, recipes, overlays). A
parity test first computes the input fingerprint with the same algorithm as `otisk_vstupu()` and on a mismatch with
`korpus.json` the test is **skipped** with the message "corpus stale – regenerate" (it does not fail). Purely file-based
parts (log, synthetic logs, VTF copies) depend on custom_src only partially (bsp and analysis use FS winners) – the
whole fingerprint is checked.

## 5. F0 DoD – reproducibility
`make_corpus.py --overit` → `parity\overeni.json` `"lisi_se": []`. Verification result: PLAN §15 Status.
