# Parita – korpus a paritní testy

## 1. Generátor
`C:\addonlab\app\legacy\korpus\make_corpus.py` (Python orákulum, LibreOffice 3.8):
```
"C:\Program Files\LibreOffice\program\python.exe" app\legacy\korpus\make_corpus.py                 → app\parity\korpus\
… make_corpus.py --casti=log,bsp --out=<složka>                                                    → jen vybrané části
… make_corpus.py --casti=own --own=wood/woodfloor007a,overlays/gravelpath01a                      → jen vybrané recepty
… make_corpus.py --overit                                                                          → 2 běhy (parity\overeni_a, _b) + parity\overeni.json
```
**Nemění** sdílené nástroje ani `legacy\povrch.py` (rozhodnutí F0: místo parametru výstupního kořene v kódu orákula
obal s přesměrováním globálních cest – `povrch.UKOLY/SURF/SHOTS/STATE`, `own_surface.ROOT/DEST/MEMORY`,
`srclib.CUSTOM` jen během own, `srclib.preserve` vypnutý; čas zmrazený na 12. 11. 2026 12:00:00).
Čte: hru, `custom_src`, `measure\`, `surfaces\`, `out\rezerva`, `out\scale_fix.json`, `out\phase4_keep.txt`,
`out\own_surfaces.json` (recepty), `removed\uklid_20261112\work\` (vstupy starších receptů). Zapisuje jen do `app\parity\`.
Doba: ~15 min (z toho own ~8 min, obraz ~4 min).

## 2. Obsah `app\parity\korpus\`
| cesta | obsah | modul C# |
|---|---|---|
| `korpus.json` | verze, části, zmrazený čas, **otisk vstupů** (`custom_src` cesta+velikost+mtime, VPK hry) | – |
| `manifest.json` | SHA-256 všech souborů (textové po normalizaci §3) | – |
| `log\samples\<log>.json` | `samples_from(lines, 0)` + `base_material` + `pick_map` | ConsoleLogParser |
| `log\step\<log>.json` | simulace hlídače po řádcích, scénáře A (od začátku), B (první start v půlce), C (zkrácení a znovu) | F7Watcher (log část) |
| `log\umele\*.log(.json)` | umělé logy (patch, F6 + mapy, data za 12 řádky, čísla `.5`/`-0`, dva vzorky) | ConsoleLogParser |
| `log\base_material.json` | všechny materiály 4 map → `base_material` | |
| `bsp\<mapa>_faces.json` | `map_faces` (normála, dist, body, materiál) – d2_coast_07, d1_trainstation_01, d1_canals_01, d3_c17_01 | Bsp |
| `bsp\<mapa>_rays.json` | 40 paprsků/mapa (vstup `eye`, `ang` jako repr double), `face_ray`, `cone`, `overlays_at`; body překryvů (origin, ±15/17 j) | Bsp |
| `bsp\vzorky_f7.json` | paprsek a překryvy pro reálné vzorky F7 | Bsp |
| `analyza\analyza.json` | `analyze`, `category`, `recipe` a `prompt_text` (normal_z None/0/0.71/1), rezerva | Analysis, Template, Reserve |
| `analyza\ratio.json`, `category.json` | mřížky hodnot | Analysis |
| `ukoly\povrchy\…` | výsledek `make_task` pro 8 vzorků F7, opakování, 2 ruční úkoly | Tasks, PromptFile, TaskFile |
| `ukoly\udalosti.json` | vstupy a řádky `POVRCH:` každého volání | IEventBus texty |
| `ukoly\_vstup_screenshots\` | náhradní screenshoty (deterministické bajty, mtime = zmrazený čas − 10 s) | |
| `obraz\vtf.json`, `obraz\vtf\*.vtf` | 38 VTF (3 od každého formátu ze základu + vzorky): `vtf_info`, `mip_offsets`, `decode` (16/512/4096), `decode_alpha` | Imaging.Vtf |
| `obraz\png.json` | `write_png` a `read_png_any` (všechny `surfaces\*.png`) | Imaging.Png |
| `obraz\tile_prep*.json`, `obraz\tile_prep\` | `auto_crop`, `prep`, `repeat` | Imaging.TilePrep |
| `own\<tex>\root\…` | own_surface: `custom_src\hd_aa_vlastni_povrchy\…` (VTF, VMT), `work\own_*\` (mezivýsledky pbrtool), `out\own_surfaces.json` | OwnSurface, Pbr, Vmt |
| `own\<tex>\vystup.txt`, `own\prehled.json` | stdout, volby, výsledek, odebrané záznamy scale_fix, příznak upscale | |

## 3. Pravidla porovnání (paritní testy `Category=Parity`)
- **Normalizace cest**: v textových souborech (`.txt .json .vmt .log`) se absolutní cesta kořene korpusu (i ve tvaru
  JSON `\\`) nahradí `<KORPUS>`; C# test generuje do vlastní dočasné složky a normalizuje stejně.
- **Bajtově**: JSON, prompt.txt, VMT, VTF, výpisy (po masce časů `\d+ s`), `vtf/*.vtf` vstupy jsou kopie.
- **Pixely, ne bajty**: PNG z `write_png`/`write_rgba`/GDI+ – porovnat `rgb_sha256` (SHA-256 řádků RGB za sebou) a
  rozměr; důvod: deflate zlib 1.2 vs. zlib-ng ([imaging.md](imaging.md) §5).
- **Metrikou**: `work\…\up2.png` (Upscayl) – SSIM ≥ 0,98 (F5). Kroky za upscalem se testují s `up2.png` z korpusu jako vstupem.
- **Množina řádků**: připsané řádky `phase4_keep.txt` (pořadí set v Pythonu) – v korpusu se drží jen počet před během.
- **Čas**: aplikace v testu dostane `TimeProvider` zmrazený na `2026-11-12 12:00:00` místního času (data `datum`,
  `screen_120000.jpg`, `12. 11.` ve VMT).
- **Kultura**: celé paritní testy pustit pod `cs-CZ`, `de-AT`, `en-US` – výsledek stejný.

## 4. Zastaralý korpus
Korpus odráží stav hry a `custom_src` v okamžiku vzniku (rozbor `hra_*`, recepty, překryvy). Paritní test nejdřív spočte
otisk vstupů stejným algoritmem jako `otisk_vstupu()` a při neshodě s `korpus.json` test **přeskočí** s hláškou
„korpus zastaralý – vygenerovat znovu“ (ne selže). Čistě souborové části (log, bsp z VPK, obraz/vtf, umělé logy) na
custom_src nezávisí jen zčásti (bsp a analýza používají vítěze FS) – hlídá se celý otisk.

## 5. DoD F0 – reprodukovatelnost
`make_corpus.py --overit` → `parity\overeni.json` `"lisi_se": []`. Výsledek ověření: PLAN §15 Stav.
