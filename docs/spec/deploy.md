# Deploy – volání Python pipeline a zámek nasazení

Modul `AddonLab.Core.Deploy.PythonPipeline` + `DeployLock`. Pipeline **se neportuje** (ADR-10) – aplikace spouští
skripty `C:\addonlab\tools\*.py` interpretem `"C:\Program Files\LibreOffice\program\python.exe"` (cesta v nastavení),
`cwd = C:\addonlab`, `PYTHONIOENCODING=utf-8`, čte stdout/stderr (UTF-8, `errors=replace`) a návratový kód.

## 1. Co dnes dělá orákulum
**Hlídač (`process_image` + `deploy`)** – cesta, kterou aplikace nahrazuje:
1. `check_all.py pred` (v `process_image`, **před** own_surface; výstup se zahodí, chyba se ignoruje)
2. `own_surface.py <png> <mat> <volby>` (bez `--nasad`)
3. (až hra neběží, jednou pro všechny čekající) `mask_audit.py` → `make_fixes.py` → `check_all.py po` → `vpk_build.py nasad --ok`;
   po každém kroku `last` = poslední neprázdný řádek stdoutu; nenulový kód → `CHYBA <skript>: <last>` a konec.
4. úspěch: `console.log` → kopie `C:\addonlab\measure\povrch_<MMDD_HHMM>.log` a **smazání** `console.log` (výjimka z
   „nic nemazat“ – dokumentovaný postup projektu, jen se zavřenou hrou). Výsledek = `last` z `vpk_build`.

**`own_surface --nasad`** (ruční cesta): `check_all pred` → zpracování → `mask_audit` → `scale_fix_update` (když
`full_scale`) nebo `make_fixes` → upozornění „0_fixes ma vlastni …“ → `check_all po` (vypíše řádek `chybejici textury…`)
→ hra běží? konec → `vpk_build nasad --ok` (poslední řádek).

**Past orákula:** hlídač volá vždy `make_fixes`, i když by own_surface zvolil `scale_fix_update` (`full_scale` se
z procesu nedozví). Aplikace: `OwnSurface` vrací `full_scale` a pipeline podle něj volá `scale_fix_update.py`
(ten sám spouští `make_fixes`) – **odchylka ve prospěch správnosti** (shoda s ruční cestou `--nasad`).

## 2. Pipeline aplikace (PLAN §10)
```
[zámek nasazení]  → hra neběží? (hl2.exe) jinak stav „ceka na zavreni hry“
1. check_all.py pred          (před první změnou custom_src v dávce – u instalace tlačítkem PŘED zpracováním obrázku)
2. (zpracování obrázku / install_rezerva – mění custom_src)
3. mask_audit.py
4. scale_fix_update.py | make_fixes.py
5. check_all.py po            → parsovat „== chybejici textury (sachovnice ve hre): N VMT“ a řádky seznamu;
                                 když seznam obsahuje VMT právě nasazovaných materiálů → STOP (nekompletní asset)
6. vpk_build.py nasad --ok    → poslední řádek musí odpovídat `kontrola: hra vidi \d+ souboru, custom_src\+zaklad \d+, lisi se 0`
                                 jinak chyba „nasazeni nesedi“
7. archiv console.log (jen hra neběží): kopie do measure\povrch_MMDD_HHMM.log, ověřit velikost kopie, pak smazat originál
[uvolnit zámek – finally]
```
- Každý krok: časový limit (výchozí 15 min), výstup do `C:\addonlab\out\app_logs\deploy_<datum>.log` a do UI živě.
- Stabilní řádky, na které se aplikace spoléhá (PLAN §17): návratový kód, `lisi se 0`, `chybejici textury`. Ostatní
  výstup jen zobrazit. Změny formátu → `C:\addonlab\lessons\tools-workflow.md`.
- Hra se spustí během nasazení → UI varování; pipeline se nepřerušuje (vpk_build zapisuje přes `.tmp`).

## 3. Zámek nasazení `C:\addonlab\out\deploy.lock` (ADR-13)
Obsah (UTF-8 JSON, `indent=1`):
```json
{"kdo": "app" | "cli" | "legacy" | "claude", "pid": 1234, "pid_start": "2026-11-12T12:00:00.123+01:00",
 "od": "2026-11-12 12:00:00", "material": "wood/woodfloor007a" | null, "token": "<32 hex>"}
```
- Vytvoření atomicky `FileMode.CreateNew` (Python `open(p, "x")`). Existuje → načíst; držitel žije
  (proces `pid` existuje **a** jeho čas startu = `pid_start` – ochrana proti recyklaci PID) → odmítnout
  (`DeployLocked`: kdo, od, materiál). Nežije → mrtvý zámek: obsah do `removed\` přes Preserve (§`gamefs.md` 8),
  zapsat do logu, vytvořit nový.
- Kroky pipeline dostanou `ADDONLAB_DEPLOY_TOKEN=<token>` v prostředí.
- Sdílený `tools\vpk_build.py nasad` (a `legacy\povrch.py deploy`) – **úprava v F6** (schváleno 12. 11.):
  zámek existuje a token v prostředí nesedí a držitel žije → vypsat `NASAZENI BEZI: <kdo> od <od> (<material>)`,
  kód 3, nic nezměnit; zámek neexistuje → vytvořit vlastní (`kdo: "cli"`) na dobu běhu a smazat ve `finally`.
  Python 3.8 stdlib: test života procesu přes `ctypes` `OpenProcess` + `GetProcessTimes` (bez psutil).
- Uvolnění: ve `finally` smazat **jen vlastní** zámek (token sedí). Smazání zámku není porušení „nic nemazat“ –
  je to provozní soubor, ne obsah (zapsat do PLAN jako výjimku spolu s ot. 7).
- `al deploy unlock`: jen mrtvý držitel, po potvrzení; živý → odmítnout.

## 4. CLI
`al deploy [--dry]` (`--dry` = jen vypíše kroky a stav zámku/hry), `al deploy unlock`, `al check pred|po`.
