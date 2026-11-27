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
- **Soubory orákula zapsané `open(..., "w")` mají CRLF (12. 11.) [ověřeno `bsp\*_faces.json`]**: Python na Windows
  v textovém režimu převede LF → CRLF i u JSON bez odsazení; hash v jiném souboru (`faces_sha256`) se ale počítal
  z textu s LF. Při porovnání celých souborů vždy zkontrolovat konce řádků korpusu (`cat -A`), ne předpokládat.
- **`JsonNode` z C# hodnot má i `uint`/`ulong`/`byte` (12. 11.) [ověřeno]**: `PyJson` původně uměl jen `int`/`long`/`double`
  → `NotSupportedException` u hodnot z `BinaryPrimitives.ReadUInt32`. Serializer musí pokrýt všechny celočíselné typy.
- **Pořadí operací s double = parita bit po bitu (12. 11.) [ověřeno korpus `bsp\`]**: Python `sum()` začíná `0 +`, výrazy
  se vyhodnocují zleva; port BSP píše výrazy ve stejném pořadí se závorkami a bez pomocných vektorových funkcí.
  `math.radians(x)` = `x * (pi / 180)`, ne `x * pi / 180`. Výsledek: celé soubory paprsků a překryvů textově shodné.
- **`stackalloc` ve smyčce = CA2014 chyba (12. 11.) [ověřeno]**: buffer alokovat jednou před smyčkou.
- **`build.cmd` spouští `dotnet format --verify-no-changes` (12. 11.) [ověřeno]**: `dotnet build` ani `dotnet test`
  formát nehlídají – před commitem pustit `build.cmd` (nebo `dotnet format AddonLab.slnx`), jinak se chyba nahromadí.
  Z PowerShellu spouštět `& .\build.cmd` v `C:\addonlab\app`; `cmd /c build.cmd` s upraveným PATH soubor nenašel.
- **Živé `prompt.txt` nemusí mít strukturu orákula (12. 11.) [ověřeno `data\povrchy\nature_blendgrassgravel001b`]**:
  Claude při upřesnění odstranil patičku a přeskládal technické řádky. Parser bloků nesmí nic vyžadovat; jen
  rozdělí podle oddělovačů a round-trip musí být bajtový vždy.
- **`.gitignore` vzor bez lomítka na začátku platí v každé hloubce a na Windows bez ohledu na velikost písmen
  (12. 11.) [ověřeno – chyba]**: `parity/` a `data/` (myšleno kořenové složky s daty) tiše ignorovaly
  `tests\AddonLab.Core.Tests\Parity\` i `\Data\` – paritní testy se necommitovaly. Kořenové složky vždy `/parity/`;
  po přidání nové složky zkontrolovat `git status --ignored --short`.
- **Resource `*.cs.json` = satelitní sestava (12. 11.) [ověřeno]**: SDK bere `.cs.` v názvu jako kulturu (čeština) a
  resource přesune do `cs\AddonLab.Core.resources.dll` → `GetManifestResourceStream` vrátí null. Řešení: `WithCulture="false"`
  u `EmbeddedResource`.
- **Zpětná lomítka nepsat přes Bash nástroj vůbec (12. 11.) [ověřeno 3× – chyba]**: ani heredoc s uvozovkami `<<'EOF'`
  s Python řetězcem nepomohl – `C:\\addonlab\\app` skončil jako `C:` + BEL + `ddonlab` + BEL + `pp`. Skripty s cestami psát
  nástrojem Write do scratchpadu a znaky skládat přes `chr(92)`; po zápisu kontrolovat řídicí znaky.
- **make_task parita na první pokus díky skládání z hotových portů (12. 11.) [ověřeno]**: TaskMaker jen skládá
  ConsoleLogParser, Bsp, Analysis, PromptTemplate, ReserveIndex, TaskFile a PromptFile, které už měly vlastní paritní
  testy. Mutační kontrola (změna jednoho znaku textu) test shodí – porovnání je skutečné.
- **pbrtool na .NET 10 = bajtově jako na .NET Framework 4 (12. 11.) [ověřeno – 15 příkazů proti exe]**: převzatý kód
  dává stejné VTF i PNG (GDI+ přes `System.Drawing.Common`) jako původní `pbrtool.exe`. Převzatý kód neupravovat ručně –
  přegenerovat `legacy\korpus\port_pbrtool.py`; `Console` je alias na `PbrConsole` (výstup se zachytává, kultura cs-CZ).
- **Python `json.dump` do souboru otevřeného v textovém režimu = CRLF (12. 11.) [ověřeno korpusem own]**: `own_surfaces.json`,
  `scale_fix.json` i připisování do `phase4_keep.txt` mají na Windows `\r\n`, bez koncového nového řádku (json). `PyJson.Dumps`
  dává `\n` → při zápisu nahradit; jinak bajtová parita padne a gitový diff ukáže celý soubor.
- **Upscale se v paritě nahrazuje vstupem z korpusu (12. 11.) [ověřeno]**: `IUpscaler` v testu kopíruje orákulem
  vytvořený `up2.png`; zbytek řetězce (pbrtool, VTF) pak musí být bajtově shodný. Totéž umí CLI přes `--up2`.
- **Zpětná lomítka přes Bash – 4. výskyt (12. 11.) [ověřeno – chyba]**: Python v heredocu zapsal do C# doc komentáře
  `out\app_cache` jako `out` + BEL + `pp_cache` (build CS1570). Platí bez výjimky: obsah s `\` jen přes Write/Edit nebo
  skript ve scratchpadu s `chr(92)`.
- **Rozbitá diakritika ve výpisu z Python `print` v nástroji Bash není chyba `al` (12. 11.) [ověřeno]**: `al` píše UTF-8
  (ověřeno bajty), zkomolí to až výpis přes konzoli. Kontrolovat bajty (`od -c`, `repr`), ne zobrazení.
- **huggingface.co je z tohoto PC blokovaný (12. 11.) [ověřeno]**: curl, PowerShell i .NET HttpClient – reset spojení
  při TLS; `hf-mirror.com` vrací 308 zpět na huggingface.co; GitHub a NuGet fungují. Velikost a SHA-256 modelů brát
  z OpenModelDB (`raw.githubusercontent.com/OpenModelDB/open-model-database/main/data/models/<id>.json`), soubor
  stáhnout jinudy a `al model import`.
- **`claude -p --json-schema` vrací odpověď v `structured_output` (12. 11.) [ověřeno, Claude Code 2.1]**: výstup
  `--output-format json` je jeden objekt (`is_error`, `result`, `structured_output`, `total_cost_usd`…). Spouštět
  mimo `C:\addonlab` (jinak se načtou CLAUDE.md projektu); `claude` z npm je `.cmd` shim → .NET `Process` ho bez
  shellu nespustí, cesta k `claude.exe` je uvnitř shimu (`%dp0%\node_modules\@anthropic-ai\claude-code\bin\claude.exe`).
- **Upřesnění Opusem trvá 30–40 s na vrstvu (12. 11.) [ověřeno na 3 vrstvách]**: Claude si sám přečte screen, hl2_,
  hra_ a `lessons\surfaces.md` (nástroj Read, `--add-dir`) a recepty z lessons opravdu použije (měřítko překryvu 2×2,
  spára na okraji kvůli `--crop=auto`).
- **Python v Bash heredocu dál láme zpětná lomítka (12. 11.) [ověřeno – 5. výskyt]**: `"\n"` v řetězci uvnitř
  heredocu skončil jako skutečný konec řádku → SyntaxError. Skripty jen přes Write, znaky přes `chr()`.
- **UltraSharpV2 (DAT2) je ~10× pomalejší než V1 (13. 11.) [ověřeno, RTX 3070 Ti Laptop]**: obrázek 1254² → 2× trvá
  70–280 s přes DirectML (CPU: výřez 200² za 83 s); SSIM proti Upscaylu V1 0,72–0,83. Výsledek je ostřejší, ale víc
  zvýrazní „tkaný“ vzor, který mají obrázky z ChatGPT už ve zdroji. → ADR-19: V1 přes Upscayl výchozí, V2 na výběr.
- **V1 netřeba stahovat (13. 11.) [ověřeno]**: Upscayl má `ultrasharp-4x` (ncnn) a `upscayl-bin -s 2` dává pixelově
  totéž co dnešní own_surface – ONNX runtime ncnn modely neumí, proto `UpscaylUpscaler` volá exe.
- **ONNX Runtime píše varování na stderr (13. 11.) [ověřeno]**: „Some nodes were not assigned to the preferred execution
  providers“ → PowerShell 5.1 s `$ErrorActionPreference='Stop'` to bere jako chybu a skript spadne. `LogSeverityLevel = ERROR`.
- **Dlouhé úlohy na pozadí může Claude Code zabít při nedostatku paměti (13. 11.) [ověřeno]**: paritní test V2 (25×
  ~2,5 min) zastaven v 16/25. Dlouhé dávky dělat po kouscích s průběžným zápisem výsledků (`ssim.txt`) a umět navázat.
- **Spuštěný test/al drží DLL v bin\Debug (13. 11.) [ověřeno]**: build pak padá na MSB3027. Dlouhé běhy pouštět z kopie
  binárek (scratchpad) nebo počkat, než doběhnou.
- **Zámek nasazení C# ↔ Python (13. 11.) [ověřeno testem]**: `pid_start` = čas startu procesu z FILETIME oříznutý na ms
  s místním posunem (Python `isoformat(timespec="milliseconds")`, C# `yyyy-MM-ddTHH:mm:ss.fffzzz`), porovnává se jako
  okamžik. `shutil.move` na Windows **přepíše** existující cíl (rename selže → copy) → odkládané soubory vždy s unikátním jménem.
- **`python.exe` z LibreOffice je spouštěč (13. 11.) [ověřeno]**: interpret běží jako jeho potomek s jiným PID;
  `os.getpid()` (a PID v zámku) patří potomkovi. Zabití spouštěče proces s PID ze zámku neukončí → zámek je dál živý (správně).
- **Test „souběžného nasazení“ s pojistkou (13. 11.) [ověřeno – incident]**: `Start-Process -ArgumentList` s `python -c "…"`
  rozbil uvozovky, držitel zámku nevznikl a `al deploy` spustil ostrou pipeline (mask_audit, make_fixes spadl, 0_fixes netknutý,
  zbytek `0_fixes_new` přesunut do removed). → Pomocné procesy jen ze souboru skriptu a **před ostrým krokem ověřit předpoklad**
  (zámek existuje), jinak skončit.
- **Pomalé testy mimo build (13. 11.)**: paritní testy upscalerů mají trait `Category=Slow`; `build.cmd` je vynechá
  (`--filter-not-trait`), `build.cmd fast slow` je pustí (V2 ~1 h, Upscayl ~10–17 min).
- **`vpk_build nasad` „beze zmeny“ není chyba (13. 11.) [ověřeno: woodfloor007a, 11:41 falešná CHYBA, 11:53 NASAZENO]**: když
  opakované zpracování vyrobí bajtově stejné soubory, `nasad --ok` nic nezapíše, skončí řádkem `beze zmeny` a **vlastní
  kontrolu přeskočí** → aplikace čekala „lisi se 0“ a zapsala `CHYBA nasazeni (beze zmeny)`, přestože hra byla v pořádku.
  → DeployService pak spustí `vpk_build.py kontrola` (jen čte) a rozhoduje podle jejího řádku.
- **Build při otevřeném okně (13. 11.)**: běžící `AddonLab.exe` zamyká DLL v `bin\Release` → `build.cmd` skončí BUILD FAILED
  (MSB3026), i když testy prošly. Před buildem okno zavřít; commit nespouštět řetězeně za buildem bez kontroly výsledku.
- **ConPTY (13. 11.) [ověřeno: PseudoConsoleTests, živý start Claude Code]**: (1) dítě zdědí standardní handly rodiče, má-li je
  přesměrované (test, al.exe) → píše mimo pseudokonzoli; nastavit `STARTF_USESTDHANDLES` s nulovými handly. (2) Po skončení
  procesu drží konzole výstupní rouru otevřenou – konec hlásit až po `ClosePseudoConsole` a EOF čtení, jinak se ztratí
  poslední výstup. (3) Příkazový řádek pro `CreateProcessW` jako zapisovatelný `char[]` (CA1838 zakazuje StringBuilder).
- **`dotnet run soubor.cs` (13. 11.)**: souborové aplikace mají výchozí `PublishAot` → JSON přes reflexi je vypnutý
  (`InvalidOperationException … Reflection-based serialization has been disabled`); do skriptu `#:property PublishAot=false`,
  u projektu Host navíc `#:property TargetFramework=net10.0-windows`. Hodí se na rychlé ověření metod hostitele nad daty.
- **sed a `\0` (13. 11.)**: `sed 's/…/…\0…/'` vloží celý nalezený text (`\0` = shoda) – přepsalo řádek kódu. Pravidlo platí:
  řetězce se zpětnými lomítky jen přes Edit / Python skript; po úpravě zkontrolovat obsah, ne jen build.
- **Poly Haven přes surf.py (13. 11.) [ověřeno: kód scale_fix_update.py, prebuild]**: (1) `pbr_surfaces` prohrává s
  `0_*`, `hd_*` aj. (abecední pořadí custom) – před nasazením přesunout jejich VMT materiálu do removed; (2) materiál se
  starou opravou měřítka v `out\scale_fix.json` si ji `scale_fix_update` ponechá (`vmt == 0_fixes` → zachovat) a 0_fixes
  pak vyhraje → záznam odebrat a spustit `make_fixes` (ne scale_fix_update); (3) prolínací materiály čtou textury přímo
  (`$basetexture2`), VMT z pbr_surfaces se jich netýká → Poly Haven jen pro roli povrch; (4) `near_area.json` nemá všechny
  materiály → surf.py bere 128 jednotek (náhled to označí jako odhad); (5) po nasazení ověřit vítěze VMT v custom_src.
- **Řídicí znaky v dokumentech (18. 11.) [ověřeno]**: v PLAN.md byly 4× bajt 0x07 (`out\app_agent` → `out` BEL `pp_agent`)
  a v tomto souboru 3× 0x00 (`\0` ze sed). `grep` pak hlásí „Binary file matches“. Kontrola: hledat bajty < 0x20 kromě
  TAB/CR/LF; oprava 0x07 → `\a`, 0x00 → `\0`. Platí: text se zpětnými lomítky jen přes Edit/Write, ne shell.
- **`out _` uvnitř lambdy `(p, _) =>` (18. 11.) [ověřeno: CS1503]**: `_` je tu jméno parametru (CancellationToken), ne
  discard → `Source(p, out _)` hlásí „nejde převést z out CancellationToken“. V takové lambdě `out var unused`.
- **`export` v `<script setup>` nejde (18. 11.)**: sdílené konstanty (např. typ zprávy hostitele) dát do store/modulu.
- **vue-i18n lint `no-unused-keys` (18. 11.) [ověřeno]**: klíč vybraný výrazem `t(cond ? 'a' : 'b')` lint nevidí → psát
  `cond ? t('a') : t('b')`.
- **Ořez obrázku na hostiteli, ne v canvasu (18. 11.) [odhad]**: UI běží na `app.addonlab.local`, obrázky na
  `surfaces.addonlab.local` – canvas z cizího původu by mohl být „tainted“ (toBlob/getImageData selže). Editor oblasti proto
  posílá jen souřadnice a ořez dělá `RegionCrop` přes `PngCodec` (přesné pixely). `PngCodec.Decode` nečte paletové PNG.
- **Kontextové menu WebView2 (18. 11.) [odhad – ověřit v GUI]**: vlastní položka přes `ContextMenuRequested` +
  `Environment.CreateContextMenuItem`; podnabídka „Další nástroje“ se hledá jako `Kind == Submenu` se jménem obsahujícím
  `tools`, jinak se položka přidá na konec menu.
- **Bash heredoc s Pythonem a `\n` (18. 11.) [ověřeno]**: `\\n` / `\n` uvnitř heredocu skončí v souboru jako
  skutečný konec řádku (`out\near_area.json` → `out` + nový řádek + `ear_area.json` ve spec, rozbitý C# řetězec
  v testu). Úpravy textu se zpětnými lomítky jen přes Edit/Write nebo skript uložený nástrojem Write.
- **Obnova UI po akci musí počítat s `InstallService.MinAge` (18. 11.) [ověřeno uživatelem]**: obrázek uložený aplikací
  je pro `Scan` 3 s „moc čerstvý“ (ochrana před napůl zapsaným souborem) – obnova 300 ms po uložení ho nevidí a hláška
  „připraven k nasazení“ se objevila až po restartu. Řešení: po uložení odložené `Detect(image)` → `ImageDetected`.
  Obecně: když stav závisí na čase/stáří, poslat událost až ve chvíli, kdy se stav opravdu změní.
- **Mapy hry procházet s mezipamětí (19. 11.) [ověřeno: al relief info]**: všech ~80 BSP (custom_src + HL2) je ~2 GB;
  první čtení materiálů 10 s, s `out\app_relief\map_index.json` (klíč zdroj + velikost + čas) 2 s. Pro po nasazení
  nové kopie map v 0_fixes brát čerstvý `GameLayout.GameFs(base.Sources)` – cachovaný GameFileSystem ukazuje starého vítěze.
- **Dynamické klíče i18n potřebují výjimku v lintu (20. 11.) [ověřeno buildem]**: `t(`dm.state.${s}`)` lint nevidí →
  `no-unused-keys` hlásí každý klíč; přidat vzor do `ignores` v `eslint.config` (jako `dm.reason`, `dm.state`).
- **eslint `no-raw-text` hlídá i znak mezi interpolacemi (19. 11.)**: `{{ a }}–{{ b }}` v šabloně = chyba buildu;
  i oddělovač jako text v locales (`dm.rangeValue`).
- **Modální okna Naive UI jsou mimo kořen aplikace (19. 11.) [ověřeno uživatelem: rámeček nebyl vidět]**: `n-modal`
  se teleportuje do `<body>`, proměnné `--al-*` z `.al-dark` na kořenovém divu tam neplatí → `var(--al-border)` je
  prázdné a rámeček chybí. Proměnné jsou proto i na `:root` / `.al-dark-root`; v oknech je jistější `useThemeVars()`.
- **BSP `side` neotáčet rovinu (25. 11.) [ověřeno: d1_trainstation_01, 5319 ploch (0,0) a 3714 (1,1) pro (planenum&1, side)]**:
  `side` je jen kopie `planenum & 1`, rovina z `planenum` už míří k přední straně. Orákulum `povrch.py` ji podle `side`
  otáčí znovu → ~41 % ploch (stropy, stěny k -x/-y) má normálu obráceně a paprsek F7 je netrefí (strop `plasterceiling008s`
  na nádraží: „bez HL2 textury“, úkol nevznikl). `BspMap(raw, oracle)` otáčí jen pro paritu.
- **Původní mapa k naší kopii = hra bez `0_fixes` (25. 11.)**: `bsp_rename.py` kopíruje vítěze bez `0_fixes`, u nádraží
  překompilovanou mapu addonu (`zz_merged`, jiná geometrie než HL2). `TaskMaker.BaseBsp` bere tutéž, HL2 jen záložně.
- **`<id>` v textu i18n = „HTML zpráva“ (26. 11.) [ověřeno lintem]**: `@intlify/vue-i18n/no-html-messages` bere
  `hd_ws_<id>` jako HTML a s `--max-warnings 0` build spadne → v překladech psát `hd_ws_(id addonu)`.
- **Starší instalace z rezervy nemají id addonu v názvu složky (26. 11.) [ověřeno na `hd_ab_rezerva_lepsi`]**:
  `install_rezerva.py` dával addony do společné `hd_ab_rezerva_lepsi` (README říká jen poslední id) → „nasazeno“ u
  kandidáta poznat i podle shodné základní textury (bajt po bajtu), ne jen podle názvu složky `…_<id>`.
- **Workshop HL2: VPK adresáře jsou malé (26. 11.) [ověřeno: 225 × `workshop_dir.vpk` = 2,2 MB]**: index celého workshopu
  stačí v paměti, žádná cache na disku; 12 složek bez VPK je prázdných (jen `.txt` / sound cache).
- **Výjimky `no-unused-keys` v `eslint.config` jsou regex v JS řetězci (26. 11.) [ověřeno lintem]**: `'/^detail\.image\./'`
  v jednoduchých uvozovkách = `/^detail.image./` (JS `\.` → `.`), takže pokryje i `detail.images` a nepoužitý klíč lint
  nenahlásí. Dynamické klíče (`t(`detail.kind.${k}`)`) do výjimek přidat hned, jinak `build.cmd` spadne; nepoužité klíče
  hledat i ručně.
- **Co je ve hře: nestačí vítěz VMT (26. 11.) [ověřeno testy `InstalledSurfacesTests` + skutečná data]**: vítěz VMT
  (bez `0_fixes`) → jeho `$basetexture` → vítěz VTF. Náš obrázek je jen VTF v `hd_aa_vlastni_povrchy` (VMT jen někdy),
  takže addon s VMT, který jmenuje texturu HL2, ho ukáže, ale VMT z `pbr_surfaces` nebo addonu s vlastní texturou
  ho přebije. Kopie z `0_tex` (fáze 4) patří složce, ze které byla zkopírována. Skutečná data 26. 11.: u
  `concretefloor027a` a `plasterwall029e` vyhrává ručně nasazený `hd_ab_rezerva_lepsi` (23. 11.), ačkoli úkol měl
  klíč `polyhaven` → stav ve hře číst ze souborů, ne z klíčů úkolu.
- **„Nasadit“ u obrázku po Poly Haven dřív nemuselo vyhrát (26. 11.) [odhad z kódu]**: po Použít Poly Haven zůstal VMT
  v `pbr_surfaces`; OwnSurface píše vlastní VMT jen u některých receptů, jinak vyhrál dál Poly Haven. Teď to řeší
  `SurfaceSwitch.ClearForImage` před nasazením (stáhne Poly Haven i s řádkem receptu).
