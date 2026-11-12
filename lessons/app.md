# Lessons learned – vývoj aplikace AddonLab Povrchy

Pasti vývoje aplikace (C#/.NET, WebView2, Vue, parita s Pythonem). Pravidla zápisu: `C:\addonlab\lessons\README.md`.
Zkušenosti se Source enginem a povrchy patří do `C:\addonlab\lessons\` (hlavně `surfaces.md`).

- **Přesun featury do `app\` (12. 11.) [ověřeno]**: `povrch.py` běží z `app\legacy\` – sdílené knihovny bere z
  `C:\addonlab\tools\` (`LAB` + `sys.path`), data z `app\data\`. Ověřeno načtením úkolů a stavu po přesunu.
  `own_surface.py`, `tile_prep.py`, `pbrtool` nepřesouvat – používají je i `own_alpha`, `surf.py`, `compose_stair`, `ai_upscale`.
- **Korpus orákula bez změny kódu orákula (12. 11.) [ověřeno]**: `legacy\korpus\make_corpus.py` importuje `povrch` a
  `own_surface` a přesměruje jejich globální cesty (`UKOLY`, `SURF`, `SHOTS`, `STATE`, `ROOT`, `DEST`, `MEMORY`,
  `srclib.CUSTOM`/`preserve` jen během own) a modul `time` (zmrazený čas). Sdílené nástroje i běžící hlídač tak zůstávají
  netknuté. Pozor: `srclib.CUSTOM` měnit až po sestavení FS (`povrch.fs()`), jinak FS uvidí prázdný custom.
- **Absolutní cesty v textech orákula (12. 11.) [ověřeno]**: prompt.txt, události a výpisy own obsahují cestu složky
  úkolu / korpusu → porovnání dvou běhů v různých složkách jen po náhradě kořene značkou `<KORPUS>`. `--out` vždy přes
  `os.path.abspath`, jinak mix `/` a `\` v textech.
- **Hlídač zpracuje vzorek znovu po zkrácení logu (12. 11.) [ověřeno korpus `log\step` scénář C]**: zkrácený log vymaže
  `hotove`; když pak log doroste přes staré značky, tytéž řádky projdou make_task podruhé. Ve hře nenastává (zkrácení =
  nová hra), port zachovává.
