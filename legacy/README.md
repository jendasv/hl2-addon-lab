# legacy – dnešní Python implementace featury

- `povrch.py` + `hlidac_povrchu.cmd` – **běžící hlídač** (F7 → úkol, obrázek → zpracování → nasazení) do cutoveru (PLAN F8).
  Přesunuto z `C:\addonlab\tools\` 12. 11.; sdílené knihovny a nástroje bere z `C:\addonlab\tools\`, data z `app\data\`.
- `vzor\` – **kopie** sdílených nástrojů (`own_surface.py`, `tile_prep.py`, `pbrtool.cs`) jako vzor pro port. Originály
  zůstávají v `C:\addonlab\tools\` (používají je i jiné nástroje); kopie se nespouští a neupravuje.
