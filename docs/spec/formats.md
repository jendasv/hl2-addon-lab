# Data formats (compatible with today – ADR-6)

Encodings and newlines: [pyformat.md](pyformat.md) §1. This file covers content. Samples: `C:\addonlab\app\data\povrchy\`,
corpus `app\parity\korpus\ukoly\povrchy\`.

## 1. Task folder `app\data\povrchy\<folder>\`
`<folder>` = material under the crosshair after `base_material` (without `maps/<map>/` and the `_x_y_z` suffix), `/` → `_`
(`wood_woodfloor007a`, `nature_blendgrassgravel001b`). Other characters are not changed.
Layer `<stem>` = `re.sub(r"[^a-z0-9]+", "_", material.split("/")[-1])` (the material is already lowercase).

| file | created by | note |
|---|---|---|
| `prompt.txt` | make_task | [prompts.md](prompts.md) |
| `ukol_<stem>.json` | make_task, updated by step/process_image/deploy | §2 |
| `hl2_<stem>.png`, `hra_<stem>.png` | make_task | decoded VTF mip with width ≤ 1024 (`vtf2png.decode(raw, 1024)`), RGB 8-bit, `write_png` (filter 0, zlib 6) – [imaging.md](imaging.md) |
| `screen.jpg` | make_task | copy of the screenshot; overwritten only when a new layer was created or it does not exist yet |
| `screen_HHMMSS.jpg` | make_task | additional sample of an **existing** layer; time = `time.strftime("%H%M%S")` |
| `novy_<stem>.png` | process_image | decoded result VTF from `custom_src\hd_aa_vlastni_povrchy`, mip ≤ 1024 |
| `zpracovani_<stem>.log` | process_image | stdout+stderr of `own_surface.py`, overwritten on every processing run |

Task discovery (`tasks()`): all subfolders of `UKOLY` in `os.listdir` order (NTFS = alphabetical, but **not sorted in
code** – C# sorts ordinal case-insensitive to match NTFS), within each folder the files `sorted()` matching
`ukol(_.+)?\.json$` (i.e. including the old form `ukol.json`).

## 2. `ukol_<stem>.json`
UTF-8 without BOM, CRLF, `indent=1`, `ensure_ascii=False`, no trailing newline. Keys in this order (insertion order in make_task):

| key | type | content |
|---|---|---|
| `material` | str | layer = VMT/VTF being replaced (`overlays/gravelpath01a`, or the `$basetexture` of a blend material – then it is the name of a **texture**, not of the VMT, see [tasks.md](tasks.md) §2 step 5) |
| `mapa` | str/null | `pick_map` |
| `role` | str | `"povrch"`, `"PŘEKRYV (kreslí se přes podklad <mat0>)"`, `"textura <n> prolínacího <mat0>"` |
| `prolinaci` | str/null | `<mat0>` for a blend, otherwise `null` |
| `pos` | [float×3] | from `setpos` (always float, e.g. `1001.793518`); manual task `[0, 0, 0]` as **int** |
| `ang` | [float×3]/null | from `setang`; manual task `null` |
| `crosshair` | str | `<mat0>` (after `base_material`) |
| `paprsek` | [hit] | at most 4 unique materials of the centre ray, hit = `{"vzdalenost": float, "material": str, "normala": [float×3]}` |
| `okoli` | [hit] | see [tasks.md](tasks.md) |
| `rozbor` | dict | output of `analyze` ([analysis.md](analysis.md)) – keys in insertion order |
| `volby` | [str] | recipe for own_surface (`--crop=auto`, …) |
| `soubor` | str | `<stem>` |
| `datum` | str | `"%Y-%m-%d %H:%M"` |
| `stav` | str | §3 |
| `vzorky` | [ {`pos`,`ang`,`datum`} ] | `datum` = `"%Y-%m-%d %H:%M:%S"`; further samples are appended |
| `obrazek` | str | added by process_image (`woodfloor007a_01.png`) |
| (unknown) | * | Claude/the user may add anything – **preserve it** (JsonNode, order) |

The oracle always rewrites JSON as a whole (`json.dump` of the full dict after `json.load`) – key order is preserved,
new keys go to the end. C# `TaskFile` must produce byte-identical output (round-trip test: load → save without changes = same bytes).

## 3. State (`stav`)
Texts without diacritics (compatibility):
- `ceka na obrazek` (waiting for image)
- `CHYBA zpracovani (zpracovani_<stem>.log)` (processing error)
- `zdroj hotov, ceka na nasazeni` (source ready, waiting for deploy)
- `NASAZENO <dd. mm. HH:MM> (<deploy result>)` – result = last stdout line of the last step (`kontrola: hra vidi … lisi se 0`)
  or `CHYBA <step>: <last line>` (note: even a failed deploy is written as `NASAZENO … (CHYBA …)` – oracle trap, see [watcher.md](watcher.md)).

Transitions: [tasks.md](tasks.md) §3. The app adds queue states (`ceka na zavreni hry` etc.) only as **new values** of
the same key – it must keep understanding the old values. State values are data, not UI text: the UI shows a localized
label per value (ADR-14).

## 4. `app\data\povrch_state.json`
UTF-8, CRLF, `indent=1`, `ensure_ascii=True`, no trailing newline. Keys (in creation order):

| key | meaning |
|---|---|
| `radek` | number of console.log lines at the last pass |
| `hotove` | line numbers (0-based) with a marker that already went through make_task; only those ≥ `len(lines) - 200` are kept, sorted |
| `obrazky` | `"<file>|<int(mtime)>": "<material>"` – processed images (`%d` of a float mtime = truncation) |
| `hlaseno` | list of materials for which "nasadím po zavření hry" was already announced; removed after deploy |

## 5. `C:\addonlab\out\own_surfaces.json` (recipe memory)
UTF-8, CRLF, `indent=1`, `ensure_ascii=False`. `{ "<tex>": { <options in OPTS order…>, "src": "<relpath to C:\addonlab, />", "date": "YYYY-MM-DD" } }`.
Options are strings (`"grid": "648,1352/712,1372"`); key order inside a record = `OPTS` order, not command-line order.
A new record for the same material replaces the old one **at the same position** in the dict (Python keeps key position).
Unknown keys of old records (`dlazdice`, `stin`, `blur`, `alfa` from `own_alpha`) are lost on a new write (only `OPTS`
+ src + date are written) – oracle behaviour; C# does the same.

## 6. `C:\addonlab\out\scale_fix.json`
List of records (produced by `scale_fix_update.py`, outside the app). The app (own_surface port) only **removes**
records with `material == tex` and rewrites the whole file (`indent=1`, `ensure_ascii=True`, CRLF) – only when something
was removed. Reading keeps all keys and order (JsonNode).

## 7. `C:\addonlab\out\phase4_keep.txt`
Lines `materials/<…>.vtf`. own_surface **appends** the colour and normal paths if missing (the test `rel not in kt` is a
**substring of the whole text**, not a line match). Before appending it adds `\n` if the file does not end with `\n`.

## 8. VMT
latin-1, ASCII only in comments (a Czech character → `UnicodeEncodeError` in the oracle). Generation: [own-surface.md](own-surface.md) §4.

## 9. New app files (no Python model)
- `C:\addonlab\out\app_settings.json` – UTF-8 without BOM; paths, options (incl. UI language, ADR-14), API keys encrypted with DPAPI (base64). Schema in F1.
- `C:\addonlab\out\deploy.lock` – [deploy.md](deploy.md) §3.
- `C:\addonlab\out\app_cache\`, `app_logs\`, `app_models\` – derived data.
