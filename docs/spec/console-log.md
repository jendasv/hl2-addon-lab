# ConsoleLogParser – vzorky F7 z `console.log`

Modul `AddonLab.Core.Watch.ConsoleLogParser`. Zdroj: `povrch.py` `read_log`, `samples_from`, `base_material`,
`pick_map`, logová část `step` a `main`. Korpus: `app\parity\korpus\log\`.

## 1. Vstup
- `LOG = MOD\console.log` (hra `-console -condebug`). Čtení: celý soubor, `encoding="latin-1", errors="replace"`
  (latin-1 nikdy nechybuje), `splitlines()` – dělí i na `\r`, `\x0b`, `\x0c`, `\x1c–\x1e`, `\x85` ([pyformat.md](pyformat.md) §6).
  Chyba čtení (soubor neexistuje, zamčený) → prázdný seznam (stejné jako prázdný log).
- F7 bind (`custom_src\0_fixes\cfg\autoexec.cfg`, generuje make_fixes): `echo ##POVRCH##; getpos; mat_crosshair; jpeg`.

## 2. `samples_from(lines, start)` → seznam vzorků
Pro každý řádek i (od 0) v pořadí:
1. **Mapa** (u všech řádků, i před `start`): první z regexů, který sedí (`re.search`):
   `Loading game from //MOD/save/(\w+)\.HL1` · `^\s*map\s+(\w+)\s*$` · `^Map:\s*(\w+)`. Do `maps` přidat `group(1).lower()`.
2. Řádek se počítá jen když `i >= start` a obsahuje `##POVRCH##` **kdekoli** (i přilepené za jiný text – F6
   `ent_dump: no such entity##POVRCH##`).
3. Vzorek `ev = {"line": i, "maps": dict.fromkeys(reversed(maps))}` – unikátní mapy od **nejnovější** (stav k řádku i).
4. V řádcích `lines[i+1 : i+13]` (12 řádků, i přes další značku) se berou **první** výskyty (`re.search`):
   - `pos`: `setpos (-?[\d.]+) (-?[\d.]+) (-?[\d.]+)` → `float` ×3
   - `ang`: `setang (-?[\d.]+) (-?[\d.]+) (-?[\d.]+)` → `float` ×3
   - `material`: `hit material "([^"]+)"`
   - `shot`: `Wrote '?([^' ]+\.jpg)` nebo `screenshots[/\\](\S+\.jpg)` → `os.path.basename` (oddělovače `/` i `\`)
   Pořadí klíčů ve vzorku = pořadí, v jakém se našly (setang může být řádek před setpos).
   `float()` přijme `.5`, `-0`, `1.` ; regex nepřijme exponent ani `+`.
5. Platný vzorek = má `pos` i `material` (ang není povinný).

Pozn.: hodnoty z `[\d.]+` mohou být i nesmysl `1.2.3` → `float()` vyhodí `ValueError` a celý průchod `step` spadne
(chyceno jen v `main` smyčce → `POVRCH: CHYBA: …`). C#: stejné chování = vzorek se nezpracuje; zalogovat chybu
(odchylka v robustnosti je přípustná, výsledek pro platné logy stejný).

## 3. `base_material(mat)`
`re.match(r"maps/([^/]+)/(.+?)(_-?\d+_-?\d+_-?\d+)?$", mat.lower())` → `(group(2), group(1))`, jinak `(mat.lower(), None)`.
Patch cubemapy `maps/d2_coast_07/wood/woodfloor007a_790_5505_1577` → (`wood/woodfloor007a`, `d2_coast_07`).
Pozor: i `maps/x/y` bez sufixu → (`y`, `x`).

## 4. `pick_map(ev)`
1. mapa z `base_material(material)` (patch), jinak
2. první mapa z `ev["maps"]` (nejnovější první), jejíž BSP (`FS.winner` nebo `BASE.winner` z `maps/<m>.bsp`) obsahuje
   bajty `mat.encode("latin-1")` v `raw.lower()` (lowercase celého BSP – pomalé, v C# hledat case-insensitive v
   lumpu 43 **nestačí**, orákulum hledá v celém souboru → stejné), jinak
3. `maps[0]`, jinak `None`.

## 5. Hlídač – logová část `step(state)` (stav `povrch_state.json`)
```
lines = read_log()
if len(lines) < state.get("radek", 0): state["hotove"] = []          # log zkrácen/smazán
hotove = set(state.setdefault("hotove", []))
start = max(0, min(state.get("radek", 0), len(lines)) - 30)          # vždy znovu posledních 30 řádků
for ev in samples_from(lines, start):
    if ev["line"] in hotove: continue
    hotove.add(ev["line"]); try make_task(ev) except → "POVRCH: CHYBA vzorku <mat>: <repr>"
state["hotove"] = sorted(x for x in hotove if x >= len(lines) - 200)
state["radek"] = len(lines)
```
- **První start** (`main`, `watch`, když stav nemá `radek`): `radek = len(L0)`, `hotove` = řádky všech vzorků v L0 →
  staré vzorky se nezpracují.
- Vzorek se zpracuje, až má v logu `pos` i `material` – značka bez dat se zkouší znovu v dalších průchodech, dokud
  je v okně 30 řádků (data přijdou později – `hit material` po F6 apod.).
- **Pasti orákula (zachovat, korpus `log\step\*.json` scénáře A/B/C):**
  - po zkrácení logu se `hotove` vymaže; když log znovu doroste přes staré značky (scénář C: zkrácení na třetinu a
    znovu celý log), tytéž řádky se zpracují **podruhé**. Ve hře nenastává (zkrácení = nová hra, nový obsah).
  - `hotove` drží jen posledních 200 řádků – značka starší než 200 řádků, která by se znovu objevila v okně 30 řádků,
    nehrozí (okno 30 < 200).
  - čísla řádků jsou indexy `splitlines` (0-based).

## 6. Aplikace (F7Watcher) – rozdíly povolené
- Spouštění FSW + polling 2 s (PLAN §6.1); logika průchodu = `step` výše 1:1 (stejný stav, stejný soubor).
- Do `make_task` jde stejný `ev` (klíče `line`, `maps`, `pos`, `ang`, `material`, `shot`).
- Aplikace navíc detekuje běžící `povrch.py watch` a hlídač nespustí (PLAN §17).
