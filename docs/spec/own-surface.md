# OwnSurface – turning an image into a texture (port of `own_surface.py`)

Modules `AddonLab.Core.Surface.OwnSurface`, `Core.Surface.Vmt`, `Core.Surface.SurfaceOptions`, images via `AddonLab.Imaging`.
Source: `C:\addonlab\tools\own_surface.py` (copy in `app\legacy\vzor\`). Corpus: `app\parity\korpus\own\<tex>\`
(27 recipes from `out\own_surfaces.json`; each case = its own root `root\` with outputs `custom_src\…`,
`work\own_<name>\` intermediates, `out\own_surfaces.json`, `vystup.txt` = stdout; `prehled.json`).

Runs **without `--nasad`** (deploy is a separate step – [deploy.md](deploy.md)). Oracle call:
`own_surface.py <png> <tex> <task options>`.

## 1. Options (`SurfaceOptions`)
`OPTS` (order = order of writing into memory): `grid, gridx, liny, blendx, bump, crop, stretch, remapy, bandmean, vyska,
alfa, relief, oblast, normala, prolnutx, prolnuty, meritko, odraz, sirka, opakovat`.
- Parsing: arguments `--k=v` (only with `=`; `--nasad` is a switch) → dict, later wins. Old names:
  `mrizka→grid`, `linky-y→liny`, `prolnout-x→blendx`.
- Memory `out\own_surfaces.json`: if **no** option from OPTS is given and `tex` is in memory → take its OPTS
  (prints `rozvrzeni z pameti: {…}` – Python dict repr).
- Typed model in C# that round-trips to the same strings (`--crop=auto` vs. `--crop=x0,y0,x1,y1` is the same key).

## 2. Steps
1. `base = FileSystem(base_sources())`; `t = materials/<tex>.vtf`; HL2 texture `decode(…, 4096)` → `ow, oh, orgb`.
   (Missing → exception, the process fails.)
2. **Mean colour** `om` over the region `ob` (`--oblast=x0,y0,x1,y1` in HL2 px, else the whole image):
   `int(round(Σ/n))` per channel (summed in y, x order – an integer, float division, banker's round).
3. **Target** `r = max(1, 2048 // max(ow, oh))`, `W, H = ow*r, oh*r`. Work folder `ROOT\work\own_<basename(tex)>`.
4. Input size from the PNG header (`>I` @16, @20) – no decoding.
5. **tile_prep** ([imaging.md](imaging.md) §6):
   - `--crop=auto` → `auto_crop(src)` → `crop` = result as text, drop `prolnutx/y`, set `prolnuty=96` (axis x) or
     `prolnutx=96` (axis y).
   - `prolnutx|prolnuty` → `prep(src, work\tile.png, crop|None, ox, oy)`; prints
     `dlazdice: vyrez %s, prolnuti %s/%s px -> %dx%d` (`crop` as a Python list `[a, b, c, d]` or `None`); `src_img = tile.png`.
   - `opakovat > 1` → `repeat(src_img, work\repeat.png, n)`, prints `opakovani %dx%d -> %dx%d`.
6. **Upscale**: `iw < W or ih < H` → `inp = work\up2.png` = Upscayl `ultrasharp-4x -s 2` (×2); prints
   `ultrasharp 2x: %dx%d -> %dx%d`. Only one ×2 upscale, even if not enough (pbrtool `own` then resamples). §5.
7. **pbrtool own** → `work\color.png`: `own <inp> <color> <ww> <hh>` where `hh = int(vyska or H)`, `ww = int(sirka or W)`, then in order:
   `mean=r,g,b` (only without `bandmean`), `meanrect=<ob*r>` (only with `oblast` and without `bandmean`), `padbottom=H-hh`
   (if hh<H), `padright=W-ww`, then `stretch=`, `remapy=`, `bandmean=` (if present), then `grid=`, `gridx=`, `liny=`,
   `blendx=`, finally `crop=` – **only if tile_prep did not run** (`src_img == src`); coordinates ×2 if upscaled.
   pbrtool stdout is printed indented (`"  " + text`).
8. **Normal** `pbrtool self color work\normal.png work\rough.png [blur=… sila=…]`:
   a value starting with `hladka` → parameters = part after the first `=` (`--normala=hladka=6,2` → `"6,2"`), without
   `=` → `"4,1"`; `blur=<1st part>`, `sila=<2nd part>`, missing 2nd part → `sila=0.5`. So `hladka` → `blur=4 sila=1`,
   `hladka=6` → `blur=6 sila=0.5`. Strings are passed through unchanged (no numeric conversion).
   `--normala=planks` → additionally `pbrtool planks color work\normal_planks.png` (stdout is printed).
9. **HL2 VMT** (`base.winner(materials/<tex>.vmt)`, `decode_text`) → `hl2_bump` = `$bumpmap` (lower, `\`→`/`) or None.
   `bump = opts.bump or tex + "_normal"`. `shared` = HL2 has a bump, `bump` was not given and `hl2_bump != bump` →
   prints `normala HL2 sdilena (<hl2_bump>) -> vlastni <bump> + vlastni VMT`.
10. Outputs `out_c = DEST\materials\<tex>.vtf`, `out_n = DEST\materials\<bump>.vtf`; `nobump = HL2 VMT exists and has no bump`.
    For both: **Preserve**, `makedirs`.
11. **Baked relief** (`pbrtool bake color normal - out shade`):
    - `planks` and `relief` and not `nobump` → `bake(color, normal_planks, work\color_baked.png, relief)`, print.
    - `nobump` → `bake(color, normal, work\color_baked.png, relief or "0.25")`, print.
      (Both can run – the second overwrites `color_baked.png` and its input is the already baked colour.)
12. **Colour → VTF**:
    - `--alfa=hl2|sklo`: HL2 alpha (`decode_alpha` of the HL2 texture, mip 0) → `bilinear` to W×H → RGBA
      (`int(round(v))`, clamp, `sklo` = 255−v) → `own_alpha.write_rgba(work\color_rgba.png)` → `vtf … dxt5 color`.
      The colour is read with `read_png_any(color)` – it must be W×H (otherwise IndexError; with `vyska/sirka` fine, padding fills it).
    - else `vtf color out_c dxt1 color`.
13. **Normal → VTF** (`nb = materials/<hl2_bump if shared else bump>.vtf`, `a = decode_alpha(HL2 nb)` or None):
    - `nobump` → nothing;
    - `planks` → `vtf normal_planks out_n dxt5 normal`;
    - `a` (HL2 normal has alpha – even all 255) → `amean = int(round(Σ alpha / (aw*ah)))`, `setalpha normal normal_rgba amean`,
      `vtf normal_rgba out_n dxt5 normal`;
    - else `vtf normal out_n dxt1 normal`.
14. **0_tex and phase4_keep**: for `rel` in `{t, materials/<bump>.vtf}` (a **set** – Python set iteration order is
    hash-based; outputs do not depend on it except the order of lines appended to `phase4_keep.txt` → C#: order
    `[t, bump]`; the corpus compares the set of lines): `CUSTOM\0_tex\<rel>` exists → Preserve + print; `rel` is not a
    substring of `phase4_keep.txt` → append.
15. **VMT** (§4) and the `scale_fix.json` update.
16. **Memory**: `mem[tex] = {OPTS in OPTS order…, "src": relpath(src, ROOT) with "/", "date": "%Y-%m-%d"}` → rewrite the whole file.
    The **modified** options are written (after `crop=auto` the memory holds the concrete crop and `prolnutx/y`).
17. Prints `obraz hotov za %.0f s: <color>`, `celkem %.0f s`.

Failure of any process (`run`) → `RuntimeError("<exe>: <last 400 chars of stderr|stdout>")` → non-zero exit code.

## 3. Output (stdout) → `zpracovani_<stem>.log`
Output texts (without diacritics) are taken over literally – corpus `own\*\vystup.txt` with times frozen at 0 s. In the
app the processing log is for humans; **output parity is tested** (it is the only record of the procedure); times
(`%.0f s`) are masked in comparisons. The log is data, not UI text – not localized.

## 4. VMT (`Core.Surface.Vmt`)
Three branches (depending on the HL2 VMT `bv`, `hl2_bump`, `meritko`):

**A. `bv and hl2_bump and meritko`** – own VMT with a normal (`k = float(meritko)`), lines joined with CRLF + trailing CRLF:
```
"LightmappedGeneric"
{
	// vlastni povrch (tools/own_surface.py, <dd. mm.>): <relpath src to ROOT, />, normala planks|z jasu, meritko %g[, odraz <odraz>|, bez odrazu]
	"$basetexture" "<tex>"
	"$bumpmap" "<bump>"
	"$basetexturetransform" "center 0 0 scale %g %g rotate 0 translate 0 0"
	"$bumptransform" "center 0 0 scale %g %g rotate 0 translate 0 0"
	"$surfaceprop" "<from HL2 (?i)"?\$surfaceprop"?\s+"?([\w]+) | default>"
	["$normalmapalphaenvmapmask" 1]          ← only with a reflection and (planks or HL2 normal with alpha)
	["$envmap" "<cube>"  "$envmapcontrast" 1  "$envmapsaturation" 1  "$envmaptint" "[ <t> <t> <t> ]"]   ← with --odraz=cube[,tint] (tint default "0.1")
}
```
(tab indentation; paths with `/`, not `\`). `scale_fix.json` without records `material == tex`.

**B. `bv and (not hl2_bump or shared)`** – `own_vmt(hl2_text, tex, None if nobump else bump, r)`:
- remove `$bumpmap` lines (`(?im)^[ \t]*"?\$bumpmap"?[ \t]+"[^"]*"[ \t]*\r?\n?`);
- `$decal 1` → only the header `// vlastni povrch (tools/own_surface.py, <dd. mm.>): prekryv/obtisk - BEZ meritka (UV pres ctyruhelnik)\r\n` + the HL2 text;
- otherwise `$detailscale X` → `"$detailscale" "%.2f"` (X·r); before the **last** `}` insert
  `\t"$basetexturetransform" "center 0 0 scale %g %g rotate 0 translate 0 0"\r\n` (with a bump additionally
  `\t"$bumpmap" "<bump with \>"\r\n` before and `$bumptransform` after); header
  `// vlastni povrch (…, <dd. mm.>): normala|relief zapeceny v barve + meritko %g\r\n`.
- `scale_fix.json` without `tex`. Prints `VMT: vlastni …, meritko %d`.
- The HL2 text is written as latin-1 **exactly as decoded** (`decode_text`) – a UTF-8 VMT with non-latin characters would crash (UnicodeEncodeError).

**C. otherwise** (HL2 has its own normal, no `meritko`) – no VMT is written, the VMT from `0_fixes` is used
(make_fixes / scale_fix); `full_scale = False` if `scale_fix.json` has records with `tex == t` and all `w == W` (deploy
only: `make_fixes` instead of `scale_fix_update`). OwnSurface passes `full_scale` to the deploy pipeline ([deploy.md](deploy.md)).

The VMT is written to `DEST\materials\<tex>.vmt` through Preserve.

## 5. Upscale (`Ai.Upscaler`, F5)
Oracle: `upscayl-bin.exe -i <src_img> -o up2.png -m <models> -n ultrasharp-4x -s 2 -f png` (Vulkan, ncnn). The app
replaces it with ONNX Runtime + DirectML (ADR-5). Parity is **not byte-exact** – metric SSIM ≥ 0.98 against
`work\up2.png` from the corpus (PLAN §8). Outputs after the upscale (colour, VTF) are therefore compared **starting from
the corpus up2.png**: the F4 parity test injects the oracle's `up2.png` and verifies byte parity of the rest; F5 verifies
the upscaler metric separately. Cases with an upscale: `prehled.json` → `"upscayl": true`.

## 6. App deviations (deliberate)
- State files (`phase4_keep.txt`, `own_surfaces.json`, `scale_fix.json`) are rewritten without a backup – same as the
  oracle (they change often and are versioned in the `C:\addonlab` git).
- Work folder `work\` → `C:\addonlab\out\app_cache\own\<name>\` (derived data).
- The VMT header `tools/own_surface.py` stays (other tools recognize an own VMT by it – `scale_audit`).
