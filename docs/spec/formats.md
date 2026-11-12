# Datové formáty (kompatibilní s dneškem – ADR-6)

Kódování a konce řádků: [pyformat.md](pyformat.md) §1. Zde obsah. Vzory: `C:\addonlab\app\data\povrchy\`, korpus
`app\parity\korpus\ukoly\povrchy\`.

## 1. Složka úkolu `app\data\povrchy\<složka>\`
`<složka>` = materiál pod zaměřovačem po `base_material` (bez `maps/<mapa>/` a sufixu `_x_y_z`), `/` → `_`
(`wood_woodfloor007a`, `nature_blendgrassgravel001b`). Jiné znaky se nemění.
`<stem>` vrstvy = `re.sub(r"[^a-z0-9]+", "_", material.split("/")[-1])` (materiál je už lowercase).

| soubor | vzniká | poznámka |
|---|---|---|
| `prompt.txt` | make_task | [prompts.md](prompts.md) |
| `ukol_<stem>.json` | make_task, aktualizuje step/process_image/deploy | §2 |
| `hl2_<stem>.png`, `hra_<stem>.png` | make_task | dekód VTF mip s šířkou ≤ 1024 (`vtf2png.decode(raw, 1024)`), RGB 8 bit, `write_png` (filtr 0, zlib 6) – [imaging.md](imaging.md) |
| `screen.jpg` | make_task | kopie screenshotu; přepíše se jen když vznikla nová vrstva nebo ještě neexistuje |
| `screen_HHMMSS.jpg` | make_task | další vzorek **existující** vrstvy; čas = `time.strftime("%H%M%S")` |
| `novy_<stem>.png` | process_image | dekód výsledného VTF z `custom_src\hd_aa_vlastni_povrchy`, mip ≤ 1024 |
| `zpracovani_<stem>.log` | process_image | stdout+stderr `own_surface.py`, přepisuje se při každém zpracování |

Úkoly se hledají (`tasks()`): všechny podsložky `UKOLY` v pořadí `os.listdir` (NTFS = abecedně, ale **bez řazení
v kódu** – C# řadit ordinal-case-insensitive, aby odpovídalo NTFS), v každé soubory `sorted()` odpovídající
`ukol(_.+)?\.json$` (tj. i starý tvar `ukol.json`).

## 2. `ukol_<stem>.json`
UTF-8 bez BOM, CRLF, `indent=1`, `ensure_ascii=False`, bez koncového `\n`. Klíče v tomto pořadí (pořadí vložení v make_task):

| klíč | typ | obsah |
|---|---|---|
| `material` | str | vrstva = VMT/VTF, který se nahrazuje (`overlays/gravelpath01a`, nebo `$basetexture` prolínacího materiálu – pak to **není** jméno VMT, ale textury, viz [tasks.md](tasks.md) §Prolínání) |
| `mapa` | str/null | `pick_map` |
| `role` | str | `"povrch"`, `"PŘEKRYV (kreslí se přes podklad <mat0>)"`, `"textura <n> prolínacího <mat0>"` |
| `prolinaci` | str/null | `<mat0>` u prolínání, jinak `null` |
| `pos` | [float×3] | ze `setpos` (vždy float, např. `1001.793518`); u ručního úkolu `[0, 0, 0]` **int** |
| `ang` | [float×3]/null | ze `setang`; ruční úkol `null` |
| `crosshair` | str | `<mat0>` (po `base_material`) |
| `paprsek` | [hit] | max 4 unikátní materiály středového paprsku, hit = `{"vzdalenost": float, "material": str, "normala": [float×3]}` |
| `okoli` | [hit] | viz [tasks.md](tasks.md) |
| `rozbor` | dict | výstup `analyze` ([analysis.md](analysis.md)) – klíče v pořadí vložení |
| `volby` | [str] | recept pro own_surface (`--crop=auto`, …) |
| `soubor` | str | `<stem>` |
| `datum` | str | `"%Y-%m-%d %H:%M"` |
| `stav` | str | §3 |
| `vzorky` | [ {`pos`,`ang`,`datum`} ] | `datum` = `"%Y-%m-%d %H:%M:%S"`; další vzorky se připojují |
| `obrazek` | str | přidá process_image (`woodfloor007a_01.png`) |
| (neznámé) | * | Claude/uživatel může přidat cokoli – **zachovat** (JsonNode, pořadí) |

Přepisy JSON v orákulu jsou vždy celé (`json.dump` celého dict po `json.load`) – pořadí klíčů se tím zachová, nové
klíče jdou na konec. C# `TaskFile` musí dát bajtově stejný výsledek (round-trip test: load → save beze změny = stejné bajty).

## 3. Stav (`stav`)
Texty bez diakritiky (kompatibilita):
- `ceka na obrazek`
- `CHYBA zpracovani (zpracovani_<stem>.log)`
- `zdroj hotov, ceka na nasazeni`
- `NASAZENO <dd. mm. HH:MM> (<výsledek deploy>)` – výsledek = poslední řádek stdoutu posledního kroku (`kontrola: hra vidí … lisi se 0`)
  nebo `CHYBA <krok>: <poslední řádek>` (pozor: i při chybě nasazení se stav zapíše jako `NASAZENO … (CHYBA …)` – past orákula, viz [watcher.md](watcher.md)).

Přechody: [tasks.md](tasks.md) §Stavový automat. Aplikace přidává stavy fronty (`ceka na zavreni hry` apod.) jen jako
**nové hodnoty** stejného klíče – staré hodnoty musí dál rozumět.

## 4. `app\data\povrch_state.json`
UTF-8, CRLF, `indent=1`, `ensure_ascii=True`, bez koncového `\n`. Klíče (pořadí podle vzniku):

| klíč | význam |
|---|---|
| `radek` | počet řádků console.log při posledním průchodu |
| `hotove` | čísla řádků (0-based) se značkou, které už prošly make_task; drží se jen ≥ `len(lines) - 200`, seřazené |
| `obrazky` | `"<soubor>|<int(mtime)>": "<material>"` – zpracované obrázky (`%d` z float mtime = useknutí) |
| `hlaseno` | seznam materiálů, u kterých už bylo ohlášeno „nasadím po zavření hry“; po nasazení se odebere |

## 5. `C:\addonlab\out\own_surfaces.json` (paměť receptů)
UTF-8, CRLF, `indent=1`, `ensure_ascii=False`. `{ "<tex>": { <volby v pořadí OPTS>, "src": "<relpath k C:\addonlab, />", "date": "YYYY-MM-DD" } }`.
Volby jsou řetězce (`"grid": "648,1352/712,1372"`); pořadí klíčů v záznamu = pořadí `OPTS`, ne pořadí na příkazové řádce.
Nový záznam stejného materiálu nahradí starý **na stejném místě** v dict (Python zachová pozici klíče).
Neznámé klíče starých záznamů (`dlazdice`, `stin`, `blur`, `alfa` z `own_alpha`) se při novém zápisu ztratí (zapisuje se
jen `OPTS` + src + date) – chování orákula; C# stejně.

## 6. `C:\addonlab\out\scale_fix.json`
Seznam záznamů (vytváří `scale_fix_update.py`, mimo aplikaci). Aplikace (own_surface port) z něj jen **odebírá**
záznamy `material == tex` a přepíše celý soubor (`indent=1`, `ensure_ascii=True`, CRLF) – jen když se něco odebralo.
Při čtení drží všechny klíče a pořadí (JsonNode).

## 7. `C:\addonlab\out\phase4_keep.txt`
Řádky `materials/<…>.vtf`. own_surface **připíše** cestu barvy a normály, pokud v souboru chybí (test `rel not in kt`
je **podřetězec celého textu**, ne řádek). Před připsáním doplní `\n`, když soubor nekončí `\n`.

## 8. VMT
latin-1, jen ASCII v komentářích (český znak → `UnicodeEncodeError` v orákulu). Generování: [own-surface.md](own-surface.md) §VMT.

## 9. Nové soubory aplikace (bez Python vzoru)
- `C:\addonlab\out\app_settings.json` – UTF-8 bez BOM; cesty, volby, API klíče šifrované DPAPI (base64). Schéma v F1.
- `C:\addonlab\out\deploy.lock` – [deploy.md](deploy.md) §Zámek.
- `C:\addonlab\out\app_cache\`, `app_logs\`, `app_models\` – odvozená data.
