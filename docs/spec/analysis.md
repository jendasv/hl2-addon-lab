# Analysis – rozbor textury, kategorie, recept

Modul `AddonLab.Core.Analysis`. Zdroj: `povrch.py` `analyze`, `category`, `ratio`, `recipe`.
Korpus: `app\parity\korpus\analyza\analyza.json` (65 materiálů: vzorky, own_surfaces, 40 náhodných z d2_coast_07;
recept a prompt pro `normal_z` ∈ {None, 0.0, 0.71, 1.0}), `ratio.json`, `category.json`.

## 1. `analyze(mat)` → dict (pořadí klíčů = pořadí vložení, jde do `ukol_*.json` → `rozbor`)
1. `{"material": mat}`.
2. VMT `materials/<mat>.vmt`: `BASE.winner` **nebo** `FS.winner` (originál má přednost!). Nenalezen → `chyba: "VMT nenalezen"`, konec.
3. `txt = decode_text(...)`. `key(k)`: `(?im)^\s*"?<k>"?\s+"?([^"\r\n]+?)"?\s*(//.*)?$` (k escapované),
   první shoda → `group(1).strip().replace("\\", "/").lower()`, jinak `None`. Hledá se kdekoli v souboru (i v `_DX9` blocích, i zakomentované řádky ne – `^\s*` musí sedět na klíč).
4. `r.update(...)` v tomto pořadí: `shader` (`re.match(r'\s*"?(\w+)', txt)` group 1, **bez lower**), `basetex`, `basetex2`,
   `bump` (`$bumpmap`), `surfaceprop`, `keywords` (`%keywords`), `alphamask` = `bool(key("$basealphaenvmapmask"))`,
   `translucent` = `bool(key("$translucent") or key("$alphatest"))`. Pozn.: hodnota `"0"` je neprázdný řetězec → `True`.
5. Bez `basetex` → konec.
6. `t = materials/<basetex>.vtf`; `o = BASE.winner(t)`, `g = FS.winner(t)`; `hra` = `g.label` nebo `None`.
   Když `g`: `hra_rozmer = [w, h]` z `vtf_info(g.read_head(t, 96))`; vítězný VMT `FS.winner(v)` (tentokrát HRA první)
   → `hra_meritko` = float z `(?i)\$basetexturetransform"?\s+"[^"]*scale\s+([\d.]+)` nebo `(?i)"?\$texscale"?\s+"?([\d.]+)`, jinak `1.0`.
7. Bez `o` → konec (klíče `hl2_*` chybí → make_task vrstvu přeskočí „bez HL2 textury – rucne“).
8. `decode(data, 4096)` (mip 0 u textur ≤ 4096) → `hl2_rozmer = [ow, oh]`.
9. `vyuzito`: bbox pixelů s `R+G+B > 24`; nic → celý obrázek; šířka bboxu `> 0.92*ow` → `x0,x1 = 0,ow`; obdobně výška.
10. `bezesva`: jen když `vyuzito` = celý obrázek, jinak `False`. `lum(y,x) = R+G+B`.
    `edge(a, b, n, f) = Σ|f(i,a) - f(i,b)| / max(1,n)` (float).
    `ex = edge(0, ow-1, oh, lum po sloupcích) / max(1.0, edge(0, 1, oh, …))`, `ey` obdobně řádky; `bezesva = ex < 2.5 and ey < 2.5`.
11. `struktura`: `gx, gy` = Σ přes `y in range(y0+1, y1-1, 2)`, `x in range(x0+1, x1-1, 2)` z `|lum(y,x+1) - lum(y,x-1)|`
    a `|lum(y+1,x) - lum(y-1,x)|` (celočíselné součty v float proměnné – v C# `double`, součty jsou celá čísla < 2^53, přesné).
    `"vodorovna"` když `gy > 1.3*gx`, `"svisla"` když `gx > 1.3*gy`, jinak `"bez smeru"`.
12. `alfa = bool(decode_alpha(data))` – True pro každý formát s alfa kanálem (viz [imaging.md](imaging.md) §4).

## 2. `category(mat, sprop)`
Pro k v pořadí `wood, concrete, plaster, brick, metal, stone, tile, dirt`: `mat.startswith(k + "/")` nebo
`k in (sprop or "").lower()` → k. Pak `"gravel"` v mat nebo v `sprop` (**bez lower**) → `dirt`; `"rock"` nebo `"cobble"`
v mat → `stone`; jinak `None`. Pozn.: `"metal" in "metalpanel"` → metal; `"tile" in "tile"`; pořadí rozhoduje
(`sprop = "woodpanel"` u kovu → wood).

## 3. `ratio(w, h)` → `"a:b"`
`min((abs(w/h - a/b), a, b) for a in 1..5 for b in 1..5)` – při shodě rozdílu vyhrává menší a, pak menší b
(tuple compare). `w/float(h)`.

## 4. `recipe(a, normal_z)` → (volby, kat, floor, planks)
```
ow, oh = hl2_rozmer;  r = max(1, 2048 // max(ow, oh))
x0,y0,x1,y1 = vyuzito;  o = []
if x1-x0 < ow: o += "--sirka=%d" % ((x1-x0)*r)
if y1-y0 < oh: o += "--vyska=%d" % ((y1-y0)*r)
if vyuzito != (0,0,ow,oh): o += "--oblast=%d,%d,%d,%d" % vyuzito, "--stretch=1"
kat = category(material, surfaceprop)
floor = normal_z is not None and normal_z > 0.7
planks = kat == "wood" and (floor or re.search(r"floor|plank|board", material)) and o == []
k: když hra_rozmer: k = 2048.0 * hra_meritko / hra_rozmer[0];  k = int(round(k)) if |k - round(k)| < 0.05 else round(k, 2)
   jinak k = r (int)
if planks: o += --crop=auto, --normala=planks, --relief=0.35; když bump: --meritko=<k>, --odraz=pbr_surfaces/cube_uvnitr,0.08
elif bump and floor and kat != "dirt": --meritko=<k>, --odraz=pbr_surfaces/cube_uvnitr,0.06
zrnity = re.search(r"gravel|dirt|ground|rock|stone|sand|concrete|asphalt|cobble", material)
if bump and not planks and kat in (dirt, stone, concrete, tile, None) and zrnity: --normala=hladka
if material.startswith(("overlays/", "decals/")) and alfa: --alfa=hl2; když zrnity: --prolnutx=96, --prolnuty=96, --opakovat=2
```
- `planks` vrací Python jako `bool` **nebo `re.Match`/`None`** (výraz `a and (b or match)`) – v JSON se nepoužívá, ale
  `if planks` musí být pravdivostní; v C# `bool`.
- `--meritko=%s` z `k`: int → `4`, float → `repr` (`5.33`, `2.5`). `round(k, 2)` = Python round ([pyformat.md](pyformat.md) §5).
- `hra_rozmer[0]` = šířka (výška se nepoužije).
- Recept je **čistá funkce** rozboru – C# `Recipe.From(Rozbor, double? normalZ)`.

## 5. Ověřeno korpusem
Všech 65 materiálů × 4 hodnoty `normal_z` (recept, kat, floor, planks, text promptu, negativ, poměr) → `analyza.json`.
