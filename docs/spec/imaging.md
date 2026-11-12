# Imaging – VTF, PNG, alfa, tile_prep, pbrtool

Modul `AddonLab.Imaging`. Zdroje: `tools\vtf2png.py`, `texture_detail.py` (`mip_offsets`, `dxt_color_block`, `_c565`),
`ai_package.decode_alpha`, `own_alpha.py` (`bilinear`, `write_rgba`), `tile_prep.py`, `pbrtool\pbrtool.cs`
(kopie v `app\legacy\vzor\`).

## 1. Formáty VTF (`srclib.VTF_FORMATS`) a velikosti mipů
| id | jméno | B/px | id | jméno | B/px |
|---|---|---|---|---|---|
| 0 | RGBA8888 | 4 | 13 | DXT1 | 0,5 |
| 1 | ABGR8888 | 4 | 14 | DXT3 | 1 |
| 2 | RGB888 | 3 | 15 | DXT5 | 1 |
| 3 | BGR888 | 3 | 16 | BGRX8888 | 4 |
| 4 | RGB565 | 2 | 17 | BGR565 | 2 |
| 5 | I8 | 1 | 18 | BGRX5551 | 2 |
| 6 | IA88 | 2 | 19 | BGRA4444 | 2 |
| 7 | P8 | 1 | 20 | DXT1_ONEBITALPHA | 0,5 |
| 8 | A8 | 1 | 21 | BGRA5551 | 2 |
| 9 | RGB888_BLUESCREEN | 3 | 22 | UV88 | 2 |
| 10 | BGR888_BLUESCREEN | 3 | 23 | UVWQ8888 | 4 |
| 11 | ARGB8888 | 4 | 24 | RGBA16161616F | 8 |
| 12 | BGRA8888 | 4 | 25 | RGBA16161616 | 8 |
| | | | 26 | UVLX8888 | 4 |

DXT = {13, 14, 15, 20}. `mip_bytes(w,h,d,fmt,levels)`: pro každou úroveň i `mw=max(1,w>>i)` (obdobně h, d);
DXT: `ceil(mw/4)*ceil(mh/4)*(8 pokud bpp==0.5 jinak 16)*md`; jinak `int(mw*mh*md*bpp)`. Neznámý fmt → bpp 4.

## 2. `mip_offsets(raw)` (frame 0, face 0, slice 0)
- Hlavička jako `vtf_info`; navíc `lowfmt` `<i` @57, `lw`,`lh` = bajty @61, @62.
- Verze ≥ 7.3: počet zdrojů `<I` @68, záznamy po 8 B od 80 (`tag` 3 B, flags 1 B, `data` `<I` @+4); tag `30 00 00`
  = start obrazových dat. Nenalezen → `None` (volající pak padá – `decode` vyhodí výjimku).
- Jinak start = `hsize + mip_bytes(lw, lh, 1, lowfmt, 1)`, pokud `lowfmt not in (-1, 0xFFFFFFFF) and lw`, jinak `hsize`.
  (`lowfmt` je signed → podmínka 0xFFFFFFFF nikdy neplatí; -1 ano.)
- Mipy jsou uložené od nejmenšího: pro m = mips−1 … 0: `offs[m] = (pos, mw, mh)`, `pos += mip_bytes(mw,mh,depth,fmt,1) // depth * depth * per`,
  `per = max(frames,1) * faces * depth`. Pozn.: offset úrovně m ukazuje na frame 0 face 0 (frames/faces jsou uvnitř úrovně).

## 3. `vtf2png.decode(raw, maxw)` → (w, h, řádky RGB, popis)
- Úroveň: od 0 nahoru, dokud `lvl+1 < mips` a šířka úrovně `> maxw`.
- DXT (13, 14, 15, 20): blok 8 B (13, 20) nebo 16 B (14, 15); barevná část na offsetu bloku +0 (DXT1) nebo +8;
  `dxt_color_block(raw, off, four_color = bsz == 16)`:
  - `_c565`: `r = ((c>>11)&31)*255//31`, `g = ((c>>5)&63)*255//63`, `b = (c&31)*255//31` (celočíselně, **ne** bitová replikace);
  - paleta: když `four_color` nebo `c0 > c1`: `[c0, c1, (2c0+c1)//3, (c0+2c1)//3]`, jinak `[c0, c1, (c0+c1)//2, (0,0,0)]` (po kanálech, `//`);
  - index pixelu i: `(idx >> 2i) & 3`, pixel (x,y) = (bx*4 + i%4, by*4 + i//4), mimo obrázek se zahodí.
  - Pozn.: DXT3/5 se dekódují **vždy čtyřbarevně** (správně); DXT1 s `c0 <= c1` → třetí barva průměr, čtvrtá černá.
- Nekomprimované: pořadí kanálů `BGRA8888/BGRX8888/BGR888` → (2,1,0), `RGBA8888/RGB888` → (0,1,2), `ABGR8888` →
  (3,2,1), `ARGB8888` → (1,2,3); ostatní formáty (I8, IA88, RGB565, …) → **první bajt pixelu ×3** (šedá; u RGB565
  apod. nesmysl – parita, ne správnost). `bpp = int(bpp)`.
- Popis: `"%dx%d %s (nahled mip %d: %dx%d)" % (w, h, jméno, lvl, mw, mh)`.

## 4. `decode_alpha(raw)` (mip 0)
- DXT5: `a0, a1` bajty, 48bit indexy little-endian; paleta `a0>a1`: `[a0, a1] + [((6-i)*a0 + (i+1)*a1)//7 for i in 0..5]`,
  jinak `[a0, a1] + [((4-i)*a0 + (i+1)*a1)//5 for i in 0..3] + [0, 255]`; hodnota pixelu i = `pal[(bits >> 3i) & 7]`.
- DXT3: 64bit little-endian, `((bits >> 4i) & 15) * 17`.
- `BGRA8888`, `RGBA8888` → kanál 3, `ARGB8888`, `ABGR8888` → kanál 0.
- Jiné formáty → `None`. Výstup řádky RGB s `a,a,a`.
- `analyze` používá `bool(decode_alpha(data))` – tuple je vždy truthy → `alfa = True` pro **každý** DXT5/DXT3/BGRA/…,
  i když je alfa všude 255. Past orákula, port zachovat.

## 5. PNG
### `write_png(path, w, h, rgb_rows)` (vtf2png) a `write_rgba` (own_alpha)
Signatura, IHDR (`>IIBBBBB` w, h, 8, typ 2 RGB / 6 RGBA, 0, 0, 0), jeden IDAT = `zlib.compress(b"".join(b"\0" + řádek), 6)`, IEND.
CRC `zlib.crc32(typ + data)`.

**Odchylka (schválit uživatelem při revizi F0):** bajtová parita PNG souborů vyžaduje identický výstup deflate úrovně 6.
Python (LibreOffice 3.8) používá zlib 1.2.x; .NET 10 `ZLibStream` používá zlib-ng → jiné bajty IDAT při stejných pixelech.
Parita PNG se proto ověřuje **dekódovanými pixely + IHDR** (`rgb_sha256` v korpusu), ne bajty souboru. Pixely jsou bajtově
stejné. Alternativa (bajtová parita) = přibalit port zlib 1.2 deflate (`SharpZipLib` nemá identický výstup; vlastní port
`deflate_slow` ~1500 řádků) – nedoporučeno, hl2_/hra_/novy_ PNG jsou jen náhledy.

### `read_png_any(path, with_alpha)` – vlastní dekodér
8 nebo 16 bit, typ 0/2/4/6, bez prokládání (jinak `ValueError`), všechny IDAT spojit, `zlib.decompress`, filtry 0–4
(Paeth s `pa=|b-c|, pb=|a-c|, pc=|a+b-2c|`, priorita a, b, c). 16 bit → horní bajt. Výstup RGB řádky (šedá ×3),
alfa zvlášť u typu 4/6. Typ 3 (paleta) → `KeyError` (nepodporováno – stejně v C#: výjimka).

### PNG v pbrtool
Vlastní dekodér `LoadPng` (jen 8 bit, BGRA, bez premultiplikace); při výjimce fallback na GDI+ `Bitmap` (16 bit apod.).
Zápis `Save` přes GDI+ (`Bitmap.Save(png)`). V .NET 10 použít **`System.Drawing.Common` (Windows)** – stejné GDI+,
stejné bajty mezilehlých PNG. Konečné výstupy (VTF) na kodéru PNG nezávisí.

## 6. tile_prep
- `prep(src, out, crop, ox, oy)`: výřez `crop=(x0,y0,x1,y1)` (výchozí celý), pak vodorovné prolnutí: `W = w - ox`, pro
  `x < ox`: `a = (x + 0.5)/ox`, `px[x] = int(round(a*px[x] + (1-a)*px[W+x]))` (round = banker's na float), ořez na W;
  svislé obdobně řádky `y < oy` s řádkem `H + y`. `write_png`. Vrací (w, h).
- `repeat(src, out, n)`: řádek ×n vodorovně, celé ×n svisle.
- `auto_crop(src, ov=96)`: profil sloupců = součet R+G+B přes **každý 2. řádek** (y = 0, 2, 4…); profil řádků = součet
  kanálu **R každého 2. pixelu** (`rgb[y][0::6]`). `gaps(pr, n)`: průměr m; vyhlazení okno ±2 (oříznuté na okrajích,
  dělí se skutečnou délkou); mezera i ∈ [2, n−2) když `sm[i] <= min(sm[max(0,i-12):i+13])` a `sm[i] < 0.8*m`;
  hloubka = Σ(1 − sm[i]/m). Osa `"x"` když `dx >= dy`. Prázdné → `SystemExit("tile_prep: spary nenalezeny")`.
  `a0 = g[0]`; `a1 = n` když `n - a0 + ov <= m`, jinak max mezer s `x - a0 + ov <= m` (nebo `a0 + m - ov`);
  `need = a1 - a0 + ov`, `b0 = (m - need + 1)//2`; crop podle osy. Tiskne `auto vyrez: spary <osa> <seznam> -> <crop>`.
  Pozor: `b0` může vyjít záporné (obrázek užší než `need`) – Python slice pak tiše ořízne, C# musí totéž (clamp jako slice).

## 7. own_alpha
- `bilinear(grid, w, h, W, H)`: středy pixelů, `fy = (Y+0.5)*h/H - 0.5`, `y0 = floor(fy)`, okraje **opakují** (`% h`
  s Python modulo – záporné → kladné). Výsledek float.
- Alfa do PNG: `int(round(v))` (banker's), clamp 0..255; `sklo` → `255 - v`.

## 8. pbrtool → `Imaging.Pbr`
Port = **převzetí kódu** `pbrtool.cs` (1107 řádků) beze změny algoritmu; mění se jen namespace, vstup/výstup přes API
(pole bajtů místo cest) a CLI obal pro `al`. Příkazy používané povrchy: `own`, `self`, `planks`, `bake`, `setalpha`,
`vtf`. Ostatní (`to8`, `normgloss`, `mask`, `fillblack`, `stats`, `text`) převzít také (levné, stejný soubor).

Argumenty, jak je volá own_surface ([own-surface.md](own-surface.md)):
`own <in> <out> <W> <H> [mean=r,g,b] [meanrect=x0,y0,x1,y1] [padbottom=N] [padright=N] [stretch=1] [remapy=…] [bandmean=…] [grid=…] [gridx=…] [liny=…] [blendx=N] [crop=x0,y0,x1,y1]`,
`self <color> <normal> <rough> [blur=N] [sila=F]`, `planks <color> <out>`, `bake <color> <normal> - <out> <shade>`,
`setalpha <in> <out> <0-255>`, `vtf <in> <out.vtf> dxt1|dxt5 [normal|color] [maxw]`.

VTF zápis (`Vtf.Write`): 7.2, hlavička 80 B, flags `0x2000` EIGHTBITALPHA (DXT5) | `0x80` NORMAL (pozn.: `srclib.VTF_FLAGS` má pro NORMAL chybně 0x800000 – jen výpis),
reflectivity = barva posledního mipu (1×1) v pořadí B,G,R → (sr, sg, sb), bumpscale 1.0, low-res DXT1 = první mip ≤ 16×16,
mipy průměr 2×2 (celočíselné `/4`), normály renormalizované (`Math.Round` banker's), DXT range-fit s inset.

**Rizika bajtové parity při přechodu .NET Framework 4 → .NET 10** (ověřit paritními testy F4 na korpusu `own\`):
- `Math.Pow/Exp/Log/Sqrt` – jiné CRT (msvcr → ucrt), možné rozdíly v posledním bitu → jiný bajt po `(int)`/`Round`.
  Při rozdílu: najít operaci, případně vlastní deterministická implementace.
- Převod `double → int` mimo rozsah / NaN: .NET Framework vrací `int.MinValue`, .NET 9+ na x64 **saturuje**. Hledat
  `(int)` u hodnot, které mohou přetéct.
- `Parallel.For` pbrtool nepoužívá (ověřeno grep), `Random(7)` jen ve `fillblack` – stejný algoritmus `System.Random(seed)`
  v .NET 10 zachován (legacy seeded implementace).
- `float` vs `double`: kód používá `double`, JIT x64 SSE2 v obou runtime.

**Kultura ve výpisech [ověřeno korpusem 12. 11.]:** argumenty pbrtool parsuje `InvariantCulture` (kromě `float.Parse`
v příkazu `text` – nepoužívá se), ale **výpisy** (`Console.WriteLine` s `{0:0.000}`, `x{0:0.00}` …) formátuje aktuální
kulturou systému → na tomto PC `cs-CZ` s desetinnou čárkou: `barva x 0,819 0,852 0,888 (RGB)`, `usek 0-224 -> 0-220: x0,98`.
Výpisy končí v `zpracovani_<stem>.log`. Port: formátovat výpisy **explicitně `cs-CZ`** (parita logů nezávisle na
kultuře procesu/testu), parsování dál invariantní. Test pod `de-AT` i `en-US` musí dát stejný log.
