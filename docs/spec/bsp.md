# Bsp – paprsek, kužel, překryvy

Modul `AddonLab.Core.Bsp`. Zdroj: `povrch.py` `map_bsp`, `lump`, `map_faces`, `face_ray`, `view_dir`, `cone`,
`overlays_at`. Korpus: `app\parity\korpus\bsp\` (`<mapa>_faces.json` = výstup `map_faces`, `<mapa>_rays.json` = paprsky
a body překryvů, `vzorky_f7.json` = vzorky z logů). Všechna čísla `double`; vstupní `float32` z BSP se převádí na double
(Python `struct.unpack("<f")` → double přesně).

## 1. Načtení
`map_bsp(mp)`: `maps/<mp>.bsp` z `FS.winner` nebo `BASE.winner` (custom_src má přednost), celé bajty.
`lump(raw, i)`: `<ii` (offset, délka) na `8 + i*16`; vrací `raw[o:o+l]`. Verze BSP (20) se nekontroluje.

## 2. `map_faces(raw)` → [(normála, dist, body, materiál)]
- Lumpy: 3 vertexy (`<3f`, 12 B), 12 hrany (`<HH`, 4 B), 13 surfedges (`<i`), 6 texinfo (72 B), 2 texdata (32 B),
  43 stringdata, 44 stringtable (`<i`), 1 planes (20 B `<4f` normála + dist; typ se nečte).
- Plochy: lump 7; když `len(lump 58) > len(lump 7)`, použít 58 (HDR). Záznam 56 B: `<HbbiHh` = planenum (`H`), side
  (`b`), onNode (`b`), firstedge (`i`), numedges (`H`), texinfo (`h`).
- Vynechat `texinfo < 0`; flags texinfo (`<ii` na `tinf*72 + 64` → flags, texdata) s `& (0x80|0x100|0x200)` (nodraw, hint, skip).
- Normála a dist z roviny; `side != 0` → obě otočit (`-nx, -ny, -nz, -dist`).
- Body: pro k v 0..numedges−1: `e = surfedge[fe+k]`; vertex = `edges[abs(e)][0 if e >= 0 else 1]`.
- Materiál: `texdata[tdi]` offset 12 = index do stringtable → offset do stringdata → řetězec do `\0`, `decode("latin-1")`,
  pak `base_material(...)[0]` (lowercase, bez patch sufixu).
- Cache: orákulum drží jen poslední mapu (`id(raw)`); C# libovolně (např. podle cesty + mtime).
- Pořadí ploch = pořadí v lumpu (výstup paprsku se pak řadí, ale remízy rozhoduje pořadí – viz §3).

## 3. `face_ray(raw, eye, d, maxd=3000)` → [(t, materiál, normála)] seřazené
Pro každou plochu:
- `den = n·d`; jen `den < -1e-6` (plocha otočená k hráči).
- `t = (dist - n·eye) / den`; jen `0 <= t <= maxd`.
- `p = eye + d*t`; test uvnitř konvexního polygonu: pro hrany (a, b=další): `u = b-a`, `v = p-a`,
  `s = (u×v)·n` rozepsáno přesně `(u1*v2 - u2*v1)*nx + (u2*v0 - u0*v2)*ny + (u0*v1 - u1*v0)*nz`;
  `|s| < 1e-3` → hrana se přeskočí; první nenulové znaménko určí `sgn`, opačné → venku. Žádná hrana → uvnitř.
- Zásah = `(round(t, 1), mat, (round(nx,2), round(ny,2), round(nz,2)))` – `round` Pythonu ([pyformat.md](pyformat.md) §5), včetně `-0.0`.
- `hits.sort()` = řazení **tuplů**: podle t, při shodě podle materiálu (ordinal), pak podle normály (tuple floatů).
  Úplné duplicity zůstanou.
Pořadí operací ve floatu zachovat přesně (nekombinovat do vektorových helperů, které mění pořadí sčítání).

## 4. `view_dir(ang)` a `cone(raw, eye, ang, steps=(3,6,10))`
- `view_dir`: `p, y = radians(ang[0]), radians(ang[1])` → `(cos p·cos y, cos p·sin y, −sin p)`. Roll se ignoruje.
- `cone`: `center` = `face_ray(eye, view_dir(ang))` bez materiálů `tools/…`.
  Pro st v (3, 6, 10), k v 0..7: `a = radians(45*k)`, směr `view_dir((ang[0] + st*sin a, ang[1] + st*cos a))`;
  první zásah (bez `tools/`) → `near.setdefault(materiál, zásah)` (první výskyt vyhrává, pořadí vložení).
- Oko: `eye = (pos.x, pos.y, pos.z + 64)` (EYE = 64.0, `pos` = nohy ze `setpos`).

## 5. `overlays_at(raw, p, tol=16)` → [materiál]
- Lump 45, záznam 352 B (`doverlay_t`): texinfo `<h` @+4, UV body 4× `<3f` @+280, origin `<3f` @+328, basis normála `<3f` @+340.
- Báze: `bu = (uv0.z, uv1.z, uv2.z)` (z-složky prvních tří UV bodů nesou bázi U), `bv = n × bu`
  (`(n1*bu2 - n2*bu1, n2*bu0 - n0*bu2, n0*bu1 - n1*bu0)`).
- `rel = p - origin`; `|rel·n| > tol` → mimo.
- 2D: `x = rel·bu`, `y = rel·bv`; čtyřúhelník `q = [(uv.x, uv.y)]`; test znaménka `c = (b.x-a.x)*(y-a.y) - (b.y-a.y)*(x-a.x)`,
  `|c| < 1e-6` → přeskočit, jinak stejné jako u ploch.
- Materiál: texinfo (`tinf*72 + 68` → texdata), řetězec jako u ploch, **jen `.lower()`** (bez `base_material`).
  Unikátní v pořadí lumpu.
- Pozn.: overlay s `texinfo` mimo rozsah by v Pythonu spadl (`struct.error`) – v reálných mapách nenastává.

## 6. Použití v make_task
Viz [tasks.md](tasks.md) §2: hlavní zásahy (max 4 unikátní), okolí, bod zásahu `eye + d*hits[0].vzdalenost`
(zaokrouhlená vzdálenost!) → `overlays_at`.

## 7. Poznámky z korpusu
- d2_coast_07: 9093 ploch, d1_trainstation_01: 11306, d1_canals_01: 7207, d3_c17_01: 3362 (po vynechání nodraw/hint/skip).
- Zásah se vzdáleností `0.0` je běžný (oko přesně v rovině vodorovné plochy, viz `woodfloor007a` – `plasterwall013c (0)`).
  Je to vlastnost algoritmu (t ≥ 0), port zachovat.
