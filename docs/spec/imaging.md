# Imaging – VTF, PNG, alpha, tile_prep, pbrtool

Module `AddonLab.Imaging`. Sources: `tools\vtf2png.py`, `texture_detail.py` (`mip_offsets`, `dxt_color_block`, `_c565`),
`ai_package.decode_alpha`, `own_alpha.py` (`bilinear`, `write_rgba`), `tile_prep.py`, `pbrtool\pbrtool.cs`
(copies in `app\legacy\vzor\`).

## 1. VTF formats (`srclib.VTF_FORMATS`) and mip sizes
| id | name | B/px | id | name | B/px |
|---|---|---|---|---|---|
| 0 | RGBA8888 | 4 | 13 | DXT1 | 0.5 |
| 1 | ABGR8888 | 4 | 14 | DXT3 | 1 |
| 2 | RGB888 | 3 | 15 | DXT5 | 1 |
| 3 | BGR888 | 3 | 16 | BGRX8888 | 4 |
| 4 | RGB565 | 2 | 17 | BGR565 | 2 |
| 5 | I8 | 1 | 18 | BGRX5551 | 2 |
| 6 | IA88 | 2 | 19 | BGRA4444 | 2 |
| 7 | P8 | 1 | 20 | DXT1_ONEBITALPHA | 0.5 |
| 8 | A8 | 1 | 21 | BGRA5551 | 2 |
| 9 | RGB888_BLUESCREEN | 3 | 22 | UV88 | 2 |
| 10 | BGR888_BLUESCREEN | 3 | 23 | UVWQ8888 | 4 |
| 11 | ARGB8888 | 4 | 24 | RGBA16161616F | 8 |
| 12 | BGRA8888 | 4 | 25 | RGBA16161616 | 8 |
| | | | 26 | UVLX8888 | 4 |

DXT = {13, 14, 15, 20}. `mip_bytes(w,h,d,fmt,levels)`: for each level i `mw=max(1,w>>i)` (same for h, d);
DXT: `ceil(mw/4)*ceil(mh/4)*(8 if bpp==0.5 else 16)*md`; otherwise `int(mw*mh*md*bpp)`. Unknown fmt → bpp 4.

## 2. `mip_offsets(raw)` (frame 0, face 0, slice 0)
- Header as in `vtf_info`; additionally `lowfmt` `<i` @57, `lw`,`lh` = bytes @61, @62.
- Version ≥ 7.3: resource count `<I` @68, 8-byte entries from 80 (`tag` 3 B, flags 1 B, `data` `<I` @+4); tag
  `30 00 00` = start of image data. Not found → `None` (callers then fail – `decode` raises).
- Otherwise start = `hsize + mip_bytes(lw, lh, 1, lowfmt, 1)` if `lowfmt not in (-1, 0xFFFFFFFF) and lw`, else `hsize`.
  (`lowfmt` is signed → the 0xFFFFFFFF condition never applies; -1 does.)
- Mips are stored smallest first: for m = mips−1 … 0: `offs[m] = (pos, mw, mh)`,
  `pos += mip_bytes(mw,mh,depth,fmt,1) // depth * depth * per`, `per = max(frames,1) * faces * depth`.
  The offset of level m points to frame 0 face 0 (frames/faces are inside a level).

## 3. `vtf2png.decode(raw, maxw)` → (w, h, RGB rows, description)
- Level: start at 0 and go up while `lvl+1 < mips` and the level width `> maxw`.
- DXT (13, 14, 15, 20): block of 8 B (13, 20) or 16 B (14, 15); colour part at block offset +0 (DXT1) or +8;
  `dxt_color_block(raw, off, four_color = bsz == 16)`:
  - `_c565`: `r = ((c>>11)&31)*255//31`, `g = ((c>>5)&63)*255//63`, `b = (c&31)*255//31` (integer arithmetic, **not** bit replication);
  - palette: if `four_color` or `c0 > c1`: `[c0, c1, (2c0+c1)//3, (c0+2c1)//3]`, else `[c0, c1, (c0+c1)//2, (0,0,0)]` (per channel, `//`);
  - pixel index i: `(idx >> 2i) & 3`, pixel (x,y) = (bx*4 + i%4, by*4 + i//4), pixels outside the image are dropped.
  - DXT3/5 are **always decoded as four-colour** (correct); DXT1 with `c0 <= c1` → third colour = average, fourth = black.
- Uncompressed: channel order `BGRA8888/BGRX8888/BGR888` → (2,1,0), `RGBA8888/RGB888` → (0,1,2), `ABGR8888` → (3,2,1),
  `ARGB8888` → (1,2,3); all other formats (I8, IA88, RGB565, …) → **first byte of the pixel ×3** (grey; nonsense for
  RGB565 etc. – parity, not correctness). `bpp = int(bpp)`.
- Description: `"%dx%d %s (nahled mip %d: %dx%d)" % (w, h, name, lvl, mw, mh)`.

## 4. `decode_alpha(raw)` (mip 0)
- DXT5: bytes `a0, a1`, 48-bit little-endian indices; palette for `a0>a1`: `[a0, a1] + [((6-i)*a0 + (i+1)*a1)//7 for i in 0..5]`,
  else `[a0, a1] + [((4-i)*a0 + (i+1)*a1)//5 for i in 0..3] + [0, 255]`; value of pixel i = `pal[(bits >> 3i) & 7]`.
- DXT3: 64-bit little-endian, `((bits >> 4i) & 15) * 17`.
- `BGRA8888`, `RGBA8888` → channel 3, `ARGB8888`, `ABGR8888` → channel 0.
- Other formats → `None`. Output = RGB rows with `a,a,a`.
- `analyze` uses `bool(decode_alpha(data))` – a tuple is always truthy → `alfa = True` for **every** DXT5/DXT3/BGRA/…,
  even when alpha is 255 everywhere. Oracle trap, keep it in the port.

## 5. PNG
### `write_png(path, w, h, rgb_rows)` (vtf2png) and `write_rgba` (own_alpha)
Signature, IHDR (`>IIBBBBB` w, h, 8, type 2 RGB / 6 RGBA, 0, 0, 0), one IDAT = `zlib.compress(b"".join(b"\0" + row), 6)`, IEND.
CRC `zlib.crc32(type + data)`.

**Deviation (user to approve on F0 review):** byte parity of PNG files would require identical deflate level-6 output.
Python (LibreOffice 3.8) uses zlib 1.2.x; .NET 10 `ZLibStream` uses zlib-ng → different IDAT bytes for the same pixels.
PNG parity is therefore verified on **decoded pixels + IHDR** (`rgb_sha256` in the corpus), not on file bytes. Pixels
are byte-identical. The alternative (byte parity) = bundling a port of the zlib 1.2 deflate (`SharpZipLib` does not
produce identical output; a custom port of `deflate_slow` ~1500 lines) – not recommended, hl2_/hra_/novy_ PNGs are only previews.

### `read_png_any(path, with_alpha)` – custom decoder
8 or 16 bit, type 0/2/4/6, non-interlaced (otherwise `ValueError`), concatenate all IDAT, `zlib.decompress`, filters 0–4
(Paeth with `pa=|b-c|, pb=|a-c|, pc=|a+b-2c|`, priority a, b, c). 16-bit → high byte. Output RGB rows (grey ×3), alpha
separately for types 4/6. Type 3 (palette) → `KeyError` (unsupported – C# throws as well).

### PNG in pbrtool
Custom decoder `LoadPng` (8-bit only, BGRA, no premultiplication); on exception falls back to GDI+ `Bitmap` (16-bit etc.).
Writing (`Save`) via GDI+ (`Bitmap.Save(png)`). In .NET 10 use **`System.Drawing.Common` (Windows)** – the same GDI+,
the same bytes for intermediate PNGs. Final outputs (VTF) do not depend on the PNG encoder.

## 6. tile_prep
- `prep(src, out, crop, ox, oy)`: crop `crop=(x0,y0,x1,y1)` (default whole image), then horizontal blend: `W = w - ox`,
  for `x < ox`: `a = (x + 0.5)/ox`, `px[x] = int(round(a*px[x] + (1-a)*px[W+x]))` (banker's round on a float), crop to W;
  vertical likewise for rows `y < oy` with row `H + y`. `write_png`. Returns (w, h).
- `repeat(src, out, n)`: row ×n horizontally, whole image ×n vertically.
- `auto_crop(src, ov=96)`: column profile = sum of R+G+B over **every 2nd row** (y = 0, 2, 4…); row profile = sum of the
  **R channel of every 2nd pixel** (`rgb[y][0::6]`). `gaps(pr, n)`: mean m; smoothing window ±2 (clipped at the edges,
  divided by the actual length); gap i ∈ [2, n−2) when `sm[i] <= min(sm[max(0,i-12):i+13])` and `sm[i] < 0.8*m`;
  depth = Σ(1 − sm[i]/m). Axis `"x"` when `dx >= dy`. None → `SystemExit("tile_prep: spary nenalezeny")`.
  `a0 = g[0]`; `a1 = n` if `n - a0 + ov <= m`, otherwise max of gaps with `x - a0 + ov <= m` (or `a0 + m - ov`);
  `need = a1 - a0 + ov`, `b0 = (m - need + 1)//2`; crop by axis. Prints `auto vyrez: spary <axis> <list> -> <crop>`.
  Note: `b0` may be negative (image narrower than `need`) – a Python slice silently clips, C# must do the same (clamp like a slice).

## 7. own_alpha
- `bilinear(grid, w, h, W, H)`: pixel centres, `fy = (Y+0.5)*h/H - 0.5`, `y0 = floor(fy)`, edges **wrap** (`% h` with
  Python modulo – negative → positive). Result is float.
- Alpha into PNG: `int(round(v))` (banker's), clamp 0..255; `sklo` → `255 - v`.

## 8. pbrtool → `Imaging.Pbr`
Port = **taking over the code** of `pbrtool.cs` (1107 lines) without algorithm changes; only the namespace changes,
input/output via an API (byte arrays instead of paths) and a CLI wrapper for `al`. Commands used for surfaces: `own`,
`self`, `planks`, `bake`, `setalpha`, `vtf`. The others (`to8`, `normgloss`, `mask`, `fillblack`, `stats`, `text`) are
taken over as well (cheap, same file).

Arguments as own_surface calls them ([own-surface.md](own-surface.md)):
`own <in> <out> <W> <H> [mean=r,g,b] [meanrect=x0,y0,x1,y1] [padbottom=N] [padright=N] [stretch=1] [remapy=…] [bandmean=…] [grid=…] [gridx=…] [liny=…] [blendx=N] [crop=x0,y0,x1,y1]`,
`self <color> <normal> <rough> [blur=N] [sila=F]`, `planks <color> <out>`, `bake <color> <normal> - <out> <shade>`,
`setalpha <in> <out> <0-255>`, `vtf <in> <out.vtf> dxt1|dxt5 [normal|color] [maxw]`.

VTF writing (`Vtf.Write`): 7.2, 80-byte header, flags `0x2000` EIGHTBITALPHA (DXT5) | `0x80` NORMAL (note:
`srclib.VTF_FLAGS` has NORMAL wrongly as 0x800000 – display only), reflectivity = colour of the last mip (1×1) in B,G,R
order → (sr, sg, sb), bumpscale 1.0, low-res DXT1 = first mip ≤ 16×16, mips = 2×2 average (integer `/4`), normals
renormalized (`Math.Round` banker's), DXT range fit with inset.

**Byte-parity risks when moving from .NET Framework 4 to .NET 10** (verify with F4 parity tests on the `own\` corpus):
- `Math.Pow/Exp/Log/Sqrt` – different CRT (msvcr → ucrt), possible last-bit differences → a different byte after
  `(int)`/`Round`. On a mismatch: find the operation, possibly a custom deterministic implementation.
- `double → int` conversion out of range / NaN: .NET Framework returns `int.MinValue`, .NET 9+ on x64 **saturates**.
  Look for `(int)` casts on values that can overflow.
- pbrtool does not use `Parallel.For` (verified with grep); `Random(7)` only in `fillblack` – the seeded
  `System.Random(seed)` algorithm is preserved in .NET 10 (legacy seeded implementation).
- `float` vs `double`: the code uses `double`, x64 JIT uses SSE2 in both runtimes.

**Culture in output [verified with the corpus 12 Nov]:** pbrtool parses arguments with `InvariantCulture` (except
`float.Parse` in the `text` command – unused), but formats **output** (`Console.WriteLine` with `{0:0.000}`,
`x{0:0.00}` …) with the current system culture → on this PC `cs-CZ` with a decimal comma: `barva x 0,819 0,852 0,888 (RGB)`,
`usek 0-224 -> 0-220: x0,98`. The output ends up in `zpracovani_<stem>.log`. Port: format output **explicitly as `cs-CZ`**
(log parity independent of process/test culture), parsing stays invariant. A test under `de-AT` and `en-US` must yield the same log.
