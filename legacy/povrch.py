"""Proces noveho povrchu od vzorku ve hre az po nasazeni (6. 11.).

Ve hre: F7 (0_fixes/cfg/autoexec.cfg) = echo ##POVRCH## ; getpos ; mat_crosshair ; jpeg
  python povrch.py watch      -> hlida console.log a surfaces\\ (bezi na pozadi, Ctrl+C konec)
  python povrch.py once       -> zpracuje nove vzorky F7 jednou (bez hlidani)
  python povrch.py ukol <material> [--mapa=d2_coast_07]   -> ukol rucne (bez vzorku)

Kazdy vzorek F7 -> slozka C:\\addonlab\\povrchy\\<material>\\:
  prompt.txt   navrh promptu (cesky) + co prilozit + nazev souboru + prikaz zpracovani
  hl2.png     original HL2 (PRILOZIT do generatoru jako referenci rozvrzeni), hra.png = co je ve hre ted
  screen.jpg  screenshot z F7, ukol.json = data (mapa, pozice, paprsek, rozbor textury, prikaz)
Paprsek z oka po plochach mapy (vcetne func_breakable apod.) + modely: mat_crosshair casto vrati zed ZA malou
plochou (okenice 6. 11.) -> v prompt.txt je seznam zasahu a navrh je pro nejblizsi plochu (kdyz se lisi, oba).
Obrazek ulozeny do surfaces\\ jako <nazev>_NN.png (nazev z prompt.txt) -> own_surface s pripravenymi volbami
(zabehnuty recept: prkna = --crop=auto --normala=planks --relief --meritko --odraz) -> nahled novy.png do slozky
ukolu -> nasazeni (--nasad) hned, nebo az se hra zavre. Udalosti na stdout radky "POVRCH: ..." (pro Monitor).
"""
import json
import math
import os
import re
import struct
import subprocess
import sys
import time

# (12. 11.) presunuto do app\\legacy: sdilene knihovny (srclib, vtf2png, ai_package) a nastroje zustavaji v tools\\
LAB = r"C:\addonlab"
sys.path.insert(0, os.path.join(LAB, "tools"))
import srclib  # noqa: E402
import vtf2png  # noqa: E402
import ai_package  # noqa: E402
import deploy_lock  # noqa: E402

ROOT = LAB   # tools\\, out\\, measure\\, surfaces\\ (sdilene)
APPDATA = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "data")
LOG = os.path.join(srclib.MOD, "console.log")
SHOTS = os.path.join(srclib.MOD, "screenshots")
UKOLY = os.path.join(APPDATA, "povrchy")
SURF = os.path.join(ROOT, "surfaces")
STATE = os.path.join(APPDATA, "povrch_state.json")
PY = sys.executable
MARK = "##POVRCH##"
EYE = 64.0

FS = BASE = None


def fs():
    global FS, BASE
    if FS is None:
        FS = srclib.FileSystem([srclib.Source(a, "dir", os.path.join(srclib.CUSTOM, a)) for a in srclib.custom_addons()]
                               + srclib.base_sources())
        BASE = srclib.FileSystem(srclib.base_sources())
    return FS, BASE


def say(*a):
    print("POVRCH:", *a, flush=True)


def game_running():
    try:
        out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq hl2.exe"], capture_output=True, text=True).stdout
        return "hl2.exe" in out.lower()
    except OSError:
        return False


# ------------------------------------------------------------------ vzorky z logu
def read_log():
    try:
        return open(LOG, encoding="latin-1", errors="replace").read().splitlines()
    except OSError:
        return []


def samples_from(lines, start):
    """Vzorky F7 od radku start: znacka, pak setpos;setang a hit material (do 12 radku)."""
    maps, out = [], []
    for i, l in enumerate(lines):
        m = re.search(r"Loading game from //MOD/save/(\w+)\.HL1", l) or re.search(r"^\s*map\s+(\w+)\s*$", l) \
            or re.search(r"^Map:\s*(\w+)", l)
        if m:
            maps.append(m.group(1).lower())
        if i < start or MARK not in l:
            continue
        ev = {"line": i, "maps": list(dict.fromkeys(reversed(maps)))}
        for l2 in lines[i:i + 13]:  # (13. 11.) i radek znacky – setpos se do logu nekdy zapise hned za ni
            m = re.search(r"setpos (-?[\d.]+) (-?[\d.]+) (-?[\d.]+)", l2)
            if m and "pos" not in ev:
                ev["pos"] = [float(m.group(k)) for k in (1, 2, 3)]
            m = re.search(r"setang (-?[\d.]+) (-?[\d.]+) (-?[\d.]+)", l2)
            if m and "ang" not in ev:
                ev["ang"] = [float(m.group(k)) for k in (1, 2, 3)]
            m = re.search(r'hit material "([^"]+)"', l2)
            if m and "material" not in ev:
                ev["material"] = m.group(1)
            m = re.search(r"Wrote '?([^' ]+\.jpg)", l2) or re.search(r"screenshots[/\\](\S+\.jpg)", l2)
            if m and "shot" not in ev:
                ev["shot"] = os.path.basename(m.group(1))
        if "pos" in ev and "material" in ev:
            out.append(ev)
    return out


def base_material(mat):
    m = re.match(r"maps/([^/]+)/(.+?)(_-?\d+_-?\d+_-?\d+)?$", mat.lower())
    return (m.group(2), m.group(1)) if m else (mat.lower(), None)


def map_bsp(mp):
    F, B = fs()
    r = "maps/%s.bsp" % mp
    w = F.winner(r) or B.winner(r)
    return w.read(r) if w else None


def pick_map(ev):
    mat, mp = base_material(ev["material"])
    if mp:
        return mp
    for c in ev["maps"]:
        raw = map_bsp(c)
        if raw and mat.encode("latin-1") in raw.lower():
            return c
    return ev["maps"][0] if ev["maps"] else None


# ------------------------------------------------------------------ paprsek po plochach mapy
def lump(raw, i):
    o, l = struct.unpack_from("<ii", raw, 8 + i * 16)
    return raw[o:o + l]


SKIP_FLAGS = 0x80 | 0x100 | 0x200   # nodraw, hint, skip


_faces = {}


def map_faces(raw):
    """Plochy mapy (svet i brush entity, bez nodraw/hint/skip): (normala, dist, body, material); cache posledni mapy."""
    k = id(raw)
    if k in _faces:
        return _faces[k]
    verts, edges, se, ti, td, sd, st, pl = (lump(raw, i) for i in (3, 12, 13, 6, 2, 43, 44, 1))
    fc = lump(raw, 7)
    if len(lump(raw, 58)) > len(fc):   # HDR plochy (lump 58) jsou u map s HDR uplnejsi
        fc = lump(raw, 58)
    res = []
    for f in range(len(fc) // 56):
        pn, side, _on, fe, ne, tinf = struct.unpack_from("<HbbiHh", fc, f * 56)
        if tinf < 0:
            continue
        flags, tdi = struct.unpack_from("<ii", ti, tinf * 72 + 64)
        if flags & SKIP_FLAGS:
            continue
        nx, ny, nz, dist = struct.unpack_from("<4f", pl, pn * 20)
        if side:
            nx, ny, nz, dist = -nx, -ny, -nz, -dist
        pts = []
        for k2 in range(ne):
            e = struct.unpack_from("<i", se, (fe + k2) * 4)[0]
            vi = struct.unpack_from("<HH", edges, abs(e) * 4)[0 if e >= 0 else 1]
            pts.append(struct.unpack_from("<3f", verts, vi * 12))
        so = struct.unpack_from("<i", st, struct.unpack_from("<i", td, tdi * 32 + 12)[0] * 4)[0]
        mat = base_material(sd[so:sd.index(b"\0", so)].decode("latin-1"))[0]
        res.append(((nx, ny, nz), dist, pts, mat))
    _faces.clear()
    _faces[k] = res
    return res


def face_ray(raw, eye, d, maxd=3000.0):
    """Plochy protnute paprskem, od nejblizsi: (vzdalenost, material, normala)."""
    hits = []
    for (nx, ny, nz), dist, pts, mat in map_faces(raw):
        den = nx * d[0] + ny * d[1] + nz * d[2]
        if den >= -1e-6:          # jen plochy otocene k hraci
            continue
        t = (dist - (nx * eye[0] + ny * eye[1] + nz * eye[2])) / den
        if t < 0 or t > maxd:
            continue
        p = (eye[0] + d[0] * t, eye[1] + d[1] * t, eye[2] + d[2] * t)
        ne, inside, sgn = len(pts), True, 0
        for k in range(ne):
            a, b = pts[k], pts[(k + 1) % ne]
            u = (b[0] - a[0], b[1] - a[1], b[2] - a[2])
            v = (p[0] - a[0], p[1] - a[1], p[2] - a[2])
            s = (u[1] * v[2] - u[2] * v[1]) * nx + (u[2] * v[0] - u[0] * v[2]) * ny + (u[0] * v[1] - u[1] * v[0]) * nz
            if abs(s) < 1e-3:
                continue
            if sgn == 0:
                sgn = 1 if s > 0 else -1
            elif (s > 0) != (sgn > 0):
                inside = False
                break
        if inside:
            hits.append((round(t, 1), mat, (round(nx, 2), round(ny, 2), round(nz, 2))))
    hits.sort()
    return hits


def overlays_at(raw, p, tol=16.0):
    """Materialy prekryvu (info_overlay, lump 45, doverlay_t 352 B), jejichz ctyruhelnik obsahuje bod p (rovina do
    tol j). UV body jsou 2D v bazi prekryvu (x, y; z nese bazi U), stred = vecOrigin, normala = vecBasisNormal."""
    ov, ti, td, sd, st = lump(raw, 45), lump(raw, 6), lump(raw, 2), lump(raw, 43), lump(raw, 44)
    res = []
    for i in range(len(ov) // 352):
        o = i * 352
        tinf = struct.unpack_from("<h", ov, o + 4)[0]
        uvp = [struct.unpack_from("<3f", ov, o + 280 + k * 12) for k in range(4)]
        org = struct.unpack_from("<3f", ov, o + 328)
        nrm = struct.unpack_from("<3f", ov, o + 340)
        bu = (uvp[0][2], uvp[1][2], uvp[2][2])
        bv = (nrm[1] * bu[2] - nrm[2] * bu[1], nrm[2] * bu[0] - nrm[0] * bu[2], nrm[0] * bu[1] - nrm[1] * bu[0])
        rel = [p[k] - org[k] for k in range(3)]
        if abs(sum(rel[k] * nrm[k] for k in range(3))) > tol:
            continue
        x, y = sum(rel[k] * bu[k] for k in range(3)), sum(rel[k] * bv[k] for k in range(3))
        q = [(u[0], u[1]) for u in uvp]
        sg, inside = 0, True
        for k in range(4):
            a, b = q[k], q[(k + 1) % 4]
            c = (b[0] - a[0]) * (y - a[1]) - (b[1] - a[1]) * (x - a[0])
            if abs(c) < 1e-6:
                continue
            if sg == 0:
                sg = 1 if c > 0 else -1
            elif (c > 0) != (sg > 0):
                inside = False
                break
        if inside:
            tdi = struct.unpack_from("<i", ti, tinf * 72 + 68)[0]
            so = struct.unpack_from("<i", st, struct.unpack_from("<i", td, tdi * 32 + 12)[0] * 4)[0]
            m = sd[so:sd.index(b"\0", so)].decode("latin-1").lower()
            if m not in res:
                res.append(m)
    return res


def cone(raw, eye, ang, steps=(3, 6, 10)):
    """Zasahy stredoveho paprsku + materialy prvnich zasahu v kuzelu kolem zamerovace (+-3, 6 a 10 stupnu):
    mat_crosshair i presny smer casto minou malou plochu (okenice 6. 11. – zamer 30 j nad ni)."""
    center = [h for h in face_ray(raw, eye, view_dir(ang)) if not h[1].startswith("tools/")]
    near = {}
    for st_ in steps:
        for k in range(8):
            a = math.radians(45 * k)
            h = [x for x in face_ray(raw, eye, view_dir((ang[0] + st_ * math.sin(a), ang[1] + st_ * math.cos(a))))
                 if not x[1].startswith("tools/")]
            if h:
                near.setdefault(h[0][1], h[0])
    return center, near


def view_dir(ang):
    p, y = math.radians(ang[0]), math.radians(ang[1])
    return (math.cos(p) * math.cos(y), math.cos(p) * math.sin(y), -math.sin(p))


# ------------------------------------------------------------------ rozbor materialu
SLOVA = [  # (cast nazvu, cesky popis) – prvni shoda
    ("shutter", "zavřená dvoukřídlá dřevěná okenice s vodorovnými žaluziovými lamelami"),
    ("woodboard", "zabedněné okno: hrubá prkna přibitá přes otvor"),
    ("floor", "podlaha"), ("stair", "schody"), ("step", "schodiště"), ("roof", "střecha"), ("ceiling", "strop"),
    ("door", "dveře"), ("window", "okno"), ("trim", "římsa / lemování"), ("tile", "dlažba / obklad z dlaždic"),
    ("wall", "zeď"), ("fence", "plot"), ("pipe", "potrubí"), ("plank", "prkna"), ("board", "prkna"),
    ("crate", "bedna"), ("sidewalk", "chodník"), ("road", "silnice"), ("ground", "terén"),
]
KAT = {  # kategorie podle cesty/surfaceprop -> (material cesky, zvetrani, negativ navic)
    "wood": ("dřevo", "dřevo vybledlé do šedohnědé, popraskané podél vláken, zbytky původní barvy se olupují, "
             "rezavé hřebíky se skvrnami, nečistota v mezerách, místy lišejník",
             "nové nebo lakované dřevo, čerstvý nátěr"),
    "concrete": ("beton", "beton se skvrnami od zatékající vody, jemné praskliny, odštípnuté hrany, prach a nečistota "
                 "v pórech, místy mech u spár", "čistý nový beton, leštěný povrch"),
    "plaster": ("omítka", "omítka se skvrnami od vody a plísně, praskliny, místy opadaná až na zdivo, vybledlý nátěr",
                "čerstvě natřená zeď, lesklá barva"),
    "brick": ("cihly", "cihly s vydrolenou maltou, výkvěty solí, saze a skvrny od vody, odštípnuté hrany",
              "nové cihly, čistá malta"),
    "metal": ("kov", "kov s rzí a odlupujícím se nátěrem, šmouhy od rzi stékající dolů, důlky a oděrky",
              "nový lesklý kov, chrom"),
    "stone": ("kámen", "kámen s lišejníkem a mechem ve spárách, ohlazené a odštípnuté hrany, skvrny od vody",
              "nový leštěný kámen"),
    "tile": ("dlažba", "dlaždice popraskané, některé chybí nebo jsou uvolněné, špína a mech ve spárách, matný povrch",
             "nové lesklé dlaždice"),
    "dirt": ("hlína / štěrk", "suchá udusaná hlina s kamínky, kořínky a suchou trávou", "tráva, zeleň"),
}


def category(mat, sprop):
    for k in ("wood", "concrete", "plaster", "brick", "metal", "stone", "tile", "dirt"):
        if mat.startswith(k + "/") or k in (sprop or "").lower():
            return k
    if "gravel" in mat or "gravel" in (sprop or ""):
        return "dirt"
    if "rock" in mat or "cobble" in mat:
        return "stone"
    return None


def analyze(mat):
    F, B = fs()
    v = "materials/%s.vmt" % mat
    w = B.winner(v) or F.winner(v)
    r = {"material": mat}
    if not w:
        r["chyba"] = "VMT nenalezen"
        return r
    txt = srclib.decode_text(w.read(v))
    def key(k):
        m = re.search(r'(?im)^\s*"?%s"?\s+"?([^"\r\n]+?)"?\s*(//.*)?$' % re.escape(k), txt)
        return m.group(1).strip().replace("\\", "/").lower() if m else None
    r.update(shader=(re.match(r'\s*"?(\w+)', txt) or [None, None])[1], basetex=key("$basetexture"),
             basetex2=key("$basetexture2"), bump=key("$bumpmap"), surfaceprop=key("$surfaceprop"), keywords=key("%keywords"),
             alphamask=bool(key("$basealphaenvmapmask")), translucent=bool(key("$translucent") or key("$alphatest")))
    if not r["basetex"]:
        return r
    t = "materials/%s.vtf" % r["basetex"]
    o = B.winner(t)
    g = F.winner(t)
    r["hra"] = g.label if g else None
    if g:
        gi = srclib.vtf_info(g.read_head(t, 96))
        r["hra_rozmer"] = [gi["w"], gi["h"]]
        # meritko ve hre (vitezny VMT: $basetexturetransform scale / $texscale) – velikost ve svete = sirka / meritko
        gv = F.winner(v)
        gt = srclib.decode_text(gv.read(v)) if gv else ""
        m = re.search(r'(?i)\$basetexturetransform"?\s+"[^"]*scale\s+([\d.]+)', gt) or \
            re.search(r'(?i)"?\$texscale"?\s+"?([\d.]+)', gt)
        r["hra_meritko"] = float(m.group(1)) if m else 1.0
    if not o:
        return r
    data = o.read(t)
    ow, oh, rows, _ = vtf2png.decode(data, 4096)
    r["hl2_rozmer"] = [ow, oh]
    # vyuzita oblast (zbytek cerny = nepouzita cast textury HL2, napr. okenice 172/256)
    x0, y0, x1, y1 = ow, oh, 0, 0
    for y in range(oh):
        row = rows[y]
        for x in range(ow):
            if row[x * 3] + row[x * 3 + 1] + row[x * 3 + 2] > 24:
                x0, y0, x1, y1 = min(x0, x), min(y0, y), max(x1, x + 1), max(y1, y + 1)
    if x1 <= x0:
        x0, y0, x1, y1 = 0, 0, ow, oh
    if (x1 - x0) > 0.92 * ow:
        x0, x1 = 0, ow
    if (y1 - y0) > 0.92 * oh:
        y0, y1 = 0, oh
    r["vyuzito"] = [x0, y0, x1, y1]
    lum = lambda y, x: rows[y][x * 3] + rows[y][x * 3 + 1] + rows[y][x * 3 + 2]
    # bezesvost: rozdil protilehlych okraju proti rozdilu sousednich sloupcu
    def edge(a, b, n, f):
        return sum(abs(f(i, a) - f(i, b)) for i in range(n)) / float(max(1, n))
    if (x0, y0, x1, y1) == (0, 0, ow, oh):
        ex = edge(0, ow - 1, oh, lambda i, x: lum(i, x)) / max(1.0, edge(0, 1, oh, lambda i, x: lum(i, x)))
        ey = edge(0, oh - 1, ow, lambda i, y: lum(y, i)) / max(1.0, edge(0, 1, ow, lambda i, y: lum(y, i)))
        r["bezesva"] = bool(ex < 2.5 and ey < 2.5)
        if (ex < 2.5) != (ey < 2.5) and ow == oh and not mat.startswith("props/"):
            # (13. 11.) bezesva jen jednim smerem (utes cliffface001a: L/P navazuje, nahore trava, dole sut);
            # jen ctverec – pasy 4:1 a cedule maji vlastni postup (lessons/surfaces.md), prolnuti by rozbilo rozvrzeni
            r["bezesva_smer"] = "x" if ex < 2.5 else "y"
    else:
        r["bezesva"] = False
    # smer struktury: energie gradientu x vs y ve vyuzite oblasti
    gx = gy = 0.0
    for y in range(y0 + 1, y1 - 1, 2):
        for x in range(x0 + 1, x1 - 1, 2):
            gx += abs(lum(y, x + 1) - lum(y, x - 1))
            gy += abs(lum(y + 1, x) - lum(y - 1, x))
    r["struktura"] = "vodorovna" if gy > 1.3 * gx else "svisla" if gx > 1.3 * gy else "bez smeru"
    r["alfa"] = bool(ai_package.decode_alpha(data))
    return r


def ratio(w, h):
    best = min(((abs(w / float(h) - a / float(b)), a, b) for a in range(1, 6) for b in range(1, 6)))
    return "%d:%d" % (best[1], best[2])


def recipe(a, normal_z):
    """Volby own_surface z rozboru (zabehnute recepty, lessons/surfaces.md)."""
    ow, oh = a["hl2_rozmer"]
    r = max(1, 2048 // max(ow, oh))
    x0, y0, x1, y1 = a["vyuzito"]
    o = []
    if x1 - x0 < ow:
        o.append("--sirka=%d" % ((x1 - x0) * r))
    if y1 - y0 < oh:
        o.append("--vyska=%d" % ((y1 - y0) * r))
    if (x0, y0, x1, y1) != (0, 0, ow, oh):
        o += ["--oblast=%d,%d,%d,%d" % (x0, y0, x1, y1), "--stretch=1"]
    kat = category(a["material"], a.get("surfaceprop"))
    floor = normal_z is not None and normal_z > 0.7
    planks = kat == "wood" and (floor or re.search(r"floor|plank|board", a["material"])) and o == []
    # meritko = stejna velikost ve svete jako TED ve hre (molo: 1024 + $texscale 4 -> 2048 + 8, ne HL2 4)
    if a.get("hra_rozmer"):
        k = 2048.0 * a.get("hra_meritko", 1.0) / a["hra_rozmer"][0]
        k = int(round(k)) if abs(k - round(k)) < 0.05 else round(k, 2)
    else:
        k = r
    if planks:
        o += ["--crop=auto", "--normala=planks", "--relief=0.35"]
        if a.get("bump"):
            o += ["--meritko=%s" % k, "--odraz=pbr_surfaces/cube_uvnitr,0.08"]
    elif a.get("bump") and floor and kat != "dirt":   # suchy strk/hlina bez odrazu
        o += ["--meritko=%s" % k, "--odraz=pbr_surfaces/cube_uvnitr,0.06"]
    zrnity = re.search(r"gravel|dirt|ground|rock|stone|sand|concrete|asphalt|cobble", a["material"])
    if a.get("bump") and not planks and kat in ("dirt", "stone", "concrete", "tile", None) and zrnity:
        o.append("--normala=hladka")   # (6. 11.) zrnity povrch: normala z jasu = sum -> kosticky (strk)
    if a["material"].startswith(("overlays/", "decals/")) and a.get("alfa"):
        o.append("--alfa=hl2")   # (6. 11.) prekryv: pruhlednost okraju z HL2 (rozvrzeni obrazku musi sedet)
        if zrnity:
            # (6. 11., cesta gravelpath01a) prekryv natahuje celou texturu pres ~300-430 j -> kaminky 2x vetsi;
            # bezesva dlazdice 2x2 uvnitr textury (meritko VMT u obtisku nejde)
            o += ["--prolnutx=96", "--prolnuty=96", "--opakovat=2"]
    smer = a.get("bezesva_smer")
    if smer and not planks and not any(x.startswith("--prolnut") for x in o):
        # (13. 11.) generator bezesvy obraz neudela -> navazujici smer prolnout pri zpracovani
        o.append("--prolnut%s=96" % smer)
    return o, kat, floor, planks


_rez = None


def rezerva(mat):
    """Kandidati z rezervy addonu (out/rezerva/*.json, tools/rezerva.py) – pravidlo: povrch nejdriv hledat v addonech."""
    global _rez
    if _rez is None:
        _rez = {}
        import glob
        for p in glob.glob(os.path.join(ROOT, "out", "rezerva", "*.json")):
            wid = os.path.splitext(os.path.basename(p))[0]
            def walk(o):
                if isinstance(o, dict):
                    if "material" in o and "verdict" in o:
                        _rez.setdefault(o["material"], []).append(dict(o, id=wid))
                    else:
                        for v in o.values():
                            walk(v)
                elif isinstance(o, list):
                    for x in o:
                        walk(x)
            try:
                walk(json.load(open(p, encoding="utf-8")))
            except ValueError:
                pass
    return _rez.get(mat, [])


def prompt_text(a, kat, floor, planks, hits):
    x0, y0, x1, y1 = a["vyuzito"]
    pom = ratio(x1 - x0, y1 - y0)
    name = a["material"].split("/")[-1]
    popis = next((c for k, c in SLOVA if k in name), None)
    kmat, zvetr, neg = KAT.get(kat, (None, "povrch poškozený počasím, skvrny od vody, prach a nečistota, vybledlé barvy",
                                     "nový čistý povrch"))
    obsah = " ".join(x for x in (popis, "(%s)" % kmat if kmat and popis else kmat) if x) or "[DOPLNIT: co je na hl2.png]"
    if floor and "podlaha" not in obsah:
        obsah += ", vodorovná plocha (podlaha / chodník)"
    smer = {"vodorovna": "hlavní linie (prkna, spáry, lamely) vedou vodorovně",
            "svisla": "hlavní linie (prkna, spáry, lamely) vedou svisle"}.get(a.get("struktura"))
    L = ["Fotorealistická textura, pohled %s (ortogonálně, bez perspektivy): %s. " % (
             "kolmo shora" if floor else "přesně zepředu", obsah)
         + "Vyplňuje celý obrázek od okraje k okraji, poměr stran %s%s." % (pom, " na výšku" if y1 - y0 > x1 - x0 else ""),
         "Rozvržení přesně podle přiloženého originálu (hl2.png): stejný počet a poloha prvků%s." % (
             "; " + smer if smer else "")]
    if planks:
        L.append("Prkna stejně široká jako na originálu, rovnoběžná; některá prkna v rámci obrázku nastavená ze dvou "
                 "kusů (spoj na řadě hřebíků), aby nevznikal dojem nekonečných prken; spáry mezi prkny tmavé a zřetelné.")
    if a["material"].startswith(("overlays/", "decals/")):
        # (6. 11.) tvar/pruhlednost prekryvu se bere z alfy HL2 (--alfa=hl2) -> generator ma jen vyplnit celou plochu;
        # kdyz kresli tvar s pozadim, prosvitne pozadi na okrajich
        L.append("Je to překryv položený přes jiný povrch, tvar a průhledné okraje se převezmou z originálu: "
                 "povrch vyplní CELÝ obrázek od okraje k okraji, bez pozadí, bez okolí, bez vybledlých okrajů a bez děr.")
    elif a.get("bezesva"):
        L.append("Textura musí být bezešvá – navazovat na všech okrajích (opakuje se).")
    elif a.get("bezesva_smer") == "x":
        L.append("Levý a pravý okraj musí plynule navazovat (textura se opakuje vodorovně), horní a dolní okraj ne.")
    elif a.get("bezesva_smer") == "y":
        L.append("Horní a dolní okraj musí plynule navazovat (textura se opakuje svisle), levý a pravý okraj ne.")
    L.append("Postapokalyptický svět, 20 let bez údržby: %s." % zvetr)
    L.append("Rovnoměrné rozptýlené světlo jako pod zataženou oblohou, bez vrženého stínu, bez odlesků, bez laku a lesku. "
             "Vysoká kvalita a vysoké rozlišení – aspoň 2K (2048 px na kratší straně), ostré detaily i při zvětšení na 100 %, bez šumu a bez kompresních artefaktů.")
    negs = "%s, lesk, perspektiva, okolní scéna, rozmazání, nízké rozlišení, kompresní artefakty, text, vodoznak, osvětlení s ostrými stíny" % neg
    return "\n".join(L), negs, pom


def make_task(ev):
    mat0, _ = base_material(ev["material"])
    mp = pick_map(ev)
    raw = map_bsp(mp) if mp else None
    eye = (ev["pos"][0], ev["pos"][1], ev["pos"][2] + EYE)
    hits, okoli = [], []
    if raw and ev.get("ang"):
        center, near = cone(raw, eye, ev["ang"])
        seen = set()
        for t, m, n in center:
            if m not in seen:
                seen.add(m)
                hits.append({"vzdalenost": t, "material": m, "normala": n})
            if len(hits) >= 4:
                break
        okoli = [{"vzdalenost": t, "material": m, "normala": n} for m, (t, _m, n) in near.items()
                 if m != (hits[0]["material"] if hits else None)]
    # hlavni = mat_crosshair (trasa enginu je presnejsi nez muj odhad vysky oka); ostatni jen vypsat + prikaz
    okoli = [h for h in hits + okoli if h["material"] != mat0]
    okoli = [h for i, h in enumerate(okoli) if h["material"] not in [x["material"] for x in okoli[:i]]]
    mats = [mat0]
    # (6. 11., cesta d2_coast_07) prekryvy info_overlay (lump 45) – kresli se PRES plochu, trasa i paprsek je minou:
    # kosticky na „strku“ = overlays/gravelpath01b (HL2 512 px natazena na 570 j). Bod zasahu uvnitr prekryvu ->
    # prekryv je hlavni ukol (je to, co hrac vidi), podklad druhy.
    prek = []
    if raw and hits and ev.get("ang"):
        dv = view_dir(ev["ang"])
        hp = [eye[i] + dv[i] * hits[0]["vzdalenost"] for i in range(3)]
        prek = overlays_at(raw, hp)
    if prek:
        say("PREKRYV nad %s: %s" % (mat0, ", ".join(prek)))
        mats = prek + [mat0]
    a0 = analyze(mat0)
    blend = (a0.get("shader") or "").lower() == "worldvertextransition" and a0.get("basetex2")
    if blend:   # (6. 11.) prolinaci material terenu = 2 textury -> 2 ukoly (kazda textura ma v HL2 svuj VMT)
        mats = prek + [a0["basetex"], a0["basetex2"]]
        say("%s je prolinaci (WorldVertexTransition): ukoly pro %s" % (mat0, " + ".join(mats)))
    # (6. 11., uzivatel) jeden vzorek = JEDNA slozka povrchy/<material pod zamerovacem>: prompt.txt se vsemi vrstvami
    # (prekryv, textury prolinani), obrazky hl2_<vrstva>.png / hra_<vrstva>.png, ukol_<vrstva>.json pro zpracovani.
    # Vrstva, ktera uz ma ukol (i v jine slozce), se nezaklada znovu – jen se k ni prida vzorek a screen.
    F, B = fs()
    d = os.path.join(UKOLY, mat0.replace("/", "_"))
    os.makedirs(d, exist_ok=True)
    if not ev.get("shot") and os.path.isdir(SHOTS):   # jpeg z F7: nejnovejsi screenshot do 2 min
        js = [os.path.join(SHOTS, f) for f in os.listdir(SHOTS) if f.lower().endswith(".jpg")]
        js = [j for j in js if time.time() - os.path.getmtime(j) < 120]
        if js:
            ev["shot"] = os.path.basename(max(js, key=os.path.getmtime))
    shot = os.path.join(SHOTS, ev["shot"]) if ev.get("shot") else None
    shot = shot if shot and os.path.exists(shot) else None
    vz = {"pos": ev["pos"], "ang": ev.get("ang"), "datum": time.strftime("%Y-%m-%d %H:%M:%S")}
    known = {u["material"]: pth for pth, u in tasks()}
    sections, nove, stare = [], [], []
    for mat in mats:
        a = analyze(mat)
        stem = re.sub(r"[^a-z0-9]+", "_", mat.split("/")[-1])
        if mat in known and ev.get("ang") is not None:
            # opakovany F7 / vrstva uz ma ukol: NEPREPISOVAT (prompt upresneny Claudem, stav) – jen vzorek + screen
            uj = known[mat]
            u = json.load(open(uj, encoding="utf-8"))
            u.setdefault("vzorky", []).append(vz)
            json.dump(u, open(uj, "w", encoding="utf-8"), indent=1, ensure_ascii=False)
            dd = os.path.dirname(uj)
            if shot:
                open(os.path.join(dd, "screen_%s.jpg" % time.strftime("%H%M%S")), "wb").write(open(shot, "rb").read())
            stare.append((mat, u.get("stav"), dd))
            continue
        nz = next((h["normala"][2] for h in hits + okoli if h["material"] == mat), None)
        if mat in prek and hits:
            nz = hits[0]["normala"][2]   # prekryv lezi na zasazene plose
        if a.get("basetex"):
            t = "materials/%s.vtf" % a["basetex"]
            for f, lab in ((B, "hl2"), (F, "hra")):
                w = f.winner(t)
                if w:
                    pw, ph, prow = vtf2png.decode(w.read(t), 1024)[:3]
                    vtf2png.write_png(os.path.join(d, "%s_%s.png" % (lab, stem)), pw, ph, prow)
        if "hl2_rozmer" not in a:
            say("%s: bez HL2 textury (%s) – rucne" % (mat, a.get("chyba", "?")))
            continue
        opts, kat, floor, planks = recipe(a, nz)
        txt, negs, pom = prompt_text(a, kat, floor, planks, hits)
        cmd = "own_surface.py surfaces/%s_01.png %s %s --nasad" % (stem, mat, " ".join(opts))
        if mat in prek:
            role = "PŘEKRYV (kreslí se přes podklad %s)" % mat0
        elif blend:
            role = "textura %d prolínacího %s" % (mats.index(mat) + 1 - len(prek), mat0)
        else:
            role = "povrch"
        u = {"material": mat, "mapa": mp, "role": role, "prolinaci": mat0 if blend else None, "pos": ev["pos"],
             "ang": ev.get("ang"), "crosshair": mat0, "paprsek": hits, "okoli": okoli, "rozbor": a, "volby": opts,
             "soubor": stem, "datum": time.strftime("%Y-%m-%d %H:%M"), "stav": "ceka na obrazek", "vzorky": [vz]}
        json.dump(u, open(os.path.join(d, "ukol_%s.json" % stem), "w", encoding="utf-8"), indent=1, ensure_ascii=False)
        x0, y0, x1, y1 = a["vyuzito"]
        rz = sorted(rezerva(mat), key=lambda x: (x.get("verdict") != "LEPSI", -(x.get("corr") or 0)))
        if rz:
            say("REZERVA %s: %s" % (mat, ", ".join("%s %s %.2f" % (x["id"], x.get("verdict"), x.get("corr") or 0)
                                               for x in rz[:3])))
        sec = ["=" * 70, "VRSTVA %d: %s – %s" % (len(sections) + 1, mat, role), "=" * 70, ""]
        if rz:
            sec += ["REZERVA (pravidlo: nejdřív addony – před generováním zkontrolovat):"] + [
                "  addon %s: %sx%s, %s (shoda s HL2 %s, zisk detailu %s) -> python tools\\install_rezerva.py %s "
                "hd_ab_rezerva_lepsi --material=%s" % (x["id"], x.get("w"), x.get("h"), x.get("verdict"),
                                                       x.get("corr"), x.get("gain"), x["id"], mat) for x in rz[:3]] + [""]
        sec += ["PROMPT", "", txt.replace("\n", "\n\n"), "", "Negativně: " + negs, "",
                "Přilož do generátoru: %s (rozvržení originálu)" % os.path.join(d, "hl2_%s.png" % stem),
                "Ve hře teď: %s" % os.path.join(d, "hra_%s.png" % stem),
                "Ulož jako: %s (poměr %s, aspoň 2048 px)" % (os.path.join(SURF, stem + "_01.png"), pom), "",
                "HL2 textura %dx%d, využito %d,%d–%d,%d, %s, struktura %s%s; ve hře teď %s %s" % (
                    a["hl2_rozmer"][0], a["hl2_rozmer"][1], x0, y0, x1, y1,
                    "bezešvá" if a["bezesva"] else {"x": "bezešvá jen vodorovně (L/P)", "y": "bezešvá jen svisle (H/D)"}.get(
                        a.get("bezesva_smer"), "není bezešvá"), a["struktura"],
                    ", normála" if a.get("bump") else "", a.get("hra"), a.get("hra_rozmer")),
                "Zpracování (spustí se samo, když hlídač běží): %s" % cmd, ""]
        sections.append(sec)
        nove.append(mat)
    if shot and (nove or not os.path.exists(os.path.join(d, "screen.jpg"))):
        open(os.path.join(d, "screen.jpg"), "wb").write(open(shot, "rb").read())
    for mat, st_, dd in stare:
        say("DALSI VZOREK %s (stav: %s) -> %s" % (mat, st_, dd))
    if not sections:
        return [d]
    n = len(sections)
    head = ["Vzorek: %s – mapa %s, %d %s" % (mat0, mp, n, "vrstva" if n == 1 else "vrstvy" if n < 5 else "vrstev"),
            "Pozice: setpos %.0f %.0f %.0f%s" % (tuple(ev["pos"]) + (
                ("; setang %.0f %.0f 0" % tuple(ev["ang"][:2])) if ev.get("ang") else "",)),
            "Screenshot: %s" % os.path.join(d, "screen.jpg")]
    if stare:
        head.append("Už rozpracované vrstvy (nový prompt se nedělá): " + ", ".join(
            "%s (%s, %s)" % (m, st_, dd) for m, st_, dd in stare))
    head.append("")
    tail = ["-" * 70,
            "Zásahy paprsku (od nejbližšího): " + (", ".join("%s (%.0f)" % (h["material"], h["vzdalenost"])
                                                           for h in hits) or "-"),
            "Jiné povrchy v okolí zaměřovače (±10°, pozor na malé plochy před zdí): "
            + (", ".join("%s (%.0f)" % (h["material"], h["vzdalenost"]) for h in okoli) or "nic jiného"),
            "Jiný povrch: python app\\legacy\\povrch.py ukol <material> --mapa=%s" % mp]
    pt = os.path.join(d, "prompt.txt")
    if os.path.exists(pt):
        # (6. 11.) slozka uz ma prompt (jine vrstvy, upresnene Claudem) -> nove vrstvy PRIDAT na konec, nic neprepsat
        old = open(pt, encoding="utf-8-sig").read().rstrip("\n").split("\n")
        k = len([l for l in old if l.startswith("VRSTVA ")])
        for sec in sections:
            k += 1
            sec[1] = re.sub(r"^VRSTVA \d+", "VRSTVA %d" % k, sec[1])
        add = ["", "#" * 70, "DALŠÍ VZOREK %s: " % time.strftime("%d. %m. %H:%M") + head[1]] + \
              [l for sec in sections for l in sec] + tail
        open(pt, "w", encoding="utf-8-sig", newline="\r\n").write("\n".join(old + add) + "\n")
    else:
        open(pt, "w", encoding="utf-8-sig", newline="\r\n").write(
            "\n".join(head + [l for sec in sections for l in sec] + tail) + "\n")
    say("UKOL %s (mapa %s, vrstvy: %s) -> %s" % (mat0, mp, ", ".join(nove), pt))
    return [d]


# ------------------------------------------------------------------ obrazky -> zpracovani
def tasks():
    res = []
    if os.path.isdir(UKOLY):
        for n in os.listdir(UKOLY):
            dd = os.path.join(UKOLY, n)
            if not os.path.isdir(dd):
                continue
            for f in sorted(os.listdir(dd)):
                if re.match(r"ukol(_.+)?\.json$", f):
                    p = os.path.join(dd, f)
                    res.append((p, json.load(open(p, encoding="utf-8"))))
    return res


def process_image(png, path, u):
    d = os.path.dirname(path)
    subprocess.run([PY, os.path.join(ROOT, "tools", "check_all.py"), "pred"], capture_output=True, cwd=ROOT)
    args = [PY, os.path.join(ROOT, "tools", "own_surface.py"), png, u["material"]] + u["volby"]
    say("zpracovavam %s -> %s" % (os.path.basename(png), u["material"]))
    r = subprocess.run(args, capture_output=True, text=True, cwd=ROOT)
    log = r.stdout + r.stderr
    lg = os.path.join(d, "zpracovani_%s.log" % u["soubor"])
    open(lg, "w", encoding="utf-8").write(log)
    if r.returncode:
        u["stav"] = "CHYBA zpracovani (%s)" % os.path.basename(lg)
        say("CHYBA %s – viz %s" % (u["material"], lg))
        return False
    F, B = fs()
    t = "materials/%s.vtf" % u["rozbor"]["basetex"]
    p = os.path.join(srclib.CUSTOM, "hd_aa_vlastni_povrchy", t.replace("/", os.sep))
    if os.path.exists(p):
        pw, ph, prow = vtf2png.decode(open(p, "rb").read(), 1024)[:3]
        vtf2png.write_png(os.path.join(d, "novy_%s.png" % u["soubor"]), pw, ph, prow)
    u["stav"] = "zdroj hotov, ceka na nasazeni"
    u["obrazek"] = os.path.basename(png)
    return True


def deploy(u):
    # (13. 11.) cela pipeline pod zamkem nasazeni (deploy_lock.py) – soubezne s aplikaci AddonLab se nenasazuje
    try:
        with deploy_lock.held("legacy"):
            return _deploy(u)
    except deploy_lock.Locked as e:
        return str(e)


def _deploy(u):
    py = PY
    steps = [[py, "tools/mask_audit.py"], [py, "tools/make_fixes.py"], [py, "tools/check_all.py", "po"],
             [py, "tools/vpk_build.py", "nasad", "--ok"]]
    last = ""
    for s in steps:
        r = subprocess.run(s, capture_output=True, text=True, cwd=ROOT)
        last = (r.stdout.strip().splitlines() or [""])[-1]
        if r.returncode:
            return "CHYBA %s: %s" % (s[1], last)
    lg = LOG
    if os.path.exists(lg):
        dst = os.path.join(ROOT, "measure", "povrch_%s.log" % time.strftime("%m%d_%H%M"))
        open(dst, "wb").write(open(lg, "rb").read())
        os.remove(lg)
    return last


def step(state):
    lines = read_log()
    # (6. 11.) vzdy znovu projit poslednich 30 radku: znacka F7 se muze PRILEPIT na uz precteny radek (F6 ent_dump
    # nekonci novym radkem: "ent_dump: no such entity##POVRCH##") a hit material prijde az pozdeji. Zpracovane
    # vzorky = radky znacek v state["hotove"]; log zkraceny/smazany -> od zacatku.
    if len(lines) < state.get("radek", 0):
        state["hotove"] = []
    hotove = set(state.setdefault("hotove", []))
    start = max(0, min(state.get("radek", 0), len(lines)) - 30)
    for ev in samples_from(lines, start):
        if ev["line"] in hotove:
            continue
        hotove.add(ev["line"])
        try:
            make_task(ev)
        except Exception as e:   # noqa: BLE001 – hlidac nesmi spadnout kvuli jednomu vzorku
            say("CHYBA vzorku %s: %r" % (ev.get("material"), e))
    state["hotove"] = sorted(x for x in hotove if x >= len(lines) - 200)
    state["radek"] = len(lines)
    seen = state.setdefault("obrazky", {})
    pending = []
    for path, u in tasks():
        for f in sorted(os.listdir(SURF)):
            if re.match(re.escape(u["soubor"]) + r"_\d+\.png$", f, re.I):
                full = os.path.join(SURF, f)
                k = "%s|%d" % (f, os.path.getmtime(full))
                if k not in seen and time.time() - os.path.getmtime(full) > 3:
                    seen[k] = u["material"]
                    if process_image(full, path, u):
                        pending.append(u["material"])
                    json.dump(u, open(path, "w", encoding="utf-8"), indent=1, ensure_ascii=False)
        if u.get("stav") == "zdroj hotov, ceka na nasazeni" and u["material"] not in pending:
            pending.append(u["material"])
    if pending:
        if game_running():
            if state.get("hlaseno") != pending:
                say("hotovo ve zdroji: %s – nasadim po zavreni hry" % ", ".join(pending))
                state["hlaseno"] = pending
        else:
            res = deploy(None)
            if res.startswith("NASAZENI BEZI"):   # (13. 11.) zamek drzi jiny proces -> zkusit v dalsim kroku
                if state.get("hlaseno") != [res]:
                    say(res)
                    state["hlaseno"] = [res]
                json.dump(state, open(STATE, "w", encoding="utf-8"), indent=1)
                return
            for path, u in tasks():
                if u["material"] in pending:
                    u["stav"] = "NASAZENO %s (%s)" % (time.strftime("%d. %m. %H:%M"), res)
                    json.dump(u, open(path, "w", encoding="utf-8"), indent=1, ensure_ascii=False)
            say("NASAZENO %s: %s" % (", ".join(pending), res))
            state.pop("hlaseno", None)
    json.dump(state, open(STATE, "w", encoding="utf-8"), indent=1)


def main():
    a = sys.argv[1:]
    state = json.load(open(STATE, encoding="utf-8")) if os.path.exists(STATE) else {}
    if not a or a[0] not in ("watch", "once", "ukol"):
        sys.exit(__doc__)
    if a[0] == "ukol":
        o = {x[2:].split("=", 1)[0]: x.split("=", 1)[1] for x in a if x.startswith("--") and "=" in x}
        make_task({"material": a[1], "pos": [0, 0, 0], "maps": [o["mapa"]] if "mapa" in o else []})
        return
    if a[0] == "once":
        step(state)
        return
    if "radek" not in state:
        L0 = read_log()   # stare vzorky nezpracovavat
        state["radek"], state["hotove"] = len(L0), [e["line"] for e in samples_from(L0, 0)]
    say("hlidam %s a %s (F7 ve hre)" % (LOG, SURF))
    while True:
        try:
            step(state)
        except Exception as e:   # noqa: BLE001
            say("CHYBA: %r" % e)
        time.sleep(2)


if __name__ == "__main__":
    main()
