"""Priprava obrazku generatoru na bezesvou dlazdici (6. 11.) – drive rucni skripty ve scratchpadu (molo woodfloor008a,
prkno woodboard01a).
  1. vyrez --crop=x0,y0,x1,y1 (px puvodniho obrazku) – napr. aby spara mezi prkny padla PRESNE na okraj dlazdice
  2. prolnuti okraju: vodorovne ox px, svisle oy px (linearni prechod; vystup je o ox/oy mensi a navazuje dokola)
Pozor: v pasu prolnuti (ox/oy px u okraje) nesmi byt spara ani spoj – rozmazal by se (zvolit vyrez jinak).
Pouziti: python tile_prep.py <in.png> <out.png> [--crop=x0,y0,x1,y1|auto] [--ox=128] [--oy=96]
  --crop=auto: vyrez podle spar prken (auto_crop), prolnuti 96 px kolmo na spary (ox/oy se ignoruji)
Volano z own_surface.py (--prolnutx / --prolnuty).
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import vtf2png  # noqa: E402


def prep(src, out, crop=None, ox=0, oy=0):
    w, h, rgb = vtf2png.read_png_any(src)[:3]
    x0, y0, x1, y1 = crop or (0, 0, w, h)
    rows = [bytearray(rgb[y][x0 * 3:x1 * 3]) for y in range(y0, y1)]
    w, h = x1 - x0, y1 - y0
    if ox:
        W = w - ox
        for r in rows:
            for x in range(ox):
                a = (x + 0.5) / ox
                for c in range(3):
                    r[x * 3 + c] = int(round(a * r[x * 3 + c] + (1 - a) * r[(W + x) * 3 + c]))
            del r[W * 3:]
        w = W
    if oy:
        H = h - oy
        for y in range(oy):
            a = (y + 0.5) / oy
            t, b = rows[y], rows[H + y]
            rows[y] = bytearray(int(round(a * t[i] + (1 - a) * b[i])) for i in range(len(t)))
        rows = rows[:H]
        h = H
    vtf2png.write_png(out, w, h, [bytes(r) for r in rows])
    return w, h


def repeat(src, out, n):
    """(6. 11., cesta gravelpath01a) bezesvou dlazdici zopakovat n x n – prekryv natahuje CELOU texturu pres svuj
    ctyruhelnik (~300-430 j), jeden obrazek generatoru = kaminky 2x vetsi nez HL2; meritko VMT u obtisku nejde."""
    w, h, rgb = vtf2png.read_png_any(src)[:3]
    rows = [bytes(rgb[y][:w * 3]) * n for y in range(h)] * n
    vtf2png.write_png(out, w * n, h * n, rows)
    return w * n, h * n


def auto_crop(src, ov=96):
    """(6. 11.) Vyrez prken/dlazby automaticky: osa spar = profil (sloupcu/radku) s hlubsimi minimy; levy okraj
    vyrezu = prvni spara, pravy = konec obrazku (nebo posledni spara, aby sirka + ov <= vyska); druha osa na stred
    o ov delsi (prolnuti). Overeno na molu wood_floor_008a_02: 141,23,1254,1232 = rucni vyrez.
    Vraci (crop, osa) – osa "x" = spary svisle (prolnout svisle = --prolnuty), "y" = vodorovne (--prolnutx)."""
    w, h, rgb = vtf2png.read_png_any(src)[:3]
    col = [0.0] * w
    for y in range(0, h, 2):
        r = rgb[y]
        for x in range(0, w):
            col[x] += r[x * 3] + r[x * 3 + 1] + r[x * 3 + 2]

    def gaps(pr, n):
        m = sum(pr) / float(n)
        sm = [sum(pr[max(0, i - 2):i + 3]) / float(len(pr[max(0, i - 2):i + 3])) for i in range(n)]
        g = [i for i in range(2, n - 2) if sm[i] <= min(sm[max(0, i - 12):i + 13]) and sm[i] < 0.8 * m]
        depth = sum(1 - sm[i] / m for i in g)
        return g, depth
    gx, dx = gaps(col, w)
    row = [float(sum(rgb[y][0::6])) for y in range(h)]   # profil radku: kazdy 2. pixel (kanal R)
    gy, dy = gaps(row, h)
    axis = "x" if dx >= dy else "y"
    g, n, m = (gx, w, h) if axis == "x" else (gy, h, w)
    if not g:
        raise SystemExit("tile_prep: spary nenalezeny")
    a0 = g[0]
    a1 = n if n - a0 + ov <= m else max([x for x in g if x - a0 + ov <= m] or [a0 + m - ov])
    need = a1 - a0 + ov
    b0 = (m - need + 1) // 2
    crop = (a0, b0, a1, b0 + need) if axis == "x" else (b0, a0, b0 + need, a1)
    print("auto vyrez: spary %s %s -> %s" % (axis, g, list(crop)))
    return list(crop), axis


def main():
    a = sys.argv[1:]
    args = [x for x in a if not x.startswith("--")]
    o = {x[2:].split("=", 1)[0]: x.split("=", 1)[1] for x in a if x.startswith("--") and "=" in x}
    if o.get("crop") == "auto":
        crop, axis = auto_crop(args[0])
        print("%dx%d" % prep(args[0], args[1], crop, 96 if axis == "y" else 0, 96 if axis == "x" else 0))
        return
    crop = [int(v) for v in o["crop"].split(",")] if "crop" in o else None
    print("%dx%d" % prep(args[0], args[1], crop, int(o.get("ox", 0)), int(o.get("oy", 0))))


if __name__ == "__main__":
    main()
