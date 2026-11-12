# OwnSurface – zpracování obrázku na texturu (port `own_surface.py`)

Moduly `AddonLab.Core.Surface.OwnSurface`, `Core.Surface.Vmt`, `Core.Surface.SurfaceOptions`, obraz přes `AddonLab.Imaging`.
Zdroj: `C:\addonlab\tools\own_surface.py` (kopie `app\legacy\vzor\`). Korpus: `app\parity\korpus\own\<tex>\`
(27 receptů z `out\own_surfaces.json`; každý případ = vlastní kořen `root\` s výstupy `custom_src\…`, `work\own_<jméno>\`
mezivýsledky, `out\own_surfaces.json`, `vystup.txt` = stdout; `prehled.json`).

Spouští se **bez `--nasad`** (nasazení je samostatný krok – [deploy.md](deploy.md)). Volání orákula:
`own_surface.py <png> <tex> <volby úkolu>`.

## 1. Volby (`SurfaceOptions`)
`OPTS` (pořadí = pořadí zápisu do paměti): `grid, gridx, liny, blendx, bump, crop, stretch, remapy, bandmean, vyska,
alfa, relief, oblast, normala, prolnutx, prolnuty, meritko, odraz, sirka, opakovat`.
- Parsování: argumenty `--k=v` (jen s `=`; `--nasad` je přepínač) → dict, pozdější vyhrává. Staré názvy:
  `mrizka→grid`, `linky-y→liny`, `prolnout-x→blendx`.
- Paměť `out\own_surfaces.json`: když **žádná** volba z OPTS není zadaná a `tex` je v paměti → převzít jeho OPTS
  (výpis `rozvrzeni z pameti: {…}` – Python repr dictu).
- Typovaný model v C# s round-trip na stejné řetězce (`--crop=auto` vs. `--crop=x0,y0,x1,y1` je tentýž klíč).

## 2. Kroky
1. `base = FileSystem(base_sources())`; `t = materials/<tex>.vtf`; HL2 textura `decode(…, 4096)` → `ow, oh, orgb`.
   (Neexistuje → výjimka, proces končí chybou.)
2. **Průměrná barva** `om` přes oblast `ob` (`--oblast=x0,y0,x1,y1` v px HL2, jinak celá): `int(round(Σ/n))` po kanálech
   (součet v pořadí y, x – celé číslo, dělení float, banker's round).
3. **Cíl** `r = max(1, 2048 // max(ow, oh))`, `W, H = ow*r, oh*r`. Pracovní složka `ROOT\work\own_<basename(tex)>`.
4. Rozměr vstupu z hlavičky PNG (`>I` @16, @20) – bez dekódování.
5. **tile_prep** ([imaging.md](imaging.md) §6):
   - `--crop=auto` → `auto_crop(src)` → `crop` = výsledek jako text, odebrat `prolnutx/y`, nastavit
     `prolnuty=96` (osa x) nebo `prolnutx=96` (osa y).
   - `prolnutx|prolnuty` → `prep(src, work\tile.png, crop|None, ox, oy)`; výpis `dlazdice: vyrez %s, prolnuti %s/%s px -> %dx%d`
     (`crop` jako Python list `[a, b, c, d]` nebo `None`); `src_img = tile.png`.
   - `opakovat > 1` → `repeat(src_img, work\repeat.png, n)`, výpis `opakovani %dx%d -> %dx%d`.
6. **Upscale**: `iw < W or ih < H` → `inp = work\up2.png` = Upscayl `ultrasharp-4x -s 2` (×2); výpis
   `ultrasharp 2x: %dx%d -> %dx%d`. Jen jedno zvětšení ×2, i když nestačí (pbrtool `own` pak plošně zvětší). §5.
7. **pbrtool own** → `work\color.png`: `own <inp> <color> <ww> <hh>` kde `hh = int(vyska or H)`, `ww = int(sirka or W)`, dál v pořadí:
   `mean=r,g,b` (jen bez `bandmean`), `meanrect=<ob*r>` (jen s `oblast` a bez `bandmean`), `padbottom=H-hh` (když hh<H),
   `padright=W-ww`, pak `stretch=`, `remapy=`, `bandmean=` (když jsou), pak `grid=`, `gridx=`, `liny=`, `blendx=`,
   nakonec `crop=` – **jen když nebyl tile_prep** (`src_img == src`); souřadnice ×2, když proběhl upscale.
   stdout pbrtoolu se vypíše odsazený (`"  " + text`).
8. **Normála** `pbrtool self color work\normal.png work\rough.png [blur=… sila=…]`:
   hodnota začíná `hladka` → parametry = část za prvním `=` (`--normala=hladka=6,2` → `"6,2"`), bez `=` → `"4,1"`;
   `blur=<1. část>`, `sila=<2. část>`, chybí-li 2. část → `sila=0.5`. Tedy `hladka` → `blur=4 sila=1`,
   `hladka=6` → `blur=6 sila=0.5`. Řetězce se předávají beze změny (žádný převod na číslo).
   `--normala=planks` → navíc `pbrtool planks color work\normal_planks.png` (stdout se vypíše).
9. **VMT HL2** (`base.winner(materials/<tex>.vmt)`, `decode_text`) → `hl2_bump` = `$bumpmap` (lower, `\`→`/`) nebo None.
   `bump = opts.bump or tex + "_normal"`. `shared` = HL2 má bump, `bump` nebyl zadán a `hl2_bump != bump` → výpis
   `normala HL2 sdilena (<hl2_bump>) -> vlastni <bump> + vlastni VMT`.
10. Výstupy `out_c = DEST\materials\<tex>.vtf`, `out_n = DEST\materials\<bump>.vtf`; `nobump = VMT HL2 existuje a nemá bump`.
    Pro oba: **Preserve**, `makedirs`.
11. **Zapečení reliéfu** (`pbrtool bake color normal - out shade`):
    - `planks` a `relief` a not `nobump` → `bake(color, normal_planks, work\color_baked.png, relief)`, výpis.
    - `nobump` → `bake(color, normal, work\color_baked.png, relief or "0.25")`, výpis.
      (Oba mohou proběhnout – druhý přepíše `color_baked.png` a vstupem je už zapečená barva.)
12. **Barva → VTF**:
    - `--alfa=hl2|sklo`: alfa HL2 (`decode_alpha` textury HL2, mip 0) → `bilinear` na W×H → RGBA (`int(round(v))`, clamp,
      `sklo` = 255−v) → `own_alpha.write_rgba(work\color_rgba.png)` → `vtf … dxt5 color`. Pozn.: barva se čte
      `read_png_any(color)` – musí mít rozměr W×H (jinak IndexError; s `vyska/sirka` OK, pad doplní).
    - jinak `vtf color out_c dxt1 color`.
13. **Normála → VTF** (`nb = materials/<hl2_bump if shared else bump>.vtf`, `a = decode_alpha(HL2 nb)` nebo None):
    - `nobump` → nic;
    - `planks` → `vtf normal_planks out_n dxt5 normal`;
    - `a` (HL2 normála má alfu – i plnou 255) → `amean = int(round(Σ alfa / (aw*ah)))`, `setalpha normal normal_rgba amean`,
      `vtf normal_rgba out_n dxt5 normal`;
    - jinak `vtf normal out_n dxt1 normal`.
14. **0_tex a phase4_keep**: pro `rel` v `{t, materials/<bump>.vtf}` (**množina** – pořadí iterace Pythonu set je
    hashové, ale výstupy jsou na pořadí nezávislé až na pořadí řádků připsaných do `phase4_keep.txt` → C#: pořadí
    `[t, bump]`; v korpusu porovnávat množinu řádků): existuje `CUSTOM\0_tex\<rel>` → Preserve + výpis; `rel` není
    podřetězcem `phase4_keep.txt` → připsat.
15. **VMT** (§4) a úprava `scale_fix.json`.
16. **Paměť**: `mem[tex] = {OPTS v pořadí OPTS…, "src": relpath(src, ROOT) s "/", "date": "%Y-%m-%d"}` → celý soubor přepsat.
    Pozn.: zapisují se **upravené** volby (po `crop=auto` je v paměti konkrétní výřez a `prolnutx/y`).
17. Výpis `obraz hotov za %.0f s: <color>`, `celkem %.0f s`.

Chyba kteréhokoli procesu (`run`) → `RuntimeError("<exe>: <posledních 400 znaků stderr|stdout>")` → nenulový návratový kód.

## 3. Výpisy (stdout) → `zpracovani_<stem>.log`
Texty výpisů (bez diakritiky) převzít doslova – korpus `own\*\vystup.txt` s časy zmrazenými na 0 s. V aplikaci je
log zpracování pro člověka; **parita výpisů se testuje** (je to i jediný záznam postupu), časy (`%.0f s`) se při
porovnání maskují.

## 4. VMT (`Core.Surface.Vmt`)
Tři větve (podle stavu HL2 VMT `bv`, `hl2_bump`, `meritko`):

**A. `bv and hl2_bump and meritko`** – vlastní VMT s normálou (`k = float(meritko)`), řádky spojené CRLF + koncový CRLF:
```
"LightmappedGeneric"
{
	// vlastni povrch (tools/own_surface.py, <dd. mm.>): <relpath src vůči ROOT, />, normala planks|z jasu, meritko %g[, odraz <odraz>|, bez odrazu]
	"$basetexture" "<tex>"
	"$bumpmap" "<bump>"
	"$basetexturetransform" "center 0 0 scale %g %g rotate 0 translate 0 0"
	"$bumptransform" "center 0 0 scale %g %g rotate 0 translate 0 0"
	"$surfaceprop" "<z HL2 (?i)"?\$surfaceprop"?\s+"?([\w]+) | default>"
	["$normalmapalphaenvmapmask" 1]          ← jen s odrazem a (planks nebo HL2 normála s alfou)
	["$envmap" "<cube>"  "$envmapcontrast" 1  "$envmapsaturation" 1  "$envmaptint" "[ <t> <t> <t> ]"]   ← s --odraz=cube[,tint] (tint výchozí "0.1")
}
```
(odsazení tabulátorem; cesty `/`, ne `\`). `scale_fix.json` bez záznamů `material == tex`.

**B. `bv and (not hl2_bump or shared)`** – `own_vmt(hl2_text, tex, None if nobump else bump, r)`:
- odstranit řádky `$bumpmap` (`(?im)^[ \t]*"?\$bumpmap"?[ \t]+"[^"]*"[ \t]*\r?\n?`);
- `$decal 1` → jen hlavička `// vlastni povrch (tools/own_surface.py, <dd. mm.>): prekryv/obtisk - BEZ meritka (UV pres ctyruhelnik)\r\n` + text HL2;
- jinak `$detailscale X` → `"$detailscale" "%.2f"` (X·r); před **poslední** `}` vložit
  `\t"$basetexturetransform" "center 0 0 scale %g %g rotate 0 translate 0 0"\r\n` (s bump navíc `\t"$bumpmap" "<bump s \>"\r\n` před a `$bumptransform` za);
  hlavička `// vlastni povrch (…, <dd. mm.>): normala|relief zapeceny v barve + meritko %g\r\n`.
- `scale_fix.json` bez `tex`. Výpis `VMT: vlastni …, meritko %d`.
- Pozn.: text HL2 se zapisuje latin-1 **tak, jak byl dekódován** (`decode_text`) – UTF-8 VMT s ne-latin znaky by spadl (UnicodeEncodeError).

**C. jinak** (HL2 má vlastní normálu, bez `meritko`) – VMT se nepíše, použije se VMT z `0_fixes` (make_fixes / scale_fix);
`full_scale = False`, když `scale_fix.json` má záznamy s `tex == t` a všechny `w == W` (jen pro nasazení: `make_fixes`
místo `scale_fix_update`). Výsledek `full_scale` předá OwnSurface pipeline nasazení ([deploy.md](deploy.md)).

VMT se zapisuje do `DEST\materials\<tex>.vmt` přes Preserve.

## 5. Upscale (`Ai.Upscaler`, F5)
Orákulum: `upscayl-bin.exe -i <src_img> -o up2.png -m <models> -n ultrasharp-4x -s 2 -f png` (Vulkan, ncnn). Aplikace
nahradí ONNX Runtime + DirectML (ADR-5). Parita **není bajtová** – metrika SSIM ≥ 0,98 vůči `work\up2.png` z korpusu
(PLAN §8). Výstupy za upscalem (color, VTF) se proto u případů s upscalem porovnávají **od up2.png z korpusu**:
paritní test F4 podstrčí `up2.png` orákula a ověří bajtovou paritu zbytku; F5 ověří metriku upscaleru zvlášť.
Případy s upscalem: `prehled.json` → `"upscayl": true`.

## 6. Odchylky aplikace (záměrné)
- Výstupy jen přes Preserve (orákulum: `phase4_keep.txt`, `own_surfaces.json`, `scale_fix.json` přepisuje bez zálohy) –
  aplikace stará verze těchto souborů **nezálohuje** (stavové soubory, mění se často; v gitu `C:\addonlab`) – shodně s orákulem.
- Pracovní složka `work\` → `C:\addonlab\out\app_cache\own\<jméno>\` (odvozená data).
- Hlavička VMT `tools/own_surface.py` zůstává (podle ní se pozná vlastní VMT v jiných nástrojích – `scale_audit`).
