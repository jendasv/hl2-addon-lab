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
- **Korpus je reprodukovatelný včetně Upscaylu (12. 11.) [ověřeno `make_corpus.py --overit`]**: 2 běhy, 462 souborů,
  liší se 0 – i 27× `up2.png` z Upscaylu (Vulkan) je na tomto PC bajtově stejný. Na jiném GPU/ovladači nezaručeno →
  upscale v testech dál jen metrikou (SSIM), kroky po něm s `up2.png` z korpusu.
- **.NET 10 + xUnit v3 = Microsoft Testing Platform (12. 11.) [ověřeno]**: `dotnet test` s VSTest končí chybou
  „Testing with VSTest target is no longer supported“. Řešení: v `global.json` `"test": { "runner": "Microsoft.Testing.Platform" }`,
  testovací projekty `OutputType=Exe`, spouštět `dotnet test --solution AddonLab.slnx` (ne jen `dotnet test` bez cíle).
- **`FakeTimeProvider` startovat v UTC (12. 11.) [ověřeno testem]**: `TimeProvider.GetLocalNow()` přičte posun zóny
  k tickům hodnoty z `GetUtcNow()` a předpokládá posun 0. Start `new DateTimeOffset(…12:00, +01:00)` pak dá místní čas
  13:00. Vždy `new DateTimeOffset(…, TimeSpan.Zero)` + `SetLocalTimeZone(pevná zóna)` – i pro zmrazený čas paritních testů.
- **Kulturu testovat jen uvnitř procesu (12. 11.) [ověřeno – chyba]**: `Set-Culture` v PowerShellu mění **trvale
  regionální nastavení Windows uživatele** (omylem přepnuto na en-US, vráceno na cs-CZ). Kultura v testech jen přes
  `CultureInfo.CurrentCulture` v testu (Theory přes `cs-CZ`, `de-AT`, `en-US`, `ar-SA` – jiný kalendář a číslice).
- **System.CommandLine bere své texty z `CurrentUICulture` (12. 11.) [ověřeno]**: nápověda „Usage/Options/--version“
  byla česky i při `--lang=en` (jazyk Windows). CLI nastaví `CultureInfo.CurrentUICulture` podle zvoleného jazyka před
  sestavením příkazů; vlastní popisy jdou z `.resx` (Host `Text.Get`).
- **ESLint `no-raw-text` opravdu chytá natvrdo psaný text (12. 11.) [ověřeno zkušební komponentou]** a
  `no-unused-keys` hlídá klíče navíc v `en.json`/`cs.json` – lint běží s `--max-warnings 0`.
- **Snímek okna WebView2 (12. 11.) [ověřeno]**: `PrintWindow(h, hdc, 2)` (PW_RENDERFULLCONTENT) zachytí i obsah
  WebView2; skript musí být DPI-aware (`SetProcessDPIAware`), jinak při škálování 125 % ořízne pravou část okna.
  Tak lze ověřit GUI bez pohledu do obrazovky.
