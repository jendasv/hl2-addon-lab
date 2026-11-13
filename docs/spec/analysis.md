# Analysis – texture analysis, category, recipe

Module `AddonLab.Core.Analysis`. Source: `povrch.py` `analyze`, `category`, `ratio`, `recipe`.
Corpus: `app\parity\korpus\analyza\analyza.json` (65 materials: samples, own_surfaces, 40 random from d2_coast_07;
recipe and prompt for `normal_z` ∈ {None, 0.0, 0.71, 1.0}), `ratio.json`, `category.json`.

## 1. `analyze(mat)` → dict (key order = insertion order, goes into `ukol_*.json` → `rozbor`)
1. `{"material": mat}`.
2. VMT `materials/<mat>.vmt`: `BASE.winner` **or** `FS.winner` (the original takes precedence!). Not found →
   `chyba: "VMT nenalezen"`, stop.
3. `txt = decode_text(...)`. `key(k)`: `(?im)^\s*"?<k>"?\s+"?([^"\r\n]+?)"?\s*(//.*)?$` (k escaped), first match →
   `group(1).strip().replace("\\", "/").lower()`, else `None`. Searched anywhere in the file (also inside `_DX9` blocks;
   `^\s*` must match up to the key, so commented-out lines do not match).
4. `r.update(...)` in this order: `shader` (`re.match(r'\s*"?(\w+)', txt)` group 1, **not lowercased**), `basetex`,
   `basetex2`, `bump` (`$bumpmap`), `surfaceprop`, `keywords` (`%keywords`), `alphamask` = `bool(key("$basealphaenvmapmask"))`,
   `translucent` = `bool(key("$translucent") or key("$alphatest"))`. Note: the value `"0"` is a non-empty string → `True`.
5. No `basetex` → stop.
6. `t = materials/<basetex>.vtf`; `o = BASE.winner(t)`, `g = FS.winner(t)`; `hra` = `g.label` or `None`.
   If `g`: `hra_rozmer = [w, h]` from `vtf_info(g.read_head(t, 96))`; winning VMT `FS.winner(v)` (this time GAME first)
   → `hra_meritko` = float from `(?i)\$basetexturetransform"?\s+"[^"]*scale\s+([\d.]+)` or
   `(?i)"?\$texscale"?\s+"?([\d.]+)`, else `1.0`.
7. No `o` → stop (no `hl2_*` keys → make_task skips the layer with "bez HL2 textury – rucne").
8. `decode(data, 4096)` (mip 0 for textures ≤ 4096) → `hl2_rozmer = [ow, oh]`.
9. `vyuzito` (used area): bbox of pixels with `R+G+B > 24`; none → whole image; bbox width `> 0.92*ow` → `x0,x1 = 0,ow`;
   same for height.
10. `bezesva` (seamless): only when `vyuzito` = whole image, else `False`. `lum(y,x) = R+G+B`.
    `edge(a, b, n, f) = Σ|f(i,a) - f(i,b)| / max(1,n)` (float).
    `ex = edge(0, ow-1, oh, lum by columns) / max(1.0, edge(0, 1, oh, …))`, `ey` likewise for rows;
    `bezesva = ex < 2.5 and ey < 2.5`.
11. `struktura` (structure): `gx, gy` = Σ over `y in range(y0+1, y1-1, 2)`, `x in range(x0+1, x1-1, 2)` of
    `|lum(y,x+1) - lum(y,x-1)|` and `|lum(y+1,x) - lum(y-1,x)|` (integer sums in a float variable – in C# `double`;
    sums are integers < 2^53, exact). `"vodorovna"` if `gy > 1.3*gx`, `"svisla"` if `gx > 1.3*gy`, else `"bez smeru"`.
12. `alfa = bool(decode_alpha(data))` – True for every format with an alpha channel (see [imaging.md](imaging.md) §4).

## 2. `category(mat, sprop)`
For k in the order `wood, concrete, plaster, brick, metal, stone, tile, dirt`: `mat.startswith(k + "/")` or
`k in (sprop or "").lower()` → k. Then `"gravel"` in mat or in `sprop` (**not lowercased**) → `dirt`; `"rock"` or
`"cobble"` in mat → `stone`; else `None`. Note: `"metal" in "metalpanel"` → metal; the order decides
(`sprop = "woodpanel"` on a metal material → wood).

## 3. `ratio(w, h)` → `"a:b"`
`min((abs(w/h - a/b), a, b) for a in 1..5 for b in 1..5)` – on equal difference the smaller a wins, then the smaller b
(tuple comparison). `w/float(h)`.

## 4. `recipe(a, normal_z)` → (options, kat, floor, planks)
```
ow, oh = hl2_rozmer;  r = max(1, 2048 // max(ow, oh))
x0,y0,x1,y1 = vyuzito;  o = []
if x1-x0 < ow: o += "--sirka=%d" % ((x1-x0)*r)
if y1-y0 < oh: o += "--vyska=%d" % ((y1-y0)*r)
if vyuzito != (0,0,ow,oh): o += "--oblast=%d,%d,%d,%d" % vyuzito, "--stretch=1"
kat = category(material, surfaceprop)
floor = normal_z is not None and normal_z > 0.7
planks = kat == "wood" and (floor or re.search(r"floor|plank|board", material)) and o == []
k: if hra_rozmer: k = 2048.0 * hra_meritko / hra_rozmer[0];  k = int(round(k)) if |k - round(k)| < 0.05 else round(k, 2)
   else k = r (int)
if planks: o += --crop=auto, --normala=planks, --relief=0.35; if bump: --meritko=<k>, --odraz=pbr_surfaces/cube_uvnitr,0.08
elif bump and floor and kat != "dirt": --meritko=<k>, --odraz=pbr_surfaces/cube_uvnitr,0.06
zrnity = re.search(r"gravel|dirt|ground|rock|stone|sand|concrete|asphalt|cobble", material)
if bump and not planks and kat in (dirt, stone, concrete, tile, None) and zrnity: --normala=hladka
if material.startswith(("overlays/", "decals/")) and alfa: --alfa=hl2; if zrnity: --prolnutx=96, --prolnuty=96, --opakovat=2
```
- Python returns `planks` as a `bool` **or a `re.Match`/`None`** (the expression `a and (b or match)`) – it is not used in
  JSON, but `if planks` must be truthy; in C# it is a `bool`.
- `--meritko=%s` of `k`: int → `4`, float → `repr` (`5.33`, `2.5`). `round(k, 2)` = Python round ([pyformat.md](pyformat.md) §5).
- `hra_rozmer[0]` = width (height is not used).
- The recipe is a **pure function** of the analysis – C# `Recipe.From(Analysis, double? normalZ)`.

## 5. Verified by the corpus
All 65 materials × 4 values of `normal_z` (recipe, kat, floor, planks, prompt text, negative prompt, ratio) → `analyza.json`.

## Seamless in one direction (13 Nov)
- `bezesva` stays "both directions". New key `bezesva_smer` (`"x"` = left/right tiles, `"y"` = top/bottom), inserted right
  after `bezesva`, only when exactly one of `ex < 2.5`, `ey < 2.5` holds **and** the texture is square **and** the material
  is not `props/` (4:1 bands and signs have their own recipe; blending would break the layout).
- Recipe: `--prolnut<axis>=96` appended when `bezesva_smer` is set, not planks, and no `--prolnut*` is present yet.
- Prompt: one sentence about the tiling edges instead of the "seamless on all edges" line; task info line
  `bezešvá jen vodorovně (L/P)` / `bezešvá jen svisle (H/D)`.
- Corpus parts `log`, `bsp`, `analyza`, `ukoly` regenerated 13 Nov (new measure logs; previous corpus in
  `C:\addonlab\removed\app_korpus_20261113_093914\`). 12 of 68 analysed materials got `bezesva_smer`.
