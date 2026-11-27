# CLAUDE.md – AddonLab Povrchy (all-in-one aplikace, C#/.NET)

Pravidla pro Claude CLI. Úplný plán: `PLAN.md`. Popis původní featury: `docs/surface-renewal.md`.
Specifikace portovaných modulů: `docs/spec/` (vzniká v F0).

**Uživatel komunikuje česky – VŽDY odpovídat česky** (opakovaně připomínal). V odpovědích psát **absolutní cesty**
(`C:\addonlab\povrchy\...`), ne relativní – uživatel na ně kliká.

## Co stavíme
Jednu aplikaci pro Windows 11 – GUI `AddonLab.exe` a CLI `al.exe` nad společným jádrem – **jen pro snazší
implementaci nově vygenerovaných povrchů** (F7 vzorek → prompt → obrázek z ChatGPT → textura → nasazení). Nahrazuje
hlídač `legacy\povrch.py` a zpracování obrázku (own_surface, tile_prep, pbrtool, Upscayl).

**Mimo aplikaci** (rozhodnutí 12. 11.): zbraně, modely, decaly, mapy a ostatní implementace dál řeší Claude CLI
s Python nástroji v `C:\addonlab\tools\` (pravidla v `C:\addonlab\CLAUDE.md`). Společný je zdroj `custom_src` a
pipeline nasazení – ta zůstává v Pythonu a aplikace ji volá (PLAN ADR-10). Kromě hry, WebView2 a webových služeb
(ChatGPT, Claude API, OpenAI API) tedy aplikace potřebuje i Python z LibreOffice a `C:\addonlab\tools\` pro nasazení.

**AI co nejméně (ADR-18):** co jde naprogramovat, je funkce aplikace s příkazem `al`. AI agent (výchozí Claude Code CLI,
univerzální vrstva `IAgentProvider`, ADR-17) jen pro úsudek nad obrázkem/textem. Konzole agenta běží v
`C:\addonlab\out\app_agent\` – instrukce generuje aplikace (`Ai\Agents\agent_workspace.md`); nová funkce = doplnit i tam.

## Stack (neměnit bez nového ADR v PLAN.md)
- .NET 10 (LTS), C#, self-contained publish `win-x64`
- `AddonLab.Core` (logika, bez UI), `AddonLab.Imaging` (převzatý pbrtool), `AddonLab.Ai` (ONNX DirectML, Claude, OpenAI),
  `AddonLab.Host` (DI, zámek, pipe), `AddonLab.App` (WPF + WebView2), `AddonLab.Cli` (System.CommandLine)
- UI: Vue 3 + TypeScript + Vite + Pinia + Naive UI v `ui/`, komunikace přes WebView2 `postMessage` (kontrakt v `AddonLab.Host/Contract`)
- Lokalizace (ADR-14): `vue-i18n` (`ui/src/locales/en.json` výchozí, `cs.json`), .NET `.resx` (`Strings.resx` = en, `Strings.cs.resx`).
  **Každý nový text v UI/CLI hned v obou jazycích** – žádný natvrdo psaný text v komponentách ani v CLI výpisech.
  Core vrací kódy + parametry, překládá okraj (UI/CLI). Nepřekládá se obsah promptů, datové formáty (`stav`, prompt.txt,
  VMT) ani legacy řádky `POVRCH:` (parita). **Anglicky**: kód, názvy (identifikátory, soubory, projekty), komentáře a technická dokumentace v `docs\`
  (spec, popis featury). **Česky**: PLAN.md, CLAUDE.md, lessons (pracovní dokumenty pro uživatele) a odpovědi uživateli.
  (Rozhodnutí uživatele 12. 11.)
- Testy: xUnit (+ FluentAssertions, Verify), paritní testy proti Python orákulu, vitest pro UI

## Tvrdá pravidla projektu
1. **Nic nemazat.** Každý přepis nebo přesun souboru přes `Preserve` do `C:\addonlab\removed\`. Výjimka jen pro
   odvozenou cache, pokud ji uživatel schválí (PLAN §16 ot. 7).
2. **Nasazovat jen se zavřenou hrou** (`hl2.exe` neběží) a jen kompletní asset (každá textura z VMT existuje).
3. Pořadí nasazení pevné: CheckAll před → MaskAudit → Fixes/ScaleFix → CheckAll po → VpkBuild → „lisi se 0“.
   Celá pipeline běží **pod zámkem** `C:\addonlab\out\deploy.lock` (PLAN ADR-13, §10) – drží-li ho jiný živý
   proces (app, Claude CLI), nasazení se odmítne.
   Hlídač F7 jen zakládá úkoly; zpracování a nasazení obrázku spouští uživatel tlačítkem (PLAN ADR-12).
4. Opravy cizích souborů jen přes `custom_src\0_fixes` (generuje `Fixes`, vždy přegeneruje vše).
5. Před změnou `gameinfo.txt`, stažením nástroje nebo modelu **se zeptat uživatele**.
6. Zápisy do `prompt.txt` a `ukol_*.json` nesmí ztratit ruční úpravy: JSON přes `JsonNode` se zachováním neznámých
   klíčů a pořadí; prompt.txt jen po blocích s kontrolou hashe (PLAN §7.3).
7. Kódování: `prompt.txt` UTF-8 s BOM + CRLF; `console.log` latin-1; VMT latin-1 (žádná čeština ani „–“).
8. Formáty dat zůstávají kompatibilní s dneškem – stávající úkoly musí fungovat bez migrace.
9. Dokud není cutover (F8), `legacy\povrch.py` se mění jen nutně (cesty, parametr výstupního kořene pro orákulum v F0).
   Sdílené nástroje v `C:\addonlab\tools\` (own_surface, tile_prep, pbrtool, check_all, make_fixes, vpk_build…) používají
   i jiné workflow – **neměnit je kvůli aplikaci** bez dohody; `legacy\vzor\` jsou jen kopie pro port.
10. **Nic neinstalovat přímo do herního `custom`.** Zdroj je `C:\addonlab\custom_src`, hra čte jen
    `custom\zz_volne` + `addonlab_vpk\pak_dir.vpk` (sestaví VpkBuild). Ve hře max. ~120 složek v `custom`, jinak padá.
11. **Vzorek povrchu → nejdřív addony**: hledat povrch v rezervě addonů (`out\rezerva\`); teprve když není nebo nevyhovuje,
    generovat (ChatGPT) / AI upscale. V aplikaci = počet kandidátů z addonů workshopu + rezervy vždy vidět u vrstvy
    (tlačítko **Instalovat z addonu (N)** v kartě Instalované povrchy, od 26. 11.).
12. **Po každé dávce test ve hře** (uživatel, `setpos` z úkolu) a vždy vycházet ze souboru, který hra opravdu načte
    (vítěz ve FS – addon může mít vlastní VMT/mapu), ne z originálu.
13. Výsledek ověřit, ne odhadnout (kontroly, „lisi se 0“, log hry). Zálohu `C:\addonlab\backup\` a
    `C:\My stuff\Hry\HL2\rebuild\Zaloha` jen číst.

## Parita s Pythonem – pasti při portu
- **Kultura:** všechna čísla a data `CultureInfo.InvariantCulture`. Testy pouštět i pod `cs-CZ` a `de-AT` (desetinná čárka).
- **Řetězce:** porovnávat a řadit `StringComparer.Ordinal` (Python řadí podle code pointů).
- **Zaokrouhlení:** Python `round` = `Math.Round(x, MidpointRounding.ToEven)` – zapisuj explicitně.
- **Dělení a modulo:** Python `//` je floor, `%` má znaménko dělitele; C# `/` a `%` truncují → `Math.Floor`, vlastní `Mod`.
- **Float → text:** Python `repr(1.0)` = `"1.0"`, C# `1.0.ToString("R")` = `"1"`; `str()` u float, `%g`, f-stringy
  → helper `PyFormat` s testy na hodnotách z korpusu.
- **JSON:** napodob přesně `json.dumps` (indent, separators, `ensure_ascii`) podle `docs/spec/` – jinak gitový diff ukáže šum.
- **int:** Python int je neomezený, C# přetéká – u offsetů BSP/VPK používej `long`, `checked` v parserech.
- **Pořadí dict:** Python zachovává pořadí vložení; v C# používej uspořádané struktury tam, kde pořadí jde do výstupu.
- **Soubory:** konce řádků a BOM nikdy nenechávat na výchozím chování `File.WriteAllText`.

## Pracovní postup
- Pracuj po fázích (PLAN §15). Na začátku fáze přečti její sekci, DoD a příslušné `docs/spec/*.md`.
- Port modulu = nejdřív paritní test (červený), pak implementace, pak zelený test. Bez korpusu z F0 neportuj.
- Kód převzatý z pbrtoolu měň jen nutně (namespace, API); chování musí zůstat bajtově stejné.
- Každá feature má i CLI příkaz (`al …`) – je to i tvůj nástroj na ověření bez GUI.
- Core neví o UI ani CLI; ven jen přes návratové hodnoty a `IEventBus`.
- Async všude s `CancellationToken`; žádné blokování UI vlákna WPF.
- Skripty s češtinou a zpětnými lomítky piš do souboru, ne přes bash heredoc.
- Příkazy: `build.cmd` (vše: lint, typy, testy, build; `build.cmd fast` bez npm ci a dotnet format), `dotnet build AddonLab.slnx`,
  `dotnet test --solution AddonLab.slnx` (MTP, viz `global.json`), filtr paritních testů `--filter-trait "Category=Parity"`,
  `npm --prefix ui run dev|build|test|lint`. `dotnet` je v `C:\Program Files\dotnet` (v bash doplnit do PATH).
- Po fázi aktualizuj stav v PLAN §15 a zapiš nové pasti do `C:\addonlab\app\lessons\app.md` (pravidla zápisu viz níže).
- Commity malé, česky, prefix fáze: `F3: PromptFile – round-trip bloků`.

## Kde co je
| cesta | obsah |
|---|---|
**Aplikace – `C:\addonlab\app\` (vlastní git, PLAN ADR-9):**

| cesta | obsah |
|---|---|
| `app\CLAUDE.md`, `app\PLAN.md` | pravidla a plán aplikace |
| `app\src\` | C# projekty (AddonLab.Core, .Imaging, .Ai, .Host, .App, .Cli) – vzniká v F1 |
| `app\ui\` | Vue aplikace – vzniká v F1 |
| `app\tests\` | xUnit, paritní testy, vitest |
| `app\docs\surface-renewal.md` | popis dnešní featury (vzor) |
| `app\docs\spec\` | specifikace portovaných modulů (F0) |
| `app\lessons\app.md` | pasti vývoje aplikace |
| `app\legacy\povrch.py`, `hlidac_povrchu.cmd` | **dnešní běžící hlídač** (do cutoveru F8), zároveň orákulum pro paritu |
| `app\legacy\vzor\` | kopie sdílených nástrojů (own_surface, tile_prep, pbrtool.cs) – vzor pro port; originály v `C:\addonlab\tools\` |
| `app\data\povrchy\` | úkoly (1 vzorek = 1 složka) – mimo git |
| `app\data\povrch_state.json` | stav hlídače – mimo git |
| `app\parity\` | korpus paritních testů – mimo git |

**Sdílené s ostatními workflow (mimo app, nepřesouvat):**

| cesta | obsah |
|---|---|
| `C:\addonlab\surfaces\` | obrázky z generátoru `<stem>_NN.png` (+ recepty `surf.py`) |
| `C:\addonlab\tools\` | Python nástroje – nasazení (check_all, mask_audit, make_fixes, scale_fix_update, vpk_build), own_surface, pbrtool, rezerva |
| `C:\addonlab\custom_src\` | zdroj addonů (`hd_aa_vlastni_povrchy`, `0_fixes`) |
| `C:\addonlab\out\` | stav nasazení (`scale_fix.json`, `mask_audit.json`, `own_surfaces.json`, `rezerva\`…) |
| `C:\addonlab\lessons\` | zkušenosti a pasti (tabulka níže) |
| `C:\addonlab\removed\` | vše přesunuté (vratné); `removed\koren_md_20261112\` = archiv starých reportů a `plan.md` |
| `C:\addonlab\measure\` | archivované `console.log` (vzorky logu pro testy parseru) |
| `C:\addonlab\backup\` | původní `custom` (jen číst) |

## Hra a prostředí
- Hra / mod: `C:\Program Files (x86)\Steam\steamapps\sourcemods\HL2MMod_HL2` (Source SDK 2013 SP). Hráč ji spouští
  s `-console -condebug` → konzole jde do `HL2MMod_HL2\console.log`. **Do hry nevidím** – jediný kanál ven je tento log
  (+ screenshoty v `HL2MMod_HL2\screenshots\`). Log před dalším testem archivovat do `measure\` a smazat jen když hra neběží.
- F7 ve hře = vzorek povrchu (`bind` v `custom_src\0_fixes\cfg\autoexec.cfg`, generuje make_fixes).
- Workshop HL2 (app 220): `C:\Program Files (x86)\Steam\steamapps\workshop\content\220` (zdroj rezervy).
- Python orákulum: `"C:\Program Files\LibreOffice\program\python.exe"` (3.8, jen stdlib) – na něm běží `tools\*.py`.
  Systémový Python 3.12 (`python`, `py`, s pip) je k dispozici pro pomocné skripty mimo orákulum.
- Skripty s češtinou a zpětnými lomítky psát do souboru (scratchpad), ne přes bash heredoc / `sed` (`\a` = znak 0x07).

## Lessons learned – čti podle úkolu
Zkušenosti z dosavadního projektu (Source engine, MMod, povrchy, nástroje) platí i pro aplikaci – port je musí zachovat.

| soubor | kdy číst |
|---|---|
| `C:\addonlab\lessons\README.md` | jak lessons psát a doplňovat |
| `C:\addonlab\lessons\surfaces.md` | **před čímkoli s povrchy** – recepty (lesk, reliéf, měřítko, překryvy, cubemapy), prompty, pasti |
| `C:\addonlab\lessons\source-filesystem.md` | search paths, pořadí `custom`, VPK, cache, konzole – port FileSystem/VpkBuild, parser logu |
| `C:\addonlab\lessons\tools-workflow.md` | jak fungují dnešní nástroje v `tools\` a jejich pasti – před portem modulu |
| `C:\addonlab\lessons\addon-pitfalls.md` | typické chyby workshop addonů – rezerva, kontroly VMT/MDL |
| `C:\addonlab\lessons\mmod-specifics.md` | co MMod dělá jinak než HL2 (cfg, manifesty) – autoexec, F7 bind |
| `C:\addonlab\lessons\performance.md` | načítání, textury, VPK – výkon nasazení a VTF |
| `C:\addonlab\app\lessons\app.md` | pasti vývoje aplikace (C#/.NET, WebView2, parita) – vzniká s aplikací |

Pravidla zápisu (`C:\addonlab\lessons\README.md`): jedno téma = jeden soubor (nový přidat do tabulky výše); poznatek krátce
**co platí → proč / jak se projeví → co s tím dělat**; označit **[ověřeno]** (se zdrojem: datum, log, test) nebo **[odhad]**;
zapisovat i slepé uličky. Stav projektu a rozhodnutí uživatele sem nepatří (→ `PLAN.md`).
**Na konci session**, kdy se zjistilo něco nového, to zapiš do příslušného souboru v lessons (aplikace → `app\lessons\app.md`, Source/povrchy → `C:\addonlab\lessons\`) a aktualizuj stav v `PLAN.md`.
