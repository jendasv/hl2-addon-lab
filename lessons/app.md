# Lessons learned – vývoj aplikace AddonLab Povrchy

Pasti vývoje aplikace (C#/.NET, WebView2, Vue, parita s Pythonem). Pravidla zápisu: `C:\addonlab\lessons\README.md`.
Zkušenosti se Source enginem a povrchy patří do `C:\addonlab\lessons\` (hlavně `surfaces.md`).

- **Přesun featury do `app\` (12. 11.) [ověřeno]**: `povrch.py` běží z `app\legacy\` – sdílené knihovny bere z
  `C:\addonlab\tools\` (`LAB` + `sys.path`), data z `app\data\`. Ověřeno načtením úkolů a stavu po přesunu.
  `own_surface.py`, `tile_prep.py`, `pbrtool` nepřesouvat – používají je i `own_alpha`, `surf.py`, `compose_stair`, `ai_upscale`.
