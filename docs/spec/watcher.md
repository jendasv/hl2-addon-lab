# Watcher – hlídač F7, detekce obrázků, instalace, události

Moduly `AddonLab.Core.Watch.F7Watcher` (BackgroundService), `ImageDetector`, `InstallService`, `IEventBus`.
Zdroj: `povrch.py` `step`, `main`, `process_image`, `deploy`, `game_running`, `say`. Rozdělení podle ADR-12.

## 1. Orákulum – jeden průchod `step(state)` (á 2 s)
1. Log → vzorky → `make_task` ([console-log.md](console-log.md) §5).
2. **Obrázky**: pro každý úkol (`tasks()`), pro každý soubor v `sorted(os.listdir(SURF))` odpovídající
   `re.match(re.escape(soubor) + r"_\d+\.png$", f, re.I)`: klíč `"%s|%d" % (f, mtime)`; když klíč není v
   `state.obrazky` **a** soubor je starší než 3 s → zapsat klíč (dřív než zpracování – chyba se neopakuje),
   `process_image`, při úspěchu přidat materiál do `pending`; uložit JSON úkolu.
   - Pozn.: `soubor` = stem; `gravelpath01a` sedí i na `gravelpath01a_01.png`, ale ne `gravelpath01ab_01.png` (match
     od začátku, `_\d+` hned za stemem). Stejný obrázek může patřit víc úkolům se stejným `soubor` (gravelpath01a/01b
     mají různé stemy – sdílený obrázek se musí uložit pod oba názvy, nebo ruční `own_surface`).
   - Přepsání `_01.png` (nový mtime) = nový klíč = nové zpracování.
3. Úkoly ve stavu `zdroj hotov, ceka na nasazeni` → do `pending` (bez duplicit).
4. `pending`: hra běží (`tasklist /FI "IMAGENAME eq hl2.exe"`, `"hl2.exe" in stdout.lower()`) → jednou ohlásit
   (`state.hlaseno != pending`) `hotovo ve zdroji: <…> – nasadim po zavreni hry`; jinak `deploy` a všem úkolům v
   pending stav `NASAZENO …`, událost `NASAZENO <…>: <výsledek>`, `hlaseno` pryč.
5. `povrch_state.json` přepsat.

`process_image(png, path, u)`: `check_all pred` → `own_surface.py <png> <material> <volby>` (cwd `C:\addonlab`,
capture text) → log do `zpracovani_<soubor>.log` → chyba: `stav = CHYBA zpracovani (<log>)`, událost `CHYBA <mat> – viz <log>`;
úspěch: dekód `custom_src\hd_aa_vlastni_povrchy\materials\<rozbor.basetex>.vtf` (mip ≤ 1024) → `novy_<soubor>.png`,
`stav = zdroj hotov, ceka na nasazeni`, `obrazek = <png name>`.
Pozn.: náhled se bere z `rozbor.basetex` (u prolínací vrstvy shodné s `material`).

## 2. Aplikace (ADR-12)
**F7Watcher** = jen krok 1 (+ stav `radek`/`hotove` ve stejném `povrch_state.json`; klíče `obrazky`/`hlaseno` zachovat
beze změny, aplikace je čte kvůli souběhu s legacy do F8). Start/stop z UI a `al watch start|stop|status`, volba
„spustit při startu aplikace“. Chyba vzorku → `WatcherError`, hlídač běží dál. Detekce běžícího `povrch.py watch`
(proces python s argumentem `povrch.py` a `watch`) → hlídač F7 se nespustí, UI ukáže proč.

**ImageDetector** = krok 2 bez zpracování: stejné párování názvu a podmínka „starší než 3 s“ (dopsaný soubor),
FSW na `C:\addonlab\surfaces\` + sken při otevření. Obrázek se označí u vrstvy jako „připraven k instalaci“ a
zapíše se do `obrazky` **až po úspěšném zpracování** (aplikace) – odchylka od orákula (to zapisuje před zpracováním),
protože se instaluje tlačítkem a chyba se má dát zopakovat.

**InstallService** (tlačítko „Instalovat“, `al install <stem> [--soubor=] [--jen-zpracovat]`): zámek nasazení →
check_all pred → OwnSurface (port) → náhled → hra neběží: zbytek pipeline ([deploy.md](deploy.md)); běží: stav
`ceka na zavreni hry` (fronta), nasadit po zavření jen při volbě „nasadit po zavření hry“.
Zpracování proběhne i s běžící hrou (mění jen `custom_src`), ale až po `check_all pred` – proto drží zámek už od
zpracování.

**Hra běží**: proces `hl2.exe` (WMI `Win32_Process` událost nebo polling á 5 s `Process.GetProcessesByName("hl2")`).

## 3. Události (`IEventBus`) ↔ řádky `POVRCH:`
Formát textu pro CLI/`out\povrch_watch.log` = přesně orákulum (`POVRCH: ` + text). Mapování:

| událost | text orákula |
|---|---|
| `WatcherStarted` | `hlidam <log> a <surfaces> (F7 ve hre)` |
| `OverlayFound` | `PREKRYV nad <mat0>: <p1>, <p2>` |
| `BlendFound` | `<mat0> je prolinaci (WorldVertexTransition): ukoly pro <a> + <b>` |
| `ReserveCandidates` | `REZERVA <mat>: <id> <verdict> <%.2f>, …` |
| `TaskCreated` | `UKOL <mat0> (mapa <mp>, vrstvy: <…>) -> <prompt.txt>` |
| `SampleAppended` | `DALSI VZOREK <mat> (stav: <stav>) -> <složka>` |
| `WatcherError` (vrstva) | `<mat>: bez HL2 textury (<chyba>) – rucne` |
| `WatcherError` (vzorek) | `CHYBA vzorku <mat>: <repr výjimky>` |
| `ProcessingStarted` | `zpracovavam <png> -> <mat>` |
| `ProcessingFailed` | `CHYBA <mat> – viz <log>` |
| `WaitingForGameExit` | `hotovo ve zdroji: <mat, …> – nasadim po zavreni hry` |
| `Deployed` | `NASAZENO <mat, …>: <výsledek>` |
| `WatcherStopped`, `ImageDetected`, `DeployLocked` | nové (bez vzoru): `hlidac zastaven`, `novy obrazek <png> -> <mat>`, `NASAZENI BEZI: <kdo> od <od> (<mat>)` |

Pozn.: v textech je `–` (U+2013) – `out\povrch_watch.log` UTF-8.
