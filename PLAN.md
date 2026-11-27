# PLAN – AddonLab Povrchy (desktop aplikace)

Založeno 12. 11. 2026, rozsah upřesněn týž den (jen povrchy). Pravidla pro práci: `C:\addonlab\app\CLAUDE.md`.
Popis dnešní (Python) featury, ze které aplikace vychází: `C:\addonlab\app\docs\surface-renewal.md`.
Zkušenosti: `C:\addonlab\lessons\` (Source, povrchy) a `C:\addonlab\app\lessons\app.md` (aplikace).
Historie předchozího projektu: `C:\addonlab\removed\koren_md_20261112\plan.md`.

**Stav – začni tady: §15.**

---

## 1. Cíl a rozsah

Jedna aplikace pro Windows 11 jako **nástroj pro snazší implementaci nově vygenerovaných povrchů** HL2 MMod.
Zbraně, modely a ostatní implementace zůstávají, jak jsou – řeší je Claude CLI s nástroji v `C:\addonlab\tools\`.

**Tok:**
1. Ve hře stiskneš F7 a vznikne úkol.
2. Prompt připraví aplikace, Claude ho upřesní.
3. Obrázek vygeneruje ChatGPT: dnes ručně, později přes API.
4. Aplikace obrázek převede na texturu.
5. Po zavření hry ji nasadí.
6. Výsledek otestuješ ve hře.

**V rozsahu (v1):**
- hlídač F7 a založení úkolu;
- analýza mapy a textury;
- prompty a jejich upřesnění přes Claude API;
- příjem obrázku a zpracování (port `own_surface`, `tile_prep` a pbrtool do aplikace);
- AI upscale bez Upscaylu;
- kandidáti z rezervy addonů;
- nasazení: aplikace **volá sdílenou Python pipeline** v `C:\addonlab\tools\` (check_all, mask_audit,
  make_fixes/scale_fix_update, vpk_build) – ADR-10;
- přehled úkolů, porovnání verzí;
- CLI na všechno.

**Mimo rozsah v1:**
- zbraně, modely, decaly, mapy, katalogy HD a import workshopu – **zůstávají v Claude CLI + `tools\`** (rozhodnutí 12. 11.);
- port pipeline nasazení a `make_fixes` (sdílené s ostatními workflow);
- hromadná modernizace PBR (`surf.py`);
- editace map.

**Hotovo, když:**
- celý tok povrchu jde provést v aplikaci (GUI i CLI) bez `legacy\povrch.py`, pbrtoolu a Upscaylu; Python zůstává
  jen jako sdílená pipeline nasazení;
- výsledek je bajtově stejný jako u orákula (nebo je rozdíl zdůvodněný v `docs/spec/`);
- stávající úkoly v `app\data\povrchy\` fungují bez migrace.

---

## 2. Výchozí stav (12. 11.)

| oblast | dnes | řádků |
|---|---|---|
| hlídač, úkoly, BSP paprsek, překryvy, rozbor, recept, prompt | `app\legacy\povrch.py` (přesunuto 12. 11.) | 760 |
| zpracování obrázku | `tools/own_surface.py` + `tile_prep.py` (sdílené; kopie v `app\legacy\vzor\`) | 358 + 99 |
| úpravy obrazu, normály, VTF | `tools/pbrtool/pbrtool.cs` (C#, příkazy own, self, planks, bake, vtf, setalpha, mask, normgloss, stats, fillblack, text) | 1 107 |
| AI upscale | Upscayl `ultrasharp-4x` (externí exe) | – |
| souborový systém hry, VPK, preserve, VTF info | `tools/srclib.py` | 547 |
| dekód VTF a PNG, alfa | `tools/vtf2png.py`, `ai_package.py` | 173 + 200 |
| kontroly a nasazení (sdílené, **zůstávají v Pythonu**) | `check_all.py`, `mask_audit.py`, `make_fixes.py`, `scale_fix_update.py`, `vpk_build.py`, `lint_vmt.py` | 126 + 91 + 860 + 153 + 282 + 75 |
| rezerva addonů | `rezerva.py`, `install_rezerva.py`, `samples.py` (hodnocení) | 121 + 113 + 585 |

Vzorové úkoly jsou v `C:\addonlab\app\data\povrchy\` (`nature_blendgrassgravel001b`, `wood_woodfloor007a`), stav hlídače
v `app\data\povrch_state.json`. Obrázky jsou ve sdíleném `C:\addonlab\surfaces\`, paměť voleb v `C:\addonlab\out\own_surfaces.json`.

---

## 3. Architektura a rozhodnutí (ADR)

Změna ADR = nový záznam s datem (starý se neruší, jen označí „nahrazeno ADR-n“).

| # | rozhodnutí | důvod |
|---|---|---|
| ADR-1 | **.NET 10 LTS, C#**, self-contained `win-x64` | pbrtool už je C#; jeden runtime |
| ADR-2 | GUI = **WPF + WebView2**, UI **Vue 3 + TS + Vite + Pinia + Naive UI** | bohaté UI (náhledy, slidery), web stack; WebView2 je ve Win 11 |
| ADR-3 | **Core bez UI**; GUI `AddonLab.exe` i CLI `al.exe` nad stejným `AddonLab.Host` | CLI = automatizace a ověřování bez GUI (i pro Claude) |
| ADR-4 | **Port 1:1 s paritními testy** proti Python orákulu, ne přepis „po svém“ | recepty jsou vyladěné na hře, každá odchylka = vizuální regrese |
| ADR-5 | Upscale přes **ONNX Runtime + DirectML** (model ESRGAN, stejná rodina jako `ultrasharp-4x`) | bez externího exe; GPU bez CUDA |
| ADR-6 | Datové formáty beze změny (`ukol_*.json`, `prompt.txt`, `povrch_state.json`, `own_surfaces.json`) | stávající úkoly bez migrace; souběh s Pythonem do cutoveru |
| ADR-7 | Jedna instance: **mutex + named pipe** (`AddonLab.Host`); CLI při běžícím GUI posílá příkazy do něj | hlídač nesmí běžet dvakrát (dvojí zpracování) |
| ADR-8 | API klíče (Anthropic, OpenAI) přes **DPAPI** (CurrentUser) v `out\app_settings.json` | ne v čitelném textu, ne v gitu |
| ADR-9 (12. 11.) | Aplikace má **vlastní git** v `C:\addonlab\app\` (v gitu `C:\addonlab` ignorováno). Vše, co patří jen k featuře povrchů, je v `app\` (CLAUDE, PLAN, docs, legacy hlídač, data úkolů). Git `C:\addonlab` zatím slouží ostatním workflow; uživatel ho chce nakonec opustit | uživatel: „vlastní git, současný git bude nakonec opuštěn“; „co bylo součástí featury pro nové textury, přesuneme do app“ |
| ~~ADR-10a (12. 11.)~~ | ~~Přepsat vše vč. celého `make_fixes`~~ – **nahrazeno ADR-10** | |
| ADR-10 (12. 11., upřesnění) | Aplikace jen pro povrchy. **Pipeline nasazení zůstává v Pythonu** (`tools\check_all`, `mask_audit`, `make_fixes`/`scale_fix_update`, `vpk_build`) a aplikace ji volá jako proces (Python z LibreOffice) | `0_fixes` generuje `make_fixes` vždy celé a sdílí ho s workflow zbraní/modelů v Claude CLI – druhý generátor by se s ním přetahoval; uživatel: „zbraně, modely a jiné implementace zatím nechány, jak jsou“ |
| ADR-12 (12. 11.) | **Dvě oddělené funkce místo jednoho hlídače**: (a) **hlídač F7** běží na pozadí aplikace a spouští/zastavuje se v ní (jen čte `console.log` a zakládá úkoly); (b) **instalace povrchu** (zpracování obrázku + nasazení) se spouští **tlačítkem**, ne automaticky po uložení obrázku do `surfaces\` | uživatel: hlídač F7 má být součástí aplikace, instalace povrchu „se bude dělat na spuštění tlačítkem“ |
| ADR-13 (12. 11.) | **Zámek nasazení `C:\addonlab\out\deploy.lock`** brání dalšímu nasazení, dokud jedno běží – platí pro aplikaci i pro Claude CLI (sdílený `vpk_build.py` zámek respektuje; úprava sdíleného nástroje schválena) | uživatel: „přidat zámek, který bude bránit dalšímu nasazení“ |
| ADR-14 (12. 11.) | **Vícejazyčné UI**: přepínání jazyka v aplikaci (Nastavení + lišta), **výchozí angličtina**, čeština vyvíjená souběžně od F1 (každý nový text hned v `en` i `cs`). UI: `vue-i18n` (`ui\src\locales\en.json`, `cs.json`) + locale Naive UI; .NET (CLI, chyby, notifikace): `.resx` (`Strings.resx` = en, `Strings.cs.resx`). Core vrací kódy chyb/událostí s parametry, text vzniká až na okraji (UI/CLI). Další jazyk = nový soubor bez změny kódu. **Nepřekládá se**: obsah promptů pro generátor (šablona zůstává česká, ladění receptů), datové formáty (`stav`, `role`, prompt.txt, VMT) a legacy řádky `POVRCH:` v `out\povrch_watch.log` (parita). Test: oba jazyky mají stejné klíče (vitest + xUnit), žádný natvrdo psaný text v komponentách (ESLint `@intlify/vue-i18n/no-raw-text`) | uživatel: „možnost přepínat do jiných jazyků, default angličtina, rovnou vývoj i s českou mutací“ |
| ADR-11 (12. 11.) | **AI upscale je součást aplikace** včetně správy modelu: aplikace sama nabídne stažení modelu (ESRGAN, ONNX) v Nastavení / při prvním použití, ukáže zdroj, licenci a velikost a stáhne až po potvrzení v UI | uživatel: „chci aby ta možnost byla součástí aplikace“ |
| ADR-15 (12. 11.) | **Upřesnění promptu přes Claude Code CLI** (`claude -p --json-schema`, předplatné), ne přes placené Claude API; spouští se **ručně** (tlačítko / `al prompt refine`), model v nastavení (`ai.claudeModel`, výchozí Opus) | uživatel: „chci používat Claude cli, nechci za to platit extra“; „Opus 5.5, ale do apky pak dáme možnost nastavení“ |
| ADR-16 (12. 11.) | **Model upscaleru 4x-UltraSharpV2** (DAT2, Kim2091, CC BY-NC-SA 4.0 – jen nekomerčně), ONNX fp32 opset 17; SHA-256 z OpenModelDB | volba uživatele; V2 vypadá jinak než dnešní Upscayl (V1) → SSIM proti Upscaylu jen informativní, rozhoduje test ve hře |
| ADR-17 (12. 11.) | **Univerzální vrstva AI CLI + konzole agenta v aplikaci**: rozhraní `IAgentProvider` (headless volání se strukturovaným výstupem + interaktivní relace), profil v nastavení `ai.agent` (`provider`, `executable`, `model`, `extraArgs`); **výchozí a zatím jediný poskytovatel Claude Code CLI**, další CLI (Codex, Gemini…) = nová třída. Konzole běží v pracovním prostoru `C:\addonlab\out\app_agent\` s generovanými `CLAUDE.md`/`AGENTS.md` (pravidla + příkazy `al`); v terminálu `al agent`, v GUI **spodní panel konzole jako v PhpStormu** – výchozí skrytý, otevře se kliknutím na lištu, výška nastavitelná tažením a pamatuje se (ConPTY + xterm.js, F7) | uživatel: „součástí aplikace i konzole, kde poběží činnost claude cli pro tuto aplikaci“; „mít to univerzálně a možnost nastavit i jinou ai consoli do budoucna, defaultně claude cli“ |
| ADR-18 (12. 11.) | **AI co nejméně – featury programujeme**: agent jen tam, kde je potřeba úsudek nad obrázkem/textem (upřesnění promptu, posouzení výsledku); vše opakovatelné je funkce aplikace s příkazem `al`. Agent v konzoli má instrukci používat `al` a chybějící funkci navrhnout jako featuru, ne ji obcházet skripty. Lokální AI modely (stažitelné) možná do budoucna – zatím odloženo (13. 11.) | uživatel: „aby co nejvíce aplikace pokrývala naše potřeby a využívala Claude CLI co nejméně, tj. že si featury naprogramujeme“ |
| ADR-19 (13. 11.) | **Dva upscalery na výběr**: `ultrasharp-v1` = UltraSharp V1 přes nainstalovaný Upscayl (`upscayl-bin`, stejné volání jako `own_surface.py` → pixelově stejný výsledek, rychlý; **výchozí**) a `ultrasharp-v2` = 4x-UltraSharpV2 přes ONNX (ostřejší detail, ~2,5 min na obrázek, víc zvýrazní „tkaný“ vzor z ChatGPT). Volba v nastavení `ai.upscalerModel` i u povrchu (`al surface build --upscaler`, v UI přepínač u vrstvy); cesta k Upscaylu `ai.upscayl` | uživatel po porovnání `parity\upscale_vzorek`: „onnx obrázky jsou někdy lepší než upscayl, ale někdy je to naopak, takže bych udělal možnost obou“ |
| ADR-20 (13. 11.) | **Poly Haven jako zdroj povrchu** (CC0, veřejné API bez klíče): v detailu vrstvy tlačítko „Vybrat z Poly Haven…“ otevře **dialog** (mřížka kandidátů podle druhu povrchu + hledání, skutečný rozměr, náhled 3×3 vedle HL2 ve stejném měřítku, otočení o 90°, Použít). Pořadí zdrojů: rezerva addonů → Poly Haven → generování. Nasazení v 1. kroku přes osvědčený `tools\surf.py` (řádek v `surfaces\recipes.txt` + `surf.py build <materiál>`), pak standardní pipeline pod zámkem; port do C# až později | uživatel 13. 11.: „nešlo by nějak implementovat polyhaven?“, volba „Dialog z detailu“ |

---

## 4. Projekty a mapování modulů

```
app\
  src\AddonLab.Core      – doména a logika (bez UI, bez síťování kromě rozhraní)
  src\AddonLab.Imaging   – převzatý pbrtool (+ tile_prep, vtf2png), VTF/PNG kodeky
  src\AddonLab.Ai        – ONNX upscaler, Claude klient, OpenAI klient
  src\AddonLab.Host      – DI, nastavení, zámek instance, pipe, IEventBus, Contract (zprávy UI↔host)
  src\AddonLab.App       – WPF okno + WebView2
  src\AddonLab.Cli       – al.exe (System.CommandLine)
  ui\                    – Vue aplikace
  tests\                 – xUnit (Unit, Parity), vitest
  docs\                  – ADR detaily, kontrakt
```

| Python | C# (Core / Imaging) | poznámka |
|---|---|---|
| `srclib.FileSystem`, `Source`, `winner`, `custom_addons`, `base_sources` | `Core.GameFs` | pořadí search paths, VPK čtení (`lessons/source-filesystem.md`) |
| `srclib.preserve`, journal | `Core.Preserve` | jediné místo, kde se přepisuje nebo přesouvá |
| `srclib.vtf_info`, `vtf2png.decode`, `write_png`, `read_png_any` | `Imaging.Vtf`, `Imaging.Png` | DXT1/5, mipy; PNG bez externí knihovny (parita) |
| `ai_package.decode_alpha` | `Imaging.Vtf.Alpha` | |
| `povrch.samples_from`, `read_log` | `Core.Watch.ConsoleLogParser` | značka přilepená za F6, 30 řádků zpět, latin-1 |
| `povrch.map_faces`, `face_ray`, `cone`, `overlays_at`, `lump` | `Core.Bsp` | lumpy 1,2,3,6,7,12,13,43,44,45,58 |
| `povrch.analyze`, `category`, `recipe`, `ratio` | `Core.Analysis` | |
| `povrch.prompt_text`, `SLOVA`, `KAT` | `Core.Prompts.Template` | texty v češtině, datově (JSON resource) |
| `povrch.make_task`, `tasks` | `Core.Tasks` | §7 |
| `povrch.step`, `process_image`, `deploy`, `main` | `Core.Watch.Watcher` | §6 |
| `own_surface.py` | `Core.Surface.OwnSurface` + `Imaging` | §8 |
| `tile_prep.py` (`auto_crop`, prolnutí, `repeat`) | `Imaging.TilePrep` | |
| `pbrtool.cs` | `Imaging.Pbr` | kód převzít, měnit jen namespace a API (bajtová parita) |
| `check_all.py`, `mask_audit.py`, `make_fixes.py` / `scale_fix_update.py`, `vpk_build.py` | `Core.Deploy.PythonPipeline` | **neportuje se** (ADR-10) – volání procesů v pevném pořadí, čtení výstupu („chybejici textury“, „lisi se 0“), zámek hry |
| úprava VMT a `out\scale_fix.json` v `own_surface` (vlastní VMT, odraz, měřítko) | `Core.Surface.Vmt` | port – je to část zpracování obrázku |
| `rezerva.py`, `install_rezerva.py`, `samples` (hodnocení) | `Core.Reserve` | v1 jen čtení `out\rezerva\*.json` + instalace; hodnocení addonu (add) až v2 |

---

## 5. Datové formáty (kompatibilní s dneškem)

Přesný popis je v `docs/surface-renewal.md` §5. Vzniká `docs/spec/formats.md` (F0).

| soubor | kódování | zápis |
|---|---|---|
| `app\data\povrchy\<mat>\prompt.txt` | UTF-8 s BOM, CRLF | po blocích (§7.3) |
| `app\data\povrchy\<mat>\ukol_<stem>.json` | UTF-8 bez BOM, `indent=1`, `ensure_ascii=False` | `JsonNode`, neznámé klíče a pořadí zachovat |
| `app\data\povrch_state.json` | UTF-8, `indent=1` | |
| `out\own_surfaces.json` | UTF-8, `indent=1`, `ensure_ascii=False` | |
| `out\scale_fix.json`, `mask_audit.json` | dle Pythonu | stav nasazení |
| VMT | latin-1, CRLF, jen ASCII v komentářích | |
| `out\app_settings.json` | UTF-8 | nové: cesty, klíče (DPAPI), volby |
| `out\app_cache\` | – | nové: odvozená data (náhledy, rozbory BSP) |

---

## 6. Hlídač F7, instalace povrchu a události

Dnešní `povrch.step` dělá obojí najednou (vzorky F7 i automatické zpracování obrázků). Aplikace to **rozděluje** (ADR-12):

### 6.1 Hlídač F7 (součást aplikace)
- `F7Watcher` (BackgroundService) jen **čte `console.log` a zakládá úkoly** (§7.1) – logika `samples_from` + `make_task`.
- **Spouští a zastavuje se v aplikaci** (přepínač na obrazovce Hlídač a v liště; volba „spustit hlídač při startu
  aplikace“). Stav (běží / zastaven / chyba) je vidět stále. CLI: `al watch start|stop|status`.
- Reaguje na `FileSystemWatcher` na `console.log` s pollingem á 2 s jako zálohou (FSW na logu, do kterého zapisuje hra,
  není spolehlivý – ověřit v F2); 30 řádků zpět a hotové značky podle řádků (`povrch_state.json`).
- Chyba jednoho vzorku hlídač neshodí. Nový úkol → notifikace (Windows toast) + zvýraznění v seznamu úkolů.

### 6.2 Instalace povrchu (tlačítkem)
- Obrázky v `surfaces\<stem>_NN.png` se **jen detekují** (FSW + sken při otevření) a u vrstvy se ukážou jako
  „nový obrázek – připraven k instalaci“ s náhledem. **Nic se nezpracuje samo.**
- Tlačítko **„Instalovat“** u vrstvy (a „Instalovat vybrané“ v seznamu) spustí:
  kontrolu obrázku (§9) → zpracování (§8) → náhled `novy_<stem>.png` → nasazení (§10) pod zámkem.
  Volitelně dvoukrokově: „Zpracovat“ (jen zdroj + náhled k porovnání) a pak „Nasadit“.
- Hra běží → zpracování proběhne, nasazení čeká ve frontě „čeká na zavření hry“ a po ukončení hry se spustí samo
  jen tehdy, když to uživatel u instalace potvrdil („nasadit po zavření hry“); jinak čeká na tlačítko „Nasadit“.
- CLI: `al install <stem> [--soubor=<png>] [--jen-zpracovat]`.

### 6.3 Společné
- Hra běží: sleduje se proces `hl2.exe` (WMI nebo polling á 5 s).
- `IEventBus` posílá typované události, které odpovídají řádkům `POVRCH:` (`docs/surface-renewal.md` §6.2):
  `TaskCreated`, `SampleAppended`, `OverlayFound`, `BlendFound`, `ReserveCandidates`, `ProcessingStarted`,
  `ProcessingFailed`, `WaitingForGameExit`, `Deployed`, `WatcherError`, `WatcherStarted`, `WatcherStopped`,
  `ImageDetected`, `DeployLocked`.
  UI je dostává přes WebView2 a CLI je vypisuje (`al watch` ve stejném textovém formátu jako dnes).

---

## 7. Úkoly a prompty

### 7.1 Založení úkolu
Logika `make_task` 1:1:
- jeden vzorek = jedna složka;
- vrstvy = překryvy + materiál pod zaměřovačem, nebo 2 textury prolínacího materiálu;
- existující vrstva dostane jen nový vzorek a `screen_HHMMSS.jpg`;
- nové vrstvy se do prompt.txt připojí jako „DALŠÍ VZOREK“.

### 7.2 `ukol_<stem>.json`
Model `TaskFile` nad `JsonNode`:
- typované přístupové metody pro známé klíče;
- neznámé klíče a pořadí se zachovají;
- stavový automat `stav` podle `docs/surface-renewal.md` §5.5. Texty stavů zůstávají česky bez diakritiky, kvůli kompatibilitě s Pythonem.

### 7.3 Zápis `prompt.txt` po blocích
`prompt.txt` je soubor pro člověka a Claude ho ručně upřesňuje, proto aplikace nikdy nepřepisuje celý soubor.
1. Parser rozdělí soubor na bloky:
   - hlavička;
   - `VRSTVA n` (PROMPT, Negativně, REZERVA, technické řádky);
   - `DALŠÍ VZOREK`;
   - patička.
   Každý blok má **hash obsahu**, uložený v `ukol_<stem>.json` jako `prompt_hash`.
2. Aplikace smí blok přepsat jen tehdy, když jeho aktuální hash = uložený hash, tedy když blok nikdo ručně neměnil.
   Jinak nový text nabídne v UI jako návrh (diff) a soubor nezmění.
3. Přidání bloku (nová vrstva nebo vzorek) je vždy jen připojení na konec.
4. Round-trip test: parse → serialize musí vrátit bajtově stejný soubor (BOM, CRLF) na všech vzorech.

### 7.4 Upřesnění promptu (Claude Code CLI, ADR-15/17)
- Vstup:
  - `screen.jpg`, `hl2_<stem>.png` a `hra_<stem>.png`;
  - kostra promptu ze šablony;
  - rozbor (struktura, bezešvost, role vrstvy);
  - zásady z `lessons/surfaces.md` (systémový prompt jako resource).
- Výstup: strukturovaně (JSON) `prompt`, `negativ` a `poznamka`. Zapíše se jako návrh, uživatel ho potvrdí.
  Po potvrzení se uloží do bloku a hlavička PROMPT dostane „(upřesněno Claudem …)“.
- Model se nastavuje (`ai.agent`); bez nainstalovaného CLI funkce chybí, ale aplikace běží dál.

---

## 8. Zpracování obrázku (port `own_surface`)

Kroky podle `docs/surface-renewal.md` §7. Volby receptu (`--crop`, `--normala`, `--relief`, `--meritko`, `--odraz`, `--alfa`,
`--prolnutx/y`, `--opakovat`, `--oblast`, `--sirka/--vyska`, `--grid`, `--liny`, …) jako typovaný `SurfaceOptions`.
Do CLI se dál serializují stejnými názvy, kvůli `own_surfaces.json`.
- Upscale: obrázek < cíl → `Ai` upscaler (Upscayl V1 nebo ONNX V2 DirectML; ONNX bez GPU na CPU, s varováním na dobu).
  **ADR-19:** výchozí V1 přes nainstalovaný Upscayl (pixelově shodný s dneškem), V2 přes ONNX na výběr u povrchu.
- Výstup do `custom_src\hd_aa_vlastni_povrchy\` přes `Preserve`. Náhled `novy_<stem>.png`, log `zpracovani_<stem>.log`.

---

## 9. Generování obrázku

- **v1: ručně v ChatGPT**, jako dnes.
  - UI nabídne „Kopírovat prompt“, „Otevřít hl2_*.png“ (přiložení) a drop zónu.
  - Přetažený nebo vložený obrázek uloží jako `surfaces\<stem>_NN.png` (další volné NN). Zpracuje se až tlačítkem „Instalovat“ (§6.2).
- **v2 (volitelně): OpenAI Images API** – prompt + `hl2_<stem>.png` jako reference, 1–4 varianty, výběr v UI.
  Cena a model v nastavení (ot. 5).
- Kontrola obrázku před zpracováním:
  - rozměr (≥ 1024, překryvy ≥ 2048);
  - poměr stran proti úkolu;
  - varování, je-li obrázek průhledný, nebo má-li u překryvu bílé nebo prázdné okraje.

---

## 10. Nasazení

- Pořadí je pevné: CheckAll před → MaskAudit → Fixes/ScaleFix → CheckAll po → VpkBuild → „lisi se 0“. Všechny kroky
  jsou Python skripty v `C:\addonlab\tools\` (ADR-10), aplikace je spouští a vyhodnocuje. Cesta k Pythonu v nastavení.
  Při chybě se pipeline zastaví a ukáže krok a log.
- Zámek: proces `hl2.exe` běží → nic se nenasazuje (stav „čeká na zavření hry“). Při nasazení se hra nesmí spustit,
  takže UI ukáže varování.
- Po nasazení se `console.log` archivuje do `measure\povrch_MMDD_HHMM.log` a smaže, jak to dělá dnes `deploy`.
- **Zámek nasazení** (ADR-13) – `C:\addonlab\out\deploy.lock`:
  - vytváří se atomicky (`CreateNew`) na **celou** pipeline (CheckAll před … VpkBuild), obsah JSON: `kdo` (app / cli /
    legacy), `pid`, `od` (čas), `material`, `token`;
  - drží-li zámek někdo jiný a jeho proces žije → nasazení se **odmítne** (UI: „nasazení běží: kdo, od kdy, co“,
    událost `DeployLocked`, instalace zůstane ve frontě); proces neexistuje → zámek je mrtvý, převezme se se zápisem
    do logu (starý obsah do `removed\` přes Preserve);
  - aplikace předává `token` kroků pipeline proměnnou prostředí `ADDONLAB_DEPLOY_TOKEN` – vlastní kroky tak zámek
    projdou, cizí ne;
  - sdílený `tools\vpk_build.py nasad` (a `legacy\povrch.py deploy`) zámek respektují: bez platného tokenu
    a s živým držitelem skončí hláškou „NASAZENI BEZI …“ a nic nezmění; když zámek neexistuje, vytvoří si vlastní
    na dobu svého běhu. Úprava sdíleného nástroje je schválená (12. 11.), ostatní workflow tím nic neztrácí;
  - zámek se uvolní i při chybě (finally); `al deploy unlock` jen po potvrzení a jen u mrtvého držitele.

---

## 11. UI (obrazovky)

1. **Úkoly**:
   - seznam složek a vrstev se stavem, mapou a náhledy hl2 / hra / nový;
   - filtry podle stavu a mapy;
   - hledání podle materiálu.
2. **Detail vrstvy**:
   - prompt a negativ (editor s diffem návrhu z §7.3, tlačítka „Upřesnit Claudem“ a „Kopírovat“);
   - obrázky k přiložení a drop zóna; obrázky `_NN` ve `surfaces\` s tlačítkem **„Instalovat“** (§6.2);
   - formulář receptu;
   - log zpracování;
   - `setpos` ke zkopírování;
   - kandidáti z rezervy.
3. **Porovnání**:
   - slider hl2 / hra / nový;
   - verze `_01`, `_02`… a návrat k předchozí (`removed\`);
   - náhled dlaždice 3×3 kvůli opakování.
4. **Hlídač a instalace**:
   - hlídač F7: start / stop, „spustit při startu aplikace“, stav (také stále v liště okna);
   - živý proud událostí;
   - indikátor hry a **indikátor zámku nasazení** (kdo nasazuje, od kdy);
   - nové obrázky připravené k instalaci s tlačítky „Instalovat“ / „Instalovat vybrané“;
   - fronta „čeká na zavření hry“ a tlačítko „Nasadit teď“.
5. **Nastavení**: cesty (hra, workshop, custom_src), API klíče, model Claude, GPU a upscaler, **jazyk UI (en výchozí / cs, ADR-14)** – přepnutí bez restartu; CLI bere jazyk z nastavení nebo `--lang=en|cs`.

---

## 12. CLI (`al.exe`)

Každá funkce GUI má příkaz. Výstup je textový a čitelný, `--json` dává strojový výstup.

```
al watch start|stop|status|--once        al task new <materiál> [--mapa=…]
al task list [--stav=…]                   al task show <složka|stem>
al prompt refine <stem>                   al prompt accept <stem>
al image add <png> <stem>                 al surface build <png> <materiál> [volby…] [--nasad]
al install <stem> [--soubor=…] [--jen-zpracovat]
al deploy [--dry]   al deploy unlock      al check pred|po
al reserve list <materiál>                al reserve install <wid> --material=…
al log parse <console.log>                al bsp ray <mapa> --pos=… --ang=…
```

---

## 13. Testy a parita

- **Korpus (F0)**: Python orákulum se spustí s parametrem výstupního kořene (jediná povolená změna Pythonu) nad:
  - vzory v `povrchy\` a obrázky v `surfaces\`;
  - logy v `measure\` (vzorky F7 i F6 s přilepenou značkou);
  - mapami d2_coast_07 a 2–3 dalšími.

  Výstupy (JSON, prompt.txt, PNG, VTF, VMT) se uloží do `C:\addonlab\app\parity\`, mimo git.
- **Paritní testy** (`Category=Parity`) porovnávají výstup C# s korpusem:
  - JSON a texty bajtově;
  - VTF a PNG bajtově (pbrtool port), u upscaleru metrikou.
- **Kultura**: testy běží i pod `cs-CZ` a `de-AT`.
- **Unit testy** pro parser logu, BSP, bloky prompt.txt, stavový automat a TaskFile (round-trip).
- **UI**: vitest pro store a kontrakt. E2E jen ruční kontrolní seznam (v1).
- **Ve hře**: každá fáze, která mění výstup, končí testem uživatele ve hře (pravidlo 12).

---

## 14. Nastavení, logy, bezpečnost

- `out\app_settings.json`: cesty, volby a klíče (DPAPI).
- Logy aplikace jsou v `out\app_logs\` (rotace 10 × 5 MB). Události hlídače se zapisují i do `out\povrch_watch.log`, ve stejném formátu jako dnes.
- Síťová volání jdou jen do Anthropic a OpenAI API. Neposílají osobní údaje, pouze obrázky povrchů a prompty.
- Stažení modelu upscaleru dělá aplikace sama až po potvrzení v UI (ADR-11): zdroj, licence, velikost, SHA-256
  kontrola, uložení do `out\app_models\`. Během vývoje stahování jiných nástrojů dál jen po dotazu (pravidlo 5).

---

## 15. Fáze a stav

Každá fáze má DoD (Definition of Done). Stav se zapisuje sem, nejnovější nahoře v sekci **Stav**.

| fáze | obsah | DoD |
|---|---|---|
| **F0 – specifikace a korpus** | `app\docs\spec\` (formáty, parser logu, BSP, recepty, prompt šablony, pipeline own_surface, rozhraní volání Python pipeline nasazení); parametr výstupního kořene v `legacy\povrch.py` (a pro korpus i v kopii own_surface); vygenerovaný korpus `app\parity\` | spec pokrývá všechny moduly z §4; korpus vznikne jedním příkazem a je reprodukovatelný (2× stejný výsledek) |
| **F1 – kostra řešení** | sln a projekty §4 v `app\src\` (git a adresáře založeny 12. 11.), DI, nastavení, Preserve, EventBus, `al --version`, WPF okno s WebView2 a prázdnou Vue appkou, `build.cmd`; **lokalizace (ADR-14)**: vue-i18n + resx en/cs, přepínač jazyka, test shody klíčů; analyzátory (Nullable, warnings as errors, `latest-recommended`) | `dotnet build` a `dotnet test` zelené; GUI se otevře v angličtině a přepne do češtiny; Preserve má testy |
| **F2 – hra a data** | GameFs (+ VPK), Vtf/Png dekód, ConsoleLogParser, Bsp (paprsek, kužel, překryvy), TaskFile, PromptFile (bloky, hash) | parita na korpusu: vzorky z logů, zásahy paprsku, překryvy, rozbory; round-trip prompt.txt bajtově |
| **F3 – úkoly a prompty** | Analysis, recipe, šablony promptu, make_task (složky, PNG, JSON, prompt.txt append), `al task …` | založení úkolu z korpusových vzorků = bajtově stejné soubory jako Python |
| **F4 – zpracování obrazu** | port pbrtool → Imaging, TilePrep, OwnSurface (bez upscale), `al surface build` | VTF, VMT a náhledy bajtově jako orákulum na všech obrázcích korpusu |
| **F5 – AI** | ONNX upscaler (DirectML) + **správce modelů v aplikaci** (nabídka stažení, licence, SHA-256), Claude upřesnění promptu (§7.4), (volitelně) OpenAI klient | upscale SSIM ≥ 0,98 vůči Upscaylu; model se stáhne a ověří z UI; upřesnění promptu na 3 vzorech schválí uživatel |
| **F6 – nasazení, hlídač F7, instalace** | PythonPipeline, **zámek nasazení** (+ úprava sdíleného `vpk_build.py` a `legacy\povrch.py`), F7Watcher se start/stop, instalace tlačítkem (§6.2), `al watch`, `al install`, `al deploy` | celý tok F7 → úkol → obrázek → „Instalovat“ → nasazeno; „lisi se 0“; dvě souběžná nasazení (app + CLI) → druhé odmítnuto; test ve hře |
| **F7 – UI** | obrazovky §11, kontrakt, notifikace, **spodní panel konzole agenta** (skrytý, rozbalení kliknutím, nastavitelná výška; ConPTY + xterm.js, ADR-17) | uživatel projde celý tok jen v GUI na novém povrchu; kontrolní seznam UI |
| **F8 – cutover** | `app\legacy\povrch.py` a `hlidac_povrchu.cmd` do `removed\`; F7 bind ukazuje na aplikaci; sdílené nástroje (own_surface, tile_prep, pbrtool) zůstávají pro ostatní workflow; self-contained publish | celý tok povrchu jen přes aplikaci; 1 týden provozu bez regrese |

### Stav
- **26. 11. 2026 – globální flash zpráva místo rámečků u akcí (přání uživatele)**: výsledek akce (hotovo / selhalo /
  pozor) se ukáže v jednom boxu pod horní lištou, nad všemi vrstvami včetně dialogů (`ui\src\components\FlashMessage.vue`,
  store `ui\src\stores\flash.ts`): max. 30 % šířky okna, jeden řádek s „…“ (celý text v tooltipu), barvy success /
  warning / error, vjede shora, 3 s, odjede nahoru (klik zavře dřív). Stav hostitele → barva: `Deployed/Processed/Applied`
  zelená, `WaitingForGame/GameRunning/Locked/Cancelled` oranžová, jinak červená. Každá zpráva jde i do Událostí (kód
  `UiResult`, obarvená podle úrovně). Při zobrazení zazní krátké cinknutí (`ui\src\host\sound.ts`, Web Audio, bez
  souboru; success dva stoupající tóny, warning dva stejné, error dva klesající, hlasitost `CHIME_VOLUME` 0,18). Převedeno: detail vrstvy, Instalovat z addonu, Poly Haven, Nasazený materiál, lišta
  čekajících nasazení, editor oblasti, upřesnění promptu, nastavení. Na místě zůstala stavová upozornění („Hra běží“,
  konflikty, chyba načtení nastavení/materiálů). Ověřeno: `build.cmd fast` OK (UI 76 testů, nový `flash.spec`).
  **Čeká na vyzkoušení uživatelem v GUI.**
- **26. 11. 2026 – „Instalovat z addonu“ místo sekce Kandidáti z rezervy (přání uživatele)**: sbalovací text REZERVA
  z detailu pryč (blok v prompt.txt zůstává). V kartě Instalované povrchy tlačítko **Instalovat z addonu (N)** →
  podokno `ui\src\components\AddonCandidatesDialog.vue` s dlaždicemi: náhled, addon (název + id), rozměr, shoda s HL2,
  verdikt (z rezervy přednostně), neúplný, **Instalovat** / štítek **Nasazeno**, **Porovnat** (stávající 2k dialog
  `CompareDialog.vue`: kandidát vs. **Teď nasazeno (ve hře)** – vždy v nabídce, skutečně načítaná textura dekódovaná
  hostitelem na 2048 px `nasazeno_<stem>_2k.png` (`AddonCandidates.CurrentPreview`) – a originál HL2).
  - Rozhodnutí uživatele: zdroj = **všechny addony workshopu + rezerva**; instalace do **`custom_src\hd_ws_<id>`**
    (vlastní složka na addon); na dlaždici **rozlišení + shoda s HL2**.
  - Core: `Reserve\WorkshopIndex.cs` (index workshopu v paměti, ~2 MB VPK adresářů), `Reserve\AddonCandidates.cs`
    (hodnocení jako `rezerva.py`, úplnost, náhledy `kand_<id>_<stem>.png`), `SurfaceSwitch.InstallFromWorkshopAsync`
    (konec sdílí s `ReinstallAddonAsync`). RPC `addons.candidates / preview2k / install`, CLI `al addons`. Spec
    `docs\spec\reserve.md` §3.
  - Ověřeno: `build.cmd fast` OK (862 testů, 0 selhání; nové `AddonCandidatesTests` 4, vitest `addonCandidates.spec`
    4); `al addons candidates` na skutečných úkolech (např. `brick/brickwall031a`: 3 kandidáti, 3621323671 správně
    „nasazeno“ v `hd_ab_rezerva_lepsi` podle shodné textury, ~1,6 s). **Instalace na skutečných datech zatím
    nevyzkoušena – čeká na uživatele v GUI (se zavřenou hrou), pak test ve hře.**
- **26. 11. 2026 – Porovnání ve 2k (přání uživatele)**: v kartě Porovnání tlačítko **Zvětšit (2k)** → podokno
  `ui\src\components\CompareDialog.vue` se stejnými režimy (posuvník – čáru jde tahat i myší po obrázku, vedle sebe,
  dlaždice 3×3) na ploše 2048 px (scroll) nebo „Přizpůsobit oknu“; volba zvětšení Vyhlazené / Pixely. Výběr a režim
  sdílí s kartou. Jen UI, náhledy se nezvětšují v datech (hl2_ 512, hra_/novy_ 1024 px). Ověřeno: `build.cmd fast` OK
  (UI 68 testů). **Čeká na vyzkoušení uživatelem v GUI.**
- **26. 11. 2026 – karta „Instalované povrchy“ v detailu vrstvy (přání uživatele)**: dřívější „Vygenerované obrázky“.
  Dlaždice (stejné jako dosud) pro zkopírované obrázky, Poly Haven a addony se stavem **Nasazeno / Archiv / Nenasazeno**
  a tlačítkem **Znovu instalovat** u archivu. Pořadí: Nasazeno, Archiv (nejnovější první), Nenasazeno.
  - Evidence v úkolu: klíč `nasazeni` (`Core\Tasks\DeployHistory.cs`). U starších úkolů se odvodí z `obrazek`, stavu,
    `polyhaven` a `polyhaven_predchozi`, migrace není potřeba.
  - Co je ve hře, se čte ze souborů v `custom_src` (`SurfaceSources.Current`), ne z klíčů úkolu.
  - Přepínání (`Core\Install\SurfaceSwitch.cs`):
    - Obrázek: před nasazením obrázku se stáhne vyhrávající Poly Haven / VMT addonu.
    - Poly Haven: `polyhaven.apply` s uloženými parametry.
    - Addon (`installed.reinstallAddon`, `al installed reinstall <mat> --addon <složka>`): soubory addonu zpět ze záloh,
      naše soubory přes Preserve do `removed\`, pipeline se `scale_fix_update`, kontrola vítěze.
    - Soubory addonu, které přepnutí přesune, se zapíší do evidence, takže addon jde vrátit.
  - Addon se do evidence zapíše až ve chvíli, kdy ho přepnutí odsouvá. Při pouhém zobrazení detailu se nic nezapisuje.
  - `al installed list <mat>`. Ověřeno: `build.cmd fast` OK (UI 67, .NET 807 + 51 přeskočeno). Výpis nad skutečnými
    daty: woodfloor007a = Poly Haven nasazeno, `_02` archiv; concretefloor027a a plasterwall029e = `hd_ab_rezerva_lepsi`
    nasazeno (ručně 23. 11.), Poly Haven / obrázek archiv.
  - **Čeká na test uživatele v GUI**: Znovu instalovat naostro (addon i Poly Haven) a pak test ve hře. Z testů se nic nenasazovalo.
- **20. 11. 2026 – okno „Nasazený materiál“ přestavěno + seznam „Materiály Poly Haven“ (dohoda s uživatelem: dřív
  jsem lesk nastavoval mimo aplikaci)**: vzor = podlahy woodfloor005a/008a v d2_coast_07 (síla odrazu ~0,03, pevná
  odrazová mapa). Okno má tři bloky: **Odrazy** (jedna volba Pevná uvnitř / Pevná venku / Z mapy – poslední jen když
  originál HL2 odráží, recept `env_local`), **Lesk** (Podle vzoru, lesk, rozsah masky, „Spáry matné (podle AO)“ =
  `gloss_ao_low/high` 0,75/0,90, odhad a nahoře změřená skutečnost z nasazené textury + stav), **Reliéf** (síla jen
  tam, kde působí; mapy s bump osvětlením originálu jen větou, seznam map jen pro mapy bez něj). Jemný lesk zrušen.
  Menu → „Materiály Poly Haven“: tabulka všech nasazených materiálů se změřenou silou a stavem (OK / slabé / silné /
  prázdná maska / odrazy z mapy / kov / matné), klik otevře okno i bez úkolu F7. CLI `al relief list`, `apply
  --reflect --ao`. Zastavit ověřeno uživatelem ve skutečné instalaci. Měření (`DeployedGlossReader`) sedí s Python
  přehledem `out\gloss_survey.txt`. **Čeká: dávky 2–3 (betonové podlahy, zdi a stropy) dělá uživatel v aplikaci.**
- **19. 11. 2026 – okno „Nasazený materiál“ (reliéf ve světle po mapách, přání uživatele)**: z dialogu Poly Haven
  tlačítkem „Nasazený materiál…“. Lesk, prostředí, rozsah masky lesku (automaticky podle drsnosti assetu, když by
  maska byla prázdná – cihly brick_wall_006: hladkost 0,14–0,28 vs. profil 0,3–0,9 → lesk nic nedělal), seznam map
  s materiálem s checkboxy (výchozí mapa vzorku), odhad času vrad. Varianta s reliéfem (stejně dlouhé jméno, 017a →
  017p) se vyrobí jednou z receptu originálu (surf.py: lesk a prostředí synchronně) a v dalších mapách se jen
  přejmenuje + vrad (~3 min). Sdílené nástroje (dohodnuto s uživatelem): `tools\relief.py` + `surfaces\relief.json`,
  `bsp_rename --map`, `bsp_bump --map` (voláno i z make_fixes), `surf.py` (varianty z relief.json, `bump=1`).
  Pilot d2_coast_07 (cihly komínu) převeden do relief.json. CLI `al relief info|apply`. **Čeká na test ve hře.**
- **19. 11. 2026 – F7 na našich přejmenovaných materiálech**: nové vzorky na palubě (10:14, 10:15) aplikace
  správně opravila na wood/woodfloor005n, ale úkol nevznikl (jen složka s hra_*.png a screen.jpg) – 005n je úprava
  mapy (`tools\bsp_rename.py` FACE_RULES) bez HL2 textury. TaskMaker teď u materiálu bez HL2 textury pošle stejný
  paprsek do původní mapy HL2 (stejná geometrie) a úkol založí pro původní materiál (005a; událost
  `RenamedMaterialResolved`). Test na datech hry (Slow). Neúplná složka `data\povrchy\wood_woodfloor005n` zůstala.
- **19. 11. 2026 – průběh instalace Poly Haven (přání uživatele)**: pod tlačítky dialogu řádek žlutooranžovým
  písmem „Krok: … – m:ss“ – aktuální krok pipeline s vlastním časem, mění se s každým krokem, po dokončení zmizí
  (flash zpráva zůstává). Událost `DeployStepStarted` (PythonPipeline.StepStarting), komponenta `StepProgress.vue`
  (znovupoužitelná – zatím jen v PolyHavenDialog; kandidát i pro Nainstalovat obrázku), texty `step.*` cs/en.
- **19. 11. 2026 – oprava snímání F7 (hlášení uživatele: dřevěná paluba d2_coast_07 se nedala nasnímat)**:
  `getpos` = oko (ne chodidla) → TaskMaker už nepřičítá +64 a hlavní povrch je první zásah paprsku, když
  mat_crosshair na paprsku není (událost `CrosshairCorrected`, cs/en). Orákulum a parita beze změny
  (`TaskMaker(..., oracle: true)` v paritním testu). Test na skutečné mapě 0_fixes (Slow). Paluba = wood/woodfloor005a
  a 005n, obě Poly Haven dark_wooden_planks (3. 11.); 4 vzorky z 19. 11. se omylem připsaly k úkolům
  nature_blendgrassgravel001b. Sdílený `tools\f6_lookup.py` má stejné +64 (nezměněno, sdílený nástroj).
- **19. 11. 2026 – CHYBA k prošetření: zámek nasazení zůstal po Poly Haven**: `polyhaven.apply` concretefloor027a
  (brushed_concrete) nasadil v 8:59 (lisi se 0, náhled zapsán), ale `out\deploy.lock` (app, pid 31364, od 8:54)
  zůstal, i když aplikace dál běžela a odpovídala; po jejím zavření stavová lišta „Mrtvý zámek nasazení“.
  `ApplyAsync` má `using var handle` → Dispose měl proběhnout; zbývá: Release nenašel token (Read 2× IOException →
  Dead) nebo operace neskončila. Zámek odložen `al deploy unlock --yes` (removed\prepsano\20261119\_app\out).
  Doplnit: log uvolnění zámku (token, výsledek) a test, že apply zámek uvolní.
- **19. 11. 2026 – generátory a další kroky (zjištění s uživatelem)**:
  - 029c a 029e vráceny na verze z ChatGPT (5. 11.), dnešní odloženy v `removed\prepsano\20261118`.
  - Gemini zdarma = 1K JPEG s méně jemným detailem, Plus = 2K (ověřil uživatel) – viz lessons/surfaces.md.
  - Problémy k řešení: (1) pevné rozvržení vyjde jen s přiloženým originálem → v UI povinný krok + kontrola polohy
    prvků proti originálu; (2) navázání na sousední textury (rodina `plasterwall029*`) – vzor stylu ze sourozence,
    společný popis materiálu, barva podle nasazeného sourozence; (3) doporučit generátor podle typu textury.
- **18. 11. 2026 – ověření plasterwall029c (dotaz uživatele)**: obrázek z generátoru zatím není; ve hře je starší verze
  a rozvržení sedí (okno 38–62 %, nadpraží 21 %). Rozbor ji ale vede jako „bezešvou“ (okno uprostřed, římsa a sokl
  přes celou šířku), takže prompt měl větu o oddáleném záběru. `PromptScale.FixedLayout` teď pozná pevné rozvržení
  i z popisu (okno, dveře, římsa, sokl…); nový návrh 029c = úprava přiloženého originálu, čeká na Použít návrh.
- **18. 11. 2026 – zpracování textur s pevným rozvržením (hlášení uživatele, plasterwall029e)**: dveře po zpracování
  větší, posunuté a oříznuté. Příčina: `--prolnutx=96` (z receptu pro textury bezešvé jen v jedné ose) uřízne 96 px
  a ořez na čtverec obrázek zvětší o 10 %. U `rozbor.bezesva = false` teď instalace volá OwnSurface s `keepLayout`
  → `Imaging.EdgeMatch` srovná okraje na místě (rozměr i rozvržení zůstanou); orákulum/parita beze změny
  (`keepLayout` false), CLI `al surface build --keep-layout`. Čeká: znovu nainstalovat `plasterwall029e_02.png`
  (zavřená hra) + test ve hře.
- **18. 11. 2026 – pevné rozvržení (přání uživatele, plasterwall029e)**: dveře ve zdi vyšly s nebem nahoře, schodem
  dole a jinak členěné. Textury, které nejsou bezešvé ve všech směrech (řádek vrstvy `bezešvá jen …`/`není bezešvá`),
  teď místo věty o měřítku dostanou `PromptTemplate.KeepLayoutNote` (úprava přiloženého originálu, přesně stejné tvary,
  nic nepřidávat); Claude dostane „POZOR – pevné rozvržení“ a píše prompt jako úpravu originálu. Nový návrh 029e čeká
  na Použít návrh + test v Gemini s přiloženým `hl2_plasterwall029e.png`.
- **18. 11. 2026 – ráz všech textur (rozhodnutí uživatele, woodwall043a)**: upřesněný prompt vyjmenoval barevné varianty
  prken a Gemini nakreslil pestrou designovou stěnu. Každý kopírovaný prompt teď končí úvodní větou „Ráz“
  (`PromptTemplate.MoodNote`): HL2 dvacet let po invazi, zanedbané, tlumené, spíš tmavší, styl a barvy originálu, nic
  dekorativního ani pestrého. Totéž pravidlo dostává Claude (žádné výčty barevných variant). Nový návrh woodwall043a
  (jednotný tón #574c40, špinavě krémové šupinky) čeká na Použít návrh + test v Gemini.
- **18. 11. 2026 – zpětná vazba uživatele**: concretefloor027a s novým promptem vypadá dobře (měřítko i bez šachovnice);
  obnova po smazání obrázku OK; hamburger menu OK. **Na později:** předělat na klasickou lištu menu jako Office /
  PhpStorm (Aplikace / Úpravy / Zobrazit …).
- **18. 11. 2026 – oprava úvodní věty promptu**: Gemini z „obrázek je jedna dlaždice … v mřížce“ a „mozaika 25–40
  ostrůvků“ nakreslil šachovnici obdélníků. `PromptScale.Note` a pokyny pro Clauda už slova dlaždice/mřížka/mozaika ani
  počty nepoužívají; střídání = plynulé nepravidelné prolínání bez rovných hran; negativ šachovnice/obdélníky/pravidelný
  vzor. Nový návrh concretefloor027a čeká na Použít návrh + test v Gemini.
- **18. 11. 2026 – události pro všechny akce (oprava + přání uživatele)**: po smazání obrázku křížkem zůstala lišta
  „Obrázky připravené k nasazení“ (obnovoval se jen detail, `install.list` až po restartu). Teď každá akce s obrázkem
  vysílá událost jádra (`SurfaceImageSaved` – vložení i výřez, `SurfaceImageRemoved`), zpráva `event` nese i parametry
  (`data`) a UI má registr posluchačů `ui/src/host/events.ts` (`onEvent(kód | '*', handler)`). Úkoly poslouchají `'*'`
  a obnoví seznam, detail i lištu instalace (300 ms po poslední události dávky). Nová reakce = jeden `onEvent`.
- **18. 11. 2026 – prompty: oddálený záběr a jednolitá plocha (přání uživatele)**: Gemini i s upřesněným promptem
  (3,25 m) kreslilo kamínky asi 2× větší a výrazné motivy (díra, prasklina, velké skvrny), které se při opakování
  poznají. Každý kopírovaný prompt teď začíná větou „Měřítko a opakování“ (`PromptScale.Note`, vždy, i u starých
  promptů; plocha z map, jinak odhad 3,25 m): oddálený záběr z 4–5 m, hodně materiálu, drobné prvky velmi malé
  a početné, střídání partií v mnoha malých ostrůvcích s nízkým kontrastem, žádný poznatelný motiv; pravidelné prvky
  (spáry, cihly) podle popisu. Totéž pravidlo dostává Claude při upřesnění. Nový návrh concretefloor027a (25–40 ostrůvků,
  zrna 0,1–0,2 %, bez velkých polí) čeká na Použít návrh + test v Gemini. Kdyby Gemini měřítko dál ignorovalo:
  oddálení hotového obrázku úpravou v Gemini, záloha `own_surface --opakovat=2`.
- **18. 11. 2026 – měřítko v promptu (přání uživatele, concretefloor027a)**: generátor kreslil výřez zblízka a hra ho roztáhla
  na celou dlaždici. Upřesnění Claudem teď dostane skutečnou plochu jednoho opakování textury z map (`out\near_area.json`,
  jednotky na šířku textury × 2,54 cm, jako u Poly Haven; concretefloor027a 3,25 m – Claude dřív odhadl 2,4 m) a pravidlo
  „celá plocha, záběr z odstupu, velikosti prvků z této plochy, negativ detailní záběr zblízka/makro“. Prompty bez uvedené
  plochy dostanou v UI na začátek větu o měřítku (`PromptScale.Note`). Nový návrh pro concretefloor027a (3,25 m, „z výšky
  asi 4 m“) čeká na Použít návrh + test v Gemini.
- **18. 11. 2026 – hlavička a menu (přání uživatele)**: název a podtitul jen v titulku okna vedle ikony; vlevo hamburger menu
  (animace tři čáry ↔ křížek) s položkami Nastavení / Zavřít nastavení a Ukončit AddonLab (zašedlé, když běží operace);
  jazyk jen v Nastavení; vpravo stavový tag hry (Hra zavřená/běží) před výběrem hry a Spustit. Testy UI 48, .NET 315.
  Návrhy dalších položek menu čekají na uživatele.
- **18. 11. 2026 – dlaždice obrázků**: stejně velké, náhled celý a vystředěný.
- **18. 11. 2026 – textury 2:1: prompt s variantou A a editor oblasti (přání uživatele) – implementováno, čeká na test v GUI**:
  - Gemini neumí poměr 2:1 → u vrstvy 2:1 začíná zobrazený i kopírovaný prompt odstavcem „obrázek 1:1, dvě varianty 2:1 nad
    sebou“ (`PromptTemplate.TwoToOneSquareNote`, `LayerDetail.generatorNote`). **Rozhodnutí: přídavek jen v UI** – prompt.txt,
    šablona a `legacy\povrch.py` beze změny (parita zůstává), platí i pro existující a Claudem upřesněné prompty;
  - vložený obrázek, který u vrstvy 2:1 není 2:1, se uloží jako zdroj `surfaces\<stem>_zdroj_NN.png` (hlídač ani instalace
    ho nezpracují) a otevře se **editor oblasti**: rám 2:1, tažením posun, rohy mění velikost s pevným poměrem, Horní / Dolní
    polovina (dělicí čáru najde z profilu řádků), Největší, Potvrdit oblast (ořez na hostiteli `image.crop` → další
    `<stem>_NN.png`, editor zůstane otevřený), Zavřít; výřez se chová jako dosavadní obrázky. Editor i pravým tlačítkem na
    zdroji → Další nástroje → „Vybrat oblast 2:1…“;
  - předpoklad (věta uživatele byla useknutá): roh drží poměr 2:1; ověřeno testy (UI 46, .NET 315, build OK); položka
    v kontextovém menu WebView2 a celý tok v GUI čeká na test uživatele.
- **17. 11. 2026 – vzhled okna**: tmavý titulek okna (DWM podle tématu Windows), tmavé posuvníky, ikona lambda + baňka
  (`src\AddonLab.App\Assets\make_icon.ps1`).
- **13. 11. 2026 – F7 (UI) – rozpracováno**:
  - plán částí: F7a most hostitele (rpc, události, stav, obrázky) → F7b Úkoly + detail vrstvy → F7c Hlídač a instalace →
    F7d Porovnání → F7e Nastavení → F7f spodní panel konzole agenta (ConPTY + xterm.js);
  - **F7a hotovo**: kontrakt `rpc` / `rpc.result` (id, kódy chyb) / `event` / `status` (`docs/spec/ui-contract.md`), `UiHost`
    (směrovač bez WPF, testy), `UiMethods` (status.get, tasks.list, task.detail, watch.start/stop, install.list/run,
    deploy.pending; jedna instalace naráz v okně), `TaskQueries` (seznam, detail vrstvy, obrázky přes virtuální hosty
    `tasks.addonlab.local` / `surfaces.addonlab.local` s `?v=mtime`), okno: rpc mimo UI vlákno, stav každé 2 s, hlídač
    se zastaví při zavření; UI: `host/rpc.ts` (párování podle id, RpcError s kódem), store `host` (stav, proud událostí);
  - **F7b hotovo**: obrazovka Úkoly – vlevo seznam složek a vrstev (náhled, krátký štítek stavu, filtr stav/mapa/hledání,
    obnova po událostech jádra), vpravo detail vrstvy (setpos ke zkopírování, náhledy hl2/hra/nový/screen, prompt bez
    nadpisu do schránky, „ulož jako“ s další volnou cestou, vygenerované obrázky s tlačítky Nasadit / Jen zpracovat,
    rezerva, celý blok, log zpracování); ověřeno nad skutečnými úkoly (3 složky, 6 vrstev, detail trávy);
  - **vložení obrázku v detailu** (přání uživatele 13. 11.): Ctrl+V, přetažení souboru / obrázku, tlačítko „Vložit ze
    schránky“ → `image.save` uloží PNG jako další volné `surfaces\<stem>_NN.png` (jiný formát UI převede na PNG, nic
    nepřepíše, zápis přes `.part` + přejmenování); čtení schránky povoleno jen vlastnímu UI;
  - oprava 13. 11.: v detailu se točí jen kliknuté tlačítko kliknutého obrázku, obrázek úkolu má štítek stavu;
    nasazení „beze zmeny“ se ověří `vpk_build.py kontrola` (dřív falešná CHYBA – woodfloor007a opraven živým nasazením 11:53);
    `al install --image <jméno>` hledá holé jméno v `surfaces\`;
  - **F7c hotovo**: stavový řádek v hlavičce (hra běží/zavřená, zámek nasazení s držitelem a mrtvý zámek, běžící operace,
    přepínač hlídače F7 – zašedlý, když hlídač běží jinde: jiná aplikace / `al watch` / povrch.py), panel Události
    (proud událostí jádra, vymazat), nad seznamem úkolů přehled „připravené obrázky“ (klik = detail) a „čeká na
    nasazení“ s tlačítkem Nasadit čekající (`deploy.pending`); ověřeno nad skutečnými službami (status, install.list,
    watch.start → Running → watch.stop → None);
  - oprava 13. 11. (dotaz uživatele): Nasadit u obrázku, který úkol už má zpracovaný a čeká na nasazení (po „Jen zpracovat“),
    jen nasadí – žádné druhé zpracování ani check_all pred (platí i pro `al install`); tlačítko pak zní „Nasadit (už zpracováno)“;
  - **F7d hotovo**: karta Porovnání v detailu vrstvy – posuvník / vedle sebe mezi libovolnými dvěma obrázky (hl2, ve hře,
    nová textura, verze `_NN`; výchozí hl2 × nová), dlaždice 3×3 kvůli opakování; návrat ke starší verzi = Nasadit u ní
    (znovu zpracuje a nasadí – obnova z `removed\` není potřeba, výsledek je stejný);
  - detail vrstvy: **Upřesnit Claudem** / **Použít návrh** (`prompt.refine|proposal|apply`, jádro z F5), návrh se ukáže
    nad promptem, u použitého jen „už použitý“; ověřeno čtením návrhu cliffu (použit 08:29); naostro agent z GUI nespuštěn;
  - **F7e hotovo**: obrazovka Nastavení (tlačítko v hlavičce) – jazyk, cesty (varování „neexistuje“), upscaler (model z katalogu
    se stavem, Upscayl, GPU), agent (poskytovatel, exe, model, argumenty), API klíč OpenAI (jen zápis, DPAPI, nezobrazí se);
    uložení zachová neznámé klíče a jazyk; změny kromě jazyka platí po restartu (služby čtou nastavení při startu);
    ověřeno `settings.get` nad skutečným nastavením (525 ms, cesty existují, oba modely připravené);
  - **F7f hotovo**: spodní panel **Konzole agenta** – sbalená lišta, rozbalení kliknutím spustí agenta (Claude Code CLI
    v `out\app_agent`, stejně jako `al agent`) v pseudokonzoli Windows (ConPTY přes Win32 API, bez knihovny), výška
    tažením za horní okraj (pamatuje si ji), Spustit / Zastavit, po skončení Enter = znovu; zavření okna agenta ukončí;
    npm `@xterm/xterm` 5.5.0 + `@xterm/addon-fit` 0.10.0 (schváleno uživatelem 13. 11.); ověřeno: testy ConPTY (výstup
    s diakritikou, vstup, kód konce, 3× stabilní) a živý start Claude Code v2.1.323 / Opus 5.5 v pseudokonzoli → zastaven;
  - **spuštění hry z okna** (přání uživatele 13. 11.): v hlavičce menu „Hra ▾“ (HL2: MMod – Half-Life 2 s našimi addony,
    Epizoda 1, Epizoda 2 – složky `HL2MMod_HL2|EP1|EP2` vedle `paths.game`), tlačítko Spustit, vedle vybraná hra (pamatuje
    si ji); `steam.exe -applaunch 243730 -game <složka> -console -condebug`; odmítne, když hra běží nebo běží nasazení;
    ověřeno: nabídka a příkaz nad skutečnou instalací, hra z testu nespuštěna;
  - **prompt žádá vysokou kvalitu, aspoň 2K** (přání uživatele 13. 11.): věta „Vysoká kvalita a vysoké rozlišení – aspoň 2K
    (2048 px na kratší straně)…“, negativně + „nízké rozlišení, kompresní artefakty“, řádek Ulož jako „aspoň 2048 px“;
    změněno shodně v `legacy\povrch.py` (orákulum) i v `PromptTemplate`/`TaskMaker`; platí pro nově založené úkoly;
  - **detailnější prompty** (přání uživatele 13. 11.): instrukce Upřesnit Claudem přepsané – samostatný detailní popis
    původního povrchu (materiál, rozvržení v % a cm, barvy, opotřebení, struktura, 4–6 odstavců, 2K), funguje i bez
    přiloženého obrázku; ověřeno živě na metalwall026a (57 s, návrh s rozvržením plechu, barvami a detaily);
    volba Nastavení → Agent → „Upřesnit prompty po F7“ (výchozí vypnuto, rozhodnutí uživatele): po založení úkolu
    oknem Claude upřesní každou novou vrstvu a návrh zapíše (kontrola hashe), průběh v Událostech; jen okno, ne `al watch`;
    existující prompty doplněny o 2K (záloha `removed\app_prompty_2k_20261113_201052`);
  - **smazání vygenerovaného obrázku** (přání uživatele 13. 11.): ✕ při najetí myší na náhled, potvrzení, obrázek se
    přesune do `removed\` (pravidlo nic nemazat), ne během zpracování/nasazení; nasazená textura ve hře zůstává;
  - **F7g Poly Haven – implementováno 13. 11., čeká na test uživatele (nasazení z dialogu + hra)**: dialog z detailu
    (Vybrat z Poly Haven…), `al polyhaven search|apply`; ověřeno: katalog 869 textur (430 ms, cache `out\app_polyhaven`),
    kandidáti pro 7 vrstev odpovídají druhu (prkna/rezavý kov/skála/omítka/střecha/beton), prolínací vrstva odmítnuta,
    `surf.py prebuild` weathered_planks pro woodfloor007a 15 s (2K sada + VTF, bez nasazení); zjištěno: konflikty
    `hd_aa_vlastni_povrchy` u woodfloor007a a plasterwallpaper005a, cliffface001a dlaždice 19,5 m;
  - **Vrátit předchozí** (přání uživatele 13. 11.): Použít si do úkolu (`polyhaven_predchozi`) zapíše předchozí řádek
    receptu, vítěze VMT, přesunuté VMT (cesty záloh) a odebranou opravu měřítka; Vrátit je obnoví (předchozí asset
    Poly Haven znovu sestaví surf.py, jinak VMT z pbr_surfaces do removed), nasadí a ověří, že vyhrává předchozí vítěz;
    jedna úroveň zpět; test celého průběhu s podvrženou pipeline; v dialogu tlačítko s potvrzením, `al polyhaven revert`;
  - **Lesk** (13. 11., woodwall043a „nechutně lesklá“): výchozí lesk podle originálu HL2 (bez `$envmap` → matný,
    jinak tint profilu), recept vždy s `tint=`; v dialogu posuvník Lesk + Změnit jen lesk (`polyhaven.gloss`,
    `al polyhaven gloss <mat> <tint>`, ~1 min, textury z cache); woodwall043a nasazena s leskem 0 (ověřeno: VMT bez
    odrazů, lisi se 0) – čeká na test ve hře;
  - **Náhled nasazeného vzhledu** (13. 11.): po Použít `novy_<stem>.png` z nasazené textury opakované na ploše jedné
    dlaždice hry (stejné měřítko jako originál), v detailu hned vedle originálu se štítkem „Nasazeno – Poly Haven …“;
    „Teď ve hře“ přejmenováno na „Ve hře při vzorku (F7)“; `al polyhaven preview`; náhledy doplněny pro woodwall043a a woodfloor007a;
  - F7g plán (schváleno 13. 11.):
    1. katalog `api.polyhaven.com/assets?t=textures` + `/files/<id>` → cache `out\app_polyhaven\` (katalog 1 den, náhledy,
       1k barva pro náhled, 2k sada pro nasazení); rozměr = max(dimensions) (katalog má chyby, lessons/surfaces.md);
    2. kandidáti podle kategorie úkolu (dřevo, kov, beton, omítka, cihla, kámen, příroda) a podlaha/stěna, hledání podle
       jména a tagů; `al polyhaven search|show`; rpc `polyhaven.search|preview|apply`;
    3. dialog: mřížka náhledů, vpravo HL2 3×3 vedle Poly Haven 3×3 ve stejném měřítku (velikost dlaždice ve hře z rozboru
       vs. skutečný rozměr assetu), varování při malém assetu na velké ploše (mřížka) a při jiném směru prken (otočit 90°),
       volba venku/uvnitř (cubemapa), Použít;
    4. Použít: řádek v `C:\addonlab\surfaces\recipes.txt` (přepsat řádek materiálu, komentáře zachovat, profil podle
       kategorie) → pod zámkem nasazení `surf.py build <materiál>` → standardní pipeline → „lisi se 0“; stav úkolu a log;
    5. **past pořadí složek**: `hd_aa_vlastni_povrchy`, `hd_ab_rezerva_lepsi` aj. vyhrávají nad `pbr_surfaces` → před
       nasazením najít vítěze ve FS a se souhlasem v dialogu je přesunout do `removed\` (Preserve); návrat ke generovanému
       obrázku = Nasadit u obrázku (vlastní povrch zase vyhraje);
    6. ověřit předem: co přesně `surf.py build` dělá mimo `pbr_surfaces` (phase4_keep, kontroly) a zda je to v souladu
       s pořadím pipeline; jinak volat jen sestavení a kontroly nechat na pipeline aplikace;
    7. DoD: kandidáti pro 3 různé vrstvy, náhled ve stejném měřítku, nasazení jednoho materiálu z dialogu, test ve hře;
  - **zbývá k DoD F7**: uživatel projde celý tok jen v GUI na novém povrchu + kontrolní seznam UI;
- **13. 11. 2026 – F6 (nasazení, hlídač, instalace) – hotovo** (DoD: tok F7 → úkol → obrázek → `al install` → nasazeno 2× naostro – cliffface001a, dirtfloor006a; „lisi se 0“; souběh odmítnut; skála ověřena ve hře na screenshotu d2_coast_110003):
  - **zámek nasazení** (ADR-13): sdílený `C:\addonlab\tools\deploy_lock.py` + C# `Core.Deploy.DeployLock` nad stejným
    `out\deploy.lock`; `vpk_build.py nasad|zabal|vrat --ok` a `legacy\povrch.py deploy` pod zámkem (odmítnutí =
    `NASAZENI BEZI …`, kód 3, legacy úkoly nechá čekat); ověřeno testy C# ↔ Python (živý držitel, token, mrtvý zámek,
    recyklované PID);
  - **PythonPipeline + DeployService**: mask_audit → scale_fix_update|make_fixes → check_all po (nekompletní asset
    nasazovaného materiálu = stop) → vpk_build nasad --ok („lisi se 0“) → archiv console.log; hra se kontroluje před
    zámkem i před vpk_build; `al deploy [materiály] [--full-scale] [--dry]`, `al deploy unlock [--yes]`, `al check pred|po`;
  - **hlídač F7** (`F7Watcher` + `WatchContext`): logová část `step` 1:1 nad `app\data\povrch_state.json`, FSW + polling
    2 s, jedna instance (`out\app_watch.lock`), nespustí se při běžícím `povrch.py watch`, řádky `POVRCH:` do
    `out\povrch_watch.log`; `al watch [--once]`, `al watch status`; ověřeno na skutečném logu (kopie stavu);
  - **instalace tlačítkem** (`InstallService`): rozpoznání obrázků `surfaces\<stem>_NN.png` (starší 3 s, ne v `obrazky`),
    zámek → check_all pred → OwnSurface (upscaler dle volby) → `novy_<stem>.png` → stav → nasazení pod stejným zámkem;
    `obrazky` až po úspěchu; klíč `plne_meritko` v úkolu pro pozdější `al deploy --pending`; `al install <materiál>
    [--image] [--process-only] [--upscaler]`, `al install list`; ověřeno v izolované kopii (zpracování 111 s, náhled, stav);
  - **souběh ověřen naostro**: zámek drží jiný proces → `vpk_build.py nasad --ok` i `al deploy` odmítnuty (kód 3, nic nezměněno);
  - **NALEZENO: `make_fixes.py` padá od úklidu 12. 11.** (chybí `C:\addonlab\work\`, přesunuto do
    `removed\uklid_20261112\work`) → žádné nasazení s make_fixes teď neprojde (ani legacy hlídač). Zjištěno
    omylem ostrým `al deploy` při testu (0_fixes netknutý, zbytek `0_fixes_new` → `removed\pokus_nasazeni_20261113\`).
    **13. 11. vráceno** (uživatel: „ano vrať ji“): `C:\addonlab\work` zpět, záznam v
    `removed\uklid_20261112\vraceno.json`; ověřeno: všech 67 vygenerovaných zdrojů make_fixes + plot existuje;
  - **ostrý F7 13. 11.** (d2_coast_11, `nature/cliffface001a`): vzorek se nejdřív ztratil – `setpos` slepený se značkou
    na jednom řádku; opraveno v `legacy\povrch.py` i `ConsoleLogParser` (parita, test), stav vrácen a vzorek zpracován;
    automatický prompt zařadil skálu jako „hlína / štěrk“ → `al prompt refine` + `apply` (skalní stěna, tráva nahoře);
  - **první ostré nasazení 13. 11. (`al install nature/cliffface001a`) rozbilo hru**: VMT `blendrockdirt008d` s komentovaným
    blokem → make_fixes vložil měřítko před název shaderu → útesy bez textury. Opraveno ve sdílených
    `tools\make_fixes.py`, `scale_audit.py`, `scale_fix_update.py` (komentáře `//` se přeskakují), znovu nasazeno 2×,
    „lisi se 0“. Návrh: kontrola platnosti VMT (první token = shader) v pipeline – teď ji nic nehlídá;
  - **13. 11. dále**: druhý povrch `nature/dirtfloor006a` (tráva, přechod blendgrassgravel001a/b) nasazen přes `al install`;
    oprava F7 parseru, kontrola platnosti VMT v nasazení (lint_vmt „nezacina nazvem shaderu“ → stav `InvalidVmt`),
    bezešvost po směrech (`bezesva_smer`, recept `--prolnutx/y`, prompt) v legacy i aplikaci, korpus přegenerován, 242 testů;
    staré cesty `C:\addonlab\povrchy\` v prompt.txt přepsány (2 úkoly);
  - po instalaci se v prompt.txt vrstvy doplní „Poslední obrázek“ a „Ulož jako“ ukáže další volné číslo; sdílené nástroje commitnuty v gitu C:\addonlab (a86f001).
- **12.–13. 11. 2026 – F5 (AI) – hotovo**:
  - **správce modelů**: katalog (`models.json`: zdroj, licence, velikost, SHA-256 z OpenModelDB), úložiště
    `C:\addonlab\out\app_models\`, stažení až po potvrzení (`al model download --yes`), zrcadla, kontrola SHA-256, import
    ručně staženého souboru (`al model import <soubor>`); poškozený soubor jde přes Preserve;
  - **huggingface.co je z tohoto PC nedostupný** (TLS reset, `hf-mirror.com` přesměruje zpět) → model
    `4x-UltraSharpV2_fp32_op17.onnx` stáhnout v prohlížeči / jiné síti a `al model import`; do té doby se paritní test
    upscaleru (SSIM proti `up2.png` Upscaylu, 25 případů) přeskakuje;
  - **OnnxUpscaler** (ONNX Runtime 1.24 DirectML, záložně CPU; dlaždice 192 + 16 px kontext, 4× → průměr 2×2 = 2×),
    `Imaging.Ssim`; `al upscale`; `al surface build` bez `--up2` použije upscaler;
  - **upřesnění promptu přes Claude Code CLI** (ADR-15): `al prompt refine|show|apply <materiál>`; návrh
    `navrh_<stem>.json`, použití jen při nezměněném bloku (jinak konflikt, nic se nezapíše), `prompt_hash` se aktualizuje;
    **ostrá zkouška na 3 vrstvách** (woodfloor007a, dirtfloor006a, překryv gravelpath01a) v kopii
    `C:\addonlab\app\parity\cli_test\povrchy_refine\` – každé 30–40 s přes Opus, výsledky ve `vysledek.txt`;
    **čeká na schválení uživatelem** (DoD);
  - nastavení `ai` (upscalerModel, gpu, claudeCli, claudeModel); spec `docs\spec\ai.md`; OpenAI klient odložen (v2, ot. 5);
  - 260 testů (235 zelených, 25 přeskočeno = SSIM bez modelu), `build.cmd fast` OK.
  - **12. 11. – vrstva AI CLI (ADR-17, ADR-18)**: `IAgentProvider` + `ClaudeCodeProvider` (headless i interaktivní),
    `AgentPromptRefiner` (upřesnění je teď nezávislé na konkrétním CLI), nastavení `ai.agent`, pracovní prostor
    `C:\addonlab\out\app_agent\` (`CLAUDE.md` + `AGENTS.md` z šablony, přes Preserve jen při změně), `al agent [--prepare]`;
    ověřeno: prostor vytvořen, upřesnění přes novou vrstvu proběhlo (dirtfloor006a). GUI panel konzole → F7.
  - **13. 11. – model V2 naimportován ručně** (huggingface blokovaný); SSIM proti Upscaylu 0,72–0,83 (25 vzorků,
    `C:\addonlab\app\parity\upscale_vzorek\` – páry `_upscayl`/`_onnx` + `ssim.txt`); V2 ~2,5 min/obrázek na RTX 3070 Ti;
    uživatel: někdy lepší V2, někdy V1 → **ADR-19 oba upscalery** (V1 přes Upscayl výchozí, paritní test pixel po pixelu);
    DoD „SSIM ≥ 0,98“ nahrazen paritou V1 + vizuálním porovnáním V2. Návrhy promptu uživatel přijal („vyzkoušíme za chodu“),
    negativ zkrácen na ≤ 10 položek (ChatGPT nemá negativní pole). **F5 hotová.**
  **Další krok: F6** (nasazení, zámek, hlídač F7, instalace tlačítkem).
- **12. 11. 2026 – F4 (zpracování obrazu) – hotovo**:
  - **pbrtool převzat beze změny algoritmu**: `src\AddonLab.Imaging\Pbr\PbrToolLegacy.cs` generuje
    `legacy\korpus\port_pbrtool.py` z `C:\addonlab\tools\pbrtool\pbrtool.cs` (jen namespace, `Main` → `Execute`,
    zachytávaný `Console`; v hlavičce SHA-256 zdroje); `PbrTool.Run(args)` = stejný příkazový řádek jako exe, výpis vždy cs-CZ;
    **15 příkazů (own se všemi volbami, self, hladká, planks, bake, setalpha, vtf dxt1/dxt5/normal/maxw, neznámý)
    bajtově shodných s původním `pbrtool.exe`** (.NET Framework 4) – obavy z CRT a saturace `(int)` se nenaplnily;
  - `TilePrep` (prep, repeat, auto_crop vč. vypsaného řádku) a `OwnAlpha.Bilinear` – parita korpusu `obraz\tile_prep.json`;
  - `Core.Surface`: `SurfaceOptions` (OPTS, staré názvy, paměť), `OwnVmt` (větve A/B, latin-1), `OwnSurface` (port
    own_surface.py bez `--nasad`, `IUpscaler`, výsledek `FullScale` pro nasazení); **celý korpus `own\` – 31 receptů:
    VTF, VMT a `own_surfaces.json` bajtově, mezivýsledky (color, normal, rough, baked, planks, tile, repeat, rgba) po
    pixelech, výpis (`zpracovani_*.log`) shodný**; mutační kontrola test shodí;
  - CLI `al surface build <obrázek> <materiál> [--opt k=v]… [--up2 <png>]` (do F5 jen s hotovým 2× obrázkem);
    pracovní složka aplikace `C:\addonlab\out\app_cache\own\<název>\`; ověřeno v odděleném kořeni
    `C:\addonlab\app\parity\cli_test\lab\` (nastavení `app_settings_own.json`) = shodné s korpusem;
  - náhled `novy_<stem>.png` dělá `process_image` hlídače → F6 (dekodér VTF má pixelovou paritu z F2);
  - 225 testů zelených, `build.cmd fast` OK; paritní testy OwnSurface + pbrtool trvají ~7 min (plné rozlišení 2048).
- **12. 11. 2026 – F3 (úkoly a prompty) – hotovo**:
  - `Analysis`: `MaterialAnalyzer` (analyze – VMT klíče, rozměry, využitá oblast, bezešvost, struktura, alfa), `Recipe`
    (category, ratio, recipe), `PromptTemplate` (prompt_text; tabulky SLOVA/KAT jako resource `prompt_template.cs.json`
    generovaný z `povrch.py` skriptem `legacy\korpus\make_prompt_template.py`, test hlídá rozjetí), `ReserveIndex`;
    **parita celého `analyza.json` (65 materiálů × 4 normály), `ratio.json`, `category.json`** – tím splněn i bod
    „rozbory“ z DoD F2;
  - `TaskMaker` (make_task) + typované události (`OverlayFound`, `BlendFound`, `ReserveCandidates`, `LayerWithoutHl2Texture`,
    `SampleAppended`, `TaskCreated`, `TaskStemCollision`) a jejich legacy text `POVRCH:`; **celý korpus `ukoly\` shodný**
    (11 volání: 8 vzorků F7, opakovaný vzorek, 2 ruční úkoly – soubory bajtově, PNG po pixelech, řádky událostí);
  - odchylka (spec tasks.md §4): kolize stemu s jiným materiálem → vrstva se nezaloží (událost), cizí úkol zůstane;
    přepisy jdou přes Preserve, prompt.txt jen připojením;
  - CLI `al task list`, `al task create <material> [--map] [--format=text|legacy]`; texty událostí, stavů a verdiktů
    rezervy en/cs; nastavení `paths.tasks` (výchozí `C:\addonlab\app\data\povrchy`);
    ověřeno ručním úkolem do `C:\addonlab\app\parity\cli_test\` = shodné s korpusem;
  - **oprava `.gitignore`**: vzory `data/` a `parity/` ignorovaly i `tests\…\Data\` a `tests\…\Parity\` → paritní testy F2
    se do gitu dostaly až dodatečně (commit ff2d343);
  - 174 testů zelených, `build.cmd` OK.
- **12. 11. 2026 – F2 (hra a data) – hotovo**:
  - `Py`: `PyFormat` (repr, round, %f, %g – přesně přes BigInteger), `PyJson` (json.dumps nad JsonNode, int/float podle
    zdrojového tokenu), `PyText` (splitlines, zápis v textovém režimu); vektory z orákula `legacy\korpus\make_pyformat_vectors.py`;
  - `Imaging`: VTF hlavička, mip offsety, dekód DXT1/3/5 a nekomprimovaných formátů, alfa, PNG čtení/zápis – parita na 38 VTF a
    PNG ze `surfaces\`;
  - `GameFs`: VPK v1/v2, zdroje, pořadí search paths (`custom_src` + base), `decode_text`; otisk vstupů korpusu
    (`CorpusFingerprint`) – paritní testy čtoucí hru se přeskočí, když se `custom_src` nebo VPK hry od korpusu změnily;
  - `Watch`: `ConsoleLogParser` (samples_from, base_material, pick_map), `LogPass` (logová část `step`, scénáře A/B/C);
  - `Bsp`: plochy, paprsek, kužel, překryvy – **celé soubory korpusu textově shodné** (4 mapy + vzorky F7 ze všech logů);
  - `Tasks`: `TaskFile` (bajtový round-trip `ukol_*.json`, neznámé klíče, `prompt_hash`, stavy vč. odchylky
    `CHYBA nasazeni`), `PromptFile` (bloky, hashe, náhrada jen neupraveného bloku, připojení = výsledek orákula),
    `PreservingWriter` (přepis jen přes Preserve, beze změny obsahu se nezapisuje);
  - 164 testů zelených, `build.cmd` OK. Round-trip ověřen i na živých `app\data\povrchy` (vč. souboru ručně upraveného
    Claudem bez patičky).
  - **Posun z DoD**: parita „rozborů“ (`analyza\`) patří k modulu Analysis → F3 (je v obsahu F3); ověření FSW na
    `console.log` (§6.1) potřebuje běžící hru → F6.
- **12. 11. 2026 – F1 (kostra řešení) – hotovo**:
  - `AddonLab.slnx` + projekty §4 (`Core` net10.0, ostatní net10.0-windows), `Directory.Build.props` (Nullable,
    TreatWarningsAsErrors, `latest-recommended`, CA1305/1307/1309/1310/1311 jako chyby), `.editorconfig`, `global.json`
    (SDK 10.0.404, Microsoft Testing Platform);
  - Core: `Preserve` (port `srclib.preserve` + rozšíření `_app\`, kolize `.HHmmss_n`), `EventBus`; Host: nastavení
    `out\app_settings.json` (stará verze přes Preserve, klíče DPAPI, neznámé klíče se zachovají), `Text` + `Strings.resx`/`Strings.cs.resx`,
    kontrakt `HostMessage`, `SingleInstance` (mutex; pipe až F6);
  - CLI `al --version`, `al settings [language [en|cs]]`, `--lang`; GUI WPF + WebView2 (UI z `ui\` u exe, dev
    `ADDONLAB_UI_DEV_URL`); UI Vue 3 + vue-i18n en/cs s přepínačem;
  - `build.cmd` (npm ci, lint, typy, vitest, build UI, dotnet format, build Release, testy) – **BUILD OK**: 30 xUnit + 9 vitest zelených;
  - DoD ověřeno snímkem okna: GUI se otevře anglicky, po `al settings language cs` česky (přepínač ukazuje Čeština);
    přepnutí klikem v GUI ověří uživatel;
  - knihovny: FluentAssertions 8 je zdarma jen pro nekomerční použití (Xceed) – pro tento projekt OK; při změně
    licence projektu nahradit (Shouldly / AwesomeAssertions).
- **12. 11. 2026 – F0 (specifikace a korpus)**:
  - spec 14 souborů v `docs\spec\` (index `README.md`) – pokrývá všechny moduly §4 vč. pastí orákula a záměrných
    odchylek (každá označená „odchylka“ s důvodem);
  - generátor korpusu `legacy\korpus\make_corpus.py` → `app\parity\korpus\` (log, bsp 4 mapy, analýza 65 materiálů,
    make_task 11 volání, 38 VTF + PNG + tile_prep, own_surface 27 receptů). **Rozhodnutí:** místo parametru výstupního
    kořene v `povrch.py`/kopii own_surface je korpus obal s přesměrováním globálních cest a zmrazeným časem – orákulum
    ani sdílené nástroje se nemění (`parity.md` §1);
  - ověření reprodukovatelnosti **[ověřeno 12. 11.]**: `make_corpus.py --overit` – 2 běhy, 462 souborů, liší se 0
    (vč. `up2.png` z Upscaylu – na tomto PC deterministický); běh ~16 min; finální korpus = 1. běh → `app\parity\korpus\`;
  - spec a popis featury přeloženy do angličtiny (`docs\surface-renewal.md`, dřív `obnova_povrchu.md`); pravidlo jazyka v CLAUDE.md;
  - rozhodnuto: vícejazyčné UI, výchozí angličtina, čeština souběžně (ADR-14, ot. 6);
  - **odsouhlaseno uživatelem 12. 11.** (spec): PNG parita pixely místo bajtů (zlib vs. zlib-ng, `imaging.md` §5);
    odchylky `tasks.md` §3–4 (chybné nasazení = stav CHYBA, kolize stemu = nezaložit), `deploy.md` §1 (scale_fix_update
    podle `full_scale`), §2 bod 5 (STOP při chybějící textuře nasazovaného VMT), §3 (`pid_start` v zámku, smazání
    vlastního zámku), `watcher.md` §2 (obrázek do `obrazky` až po úspěchu).
  **F0 hotová. Další krok: F1** (kostra řešení).
- **12. 11. 2026** – projekt přepnut na aplikaci. Hotovo:
  - popis featury (`docs/surface-renewal.md`);
  - nový `CLAUDE.md`;
  - úklid kořene a `out\`, `work\`, `screenshots\` do `removed\`;
  - tento plán.

  Ze starého projektu: nasazené povrchy (cesta gravelpath01a/01b, metalwall066c, woodfloor007a,
  concretefloor026a) **čekají na test ve hře**. Úkol dirtfloor006a čeká na obrázek. Úkol plasterwall013c je v
  `removed\uklid_20261112\povrchy\`.
  Rozhodnuto: vlastní git aplikace (ADR-9), AI upscale se správou modelu v aplikaci (ADR-11).
  **Rozsah upřesněn (12. 11.)**: aplikace jen pro nové povrchy; zbraně, modely a ostatní zůstávají v Claude CLI;
  pipeline nasazení zůstává v Pythonu (ADR-10). Založen `C:\addonlab\app\` (vlastní git, struktura dle CLAUDE.md),
  přesunuty: CLAUDE.md, PLAN.md, docs, `povrch.py` + hlídač (`legacy\`, běží odtud), úkoly a stav (`data\`).
  Doplněno: hlídač F7 jako součást aplikace (start/stop), instalace povrchu tlačítkem (ADR-12), zámek nasazení
  `out\deploy.lock` pro aplikaci i Claude CLI (ADR-13).
  **Další krok: F0.**

---

## 16. Otevřené otázky (rozhoduje uživatel)

1. ~~Umístění repozitáře~~ → **rozhodnuto 12. 11.: vlastní git** (`C:\addonlab\app\`), dnešní git se po F8 opouští (ADR-9).
2. ~~make_fixes~~ → rozhodnuto 12. 11. „přepsat vše“, týž den **upřesněno: aplikace jen pro povrchy, pipeline nasazení
   zůstává v Pythonu** (ADR-10).
3. ~~Model upscaleru~~ → **rozhodnuto 12. 11.: 4x-UltraSharpV2** (ADR-16), správa modelu v aplikaci (ADR-11).
4. ~~Claude API~~ → **rozhodnuto 12. 11.: Claude Code CLI místo API, ručně, model nastavitelný (výchozí Opus)** (ADR-15).
5. **OpenAI Images API** v2: ano/ne, rozpočet, kolik variant na vrstvu.
6. ~~Jazyk UI~~ → **rozhodnuto 12. 11.: přepínatelné jazyky, výchozí angličtina, čeština souběžně** (ADR-14).
7. **Mazání odvozené cache** (`out\app_cache\`, náhledy): smí aplikace cache mazat (výjimka z „nic nemazat“), nebo
   i ji přesouvat do `removed\`? Návrh: cache mazat smí, protože ji jde kdykoli vygenerovat znovu.
8. **Hodnocení nových addonů do rezervy** (`rezerva.py add`) – v2, nebo už v1?
9. **Distribuce**: jen pro tebe (složka s exe), nebo instalátor (MSIX) pro sdílení?
10. ~~Nástroje mimo nasazení~~ → **rozhodnuto 12. 11.: zůstávají, jak jsou** (Claude CLI + `tools\`).
11. ~~Zámek nasazení~~ → **rozhodnuto 12. 11.: zámek, který brání dalšímu nasazení** (ADR-13, §10).

---

## 17. Rizika

| riziko | dopad | opatření |
|---|---|---|
| bajtová parita pbrtoolu po portu (float, SIMD, pořadí operací) | jiné textury | kód převzít beze změn, testy na korpusu, stejné `MathF`/`Math` volání |
| upscaler ≠ Upscayl | jiný vzhled zvětšených textur | metrika + test ve hře; Upscayl jako volitelný fallback do F8 |
| FileSystemWatcher na console.log | zmeškané vzorky | polling jako záloha, 30 řádků zpět, hotové značky podle řádků |
| souběh Python hlídače a aplikace | dvojí zpracování | do F8 nespouštět oba; aplikace detekuje běžící `povrch.py watch` a hlídač F7 nespustí; legacy hlídač zpracovává obrázky automaticky – po spuštění aplikace ho vypnout |
| zapomenutý / mrtvý zámek nasazení | nic nejde nasadit | kontrola živého PID, převzetí mrtvého zámku, `al deploy unlock` |
| ruční úpravy prompt.txt | ztráta práce | bloky s hashem (§7.3), nikdy celý přepis |
| WebView2 chybí / jiná verze | GUI nejde | kontrola při startu, CLI funguje vždy |
| sdílená Python pipeline se změní (úprava pro zbraně/modely) | aplikace přestane správně číst výstup | aplikace čte jen stabilní řádky („chybejici textury“, „lisi se 0“, návratový kód); změny pipeline zapisovat do `C:\addonlab\lessons\tools-workflow.md` |
