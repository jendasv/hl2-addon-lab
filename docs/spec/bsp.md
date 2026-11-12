# Bsp – ray, cone, overlays

Module `AddonLab.Core.Bsp`. Source: `povrch.py` `map_bsp`, `lump`, `map_faces`, `face_ray`, `view_dir`, `cone`,
`overlays_at`. Corpus: `app\parity\korpus\bsp\` (`<map>_faces.json` = output of `map_faces`, `<map>_rays.json` = rays
and overlay points, `vzorky_f7.json` = samples from logs). All numbers are `double`; input `float32` values from the BSP
are converted to double (Python `struct.unpack("<f")` → exact double).

## 1. Loading
`map_bsp(mp)`: `maps/<mp>.bsp` from `FS.winner` or `BASE.winner` (custom_src first), full bytes.
`lump(raw, i)`: `<ii` (offset, length) at `8 + i*16`; returns `raw[o:o+l]`. The BSP version (20) is not checked.

## 2. `map_faces(raw)` → [(normal, dist, points, material)]
- Lumps: 3 vertices (`<3f`, 12 B), 12 edges (`<HH`, 4 B), 13 surfedges (`<i`), 6 texinfo (72 B), 2 texdata (32 B),
  43 string data, 44 string table (`<i`), 1 planes (20 B `<4f` normal + dist; the type is not read).
- Faces: lump 7; if `len(lump 58) > len(lump 7)`, use 58 (HDR). Record 56 B: `<HbbiHh` = planenum (`H`), side (`b`),
  onNode (`b`), firstedge (`i`), numedges (`H`), texinfo (`h`).
- Skip `texinfo < 0`; texinfo flags (`<ii` at `tinf*72 + 64` → flags, texdata) with `& (0x80|0x100|0x200)` (nodraw, hint, skip).
- Normal and dist from the plane; `side != 0` → negate both (`-nx, -ny, -nz, -dist`).
- Points: for k in 0..numedges−1: `e = surfedge[fe+k]`; vertex = `edges[abs(e)][0 if e >= 0 else 1]`.
- Material: `texdata[tdi]` offset 12 = index into the string table → offset into string data → string up to `\0`,
  `decode("latin-1")`, then `base_material(...)[0]` (lowercase, without the patch suffix).
- Cache: the oracle keeps only the last map (`id(raw)`); C# may cache freely (e.g. by path + mtime).
- Face order = order in the lump (the ray output is sorted later, but ties are decided by order – see §3).

## 3. `face_ray(raw, eye, d, maxd=3000)` → [(t, material, normal)] sorted
For each face:
- `den = n·d`; only `den < -1e-6` (face turned towards the player).
- `t = (dist - n·eye) / den`; only `0 <= t <= maxd`.
- `p = eye + d*t`; inside test for a convex polygon: for edges (a, b=next): `u = b-a`, `v = p-a`, `s = (u×v)·n` written
  out exactly as `(u1*v2 - u2*v1)*nx + (u2*v0 - u0*v2)*ny + (u0*v1 - u1*v0)*nz`; `|s| < 1e-3` → skip the edge; the first
  non-zero sign sets `sgn`, the opposite sign → outside. No edge → inside.
- Hit = `(round(t, 1), mat, (round(nx,2), round(ny,2), round(nz,2)))` – Python `round` ([pyformat.md](pyformat.md) §5), including `-0.0`.
- `hits.sort()` = sorting **tuples**: by t, ties by material (ordinal), then by normal (tuple of floats). Exact duplicates stay.
Keep the exact order of floating-point operations (do not fold into vector helpers that change summation order).

## 4. `view_dir(ang)` and `cone(raw, eye, ang, steps=(3,6,10))`
- `view_dir`: `p, y = radians(ang[0]), radians(ang[1])` → `(cos p·cos y, cos p·sin y, −sin p)`. Roll is ignored.
- `cone`: `center` = `face_ray(eye, view_dir(ang))` without `tools/…` materials.
  For st in (3, 6, 10), k in 0..7: `a = radians(45*k)`, direction `view_dir((ang[0] + st*sin a, ang[1] + st*cos a))`;
  first hit (without `tools/`) → `near.setdefault(material, hit)` (first occurrence wins, insertion order).
- Eye: `eye = (pos.x, pos.y, pos.z + 64)` (EYE = 64.0, `pos` = feet from `setpos`).

## 5. `overlays_at(raw, p, tol=16)` → [material]
- Lump 45, record 352 B (`doverlay_t`): texinfo `<h` @+4, UV points 4× `<3f` @+280, origin `<3f` @+328, basis normal `<3f` @+340.
- Basis: `bu = (uv0.z, uv1.z, uv2.z)` (the z components of the first three UV points carry the U basis), `bv = n × bu`
  (`(n1*bu2 - n2*bu1, n2*bu0 - n0*bu2, n0*bu1 - n1*bu0)`).
- `rel = p - origin`; `|rel·n| > tol` → outside.
- 2D: `x = rel·bu`, `y = rel·bv`; quad `q = [(uv.x, uv.y)]`; sign test `c = (b.x-a.x)*(y-a.y) - (b.y-a.y)*(x-a.x)`,
  `|c| < 1e-6` → skip, otherwise same as for faces.
- Material: texinfo (`tinf*72 + 68` → texdata), string as for faces, **only `.lower()`** (no `base_material`).
  Unique, in lump order.
- An overlay with `texinfo` out of range would crash Python (`struct.error`) – does not occur in real maps.

## 6. Use in make_task
See [tasks.md](tasks.md) §2: main hits (at most 4 unique), surroundings, hit point `eye + d*hits[0].vzdalenost`
(the rounded distance!) → `overlays_at`.

## 7. Notes from the corpus
- d2_coast_07: 9093 faces, d1_trainstation_01: 11306, d1_canals_01: 7207, d3_c17_01: 3362 (after skipping nodraw/hint/skip).
- A hit with distance `0.0` is common (eye exactly in the plane of a horizontal face, see `woodfloor007a` –
  `plasterwall013c (0)`). It is a property of the algorithm (t ≥ 0), keep it in the port.
