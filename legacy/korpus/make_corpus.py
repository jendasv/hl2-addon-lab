"""Korpus paritnich testu (PLAN F0, §13) – Python orakulum nad realnymi daty, vystup mimo git do app\\parity\\.

  "C:\\Program Files\\LibreOffice\\program\\python.exe" app\\legacy\\korpus\\make_corpus.py [--out=<slozka>] [--casti=log,bsp,...]
  ... make_corpus.py --overit [--casti=...]     -> 2 behy (parity\\overeni_a, _b) + porovnani manifestu (DoD F0)

Casti: log, bsp, analyza, ukoly, obraz, own (own = desitky minut, vola pbrtool.exe a Upscayl).
Vychozi vystup: C:\\addonlab\\app\\parity\\korpus.

Sdilene nastroje (tools\\*.py) ani legacy\\povrch.py se NEMENI: tento skript je importuje a pro beh presmeruje jejich
globalni cesty (vystupni koren), zmrazi cas a vypne zapisy mimo korpus (srclib.preserve). Cte jen: hru (VPK),
C:\\addonlab\\custom_src, measure\\, surfaces\\, out\\rezerva, out\\scale_fix.json, out\\phase4_keep.txt,
removed\\uklid_20261112\\work (vstupy starsich receptu).
Popis vystupu: app\\docs\\spec\\parity.md.
"""
import glob
import hashlib
import io
import json
import math
import os
import random
import shutil
import struct
import sys
import time as _time

LAB = r"C:\addonlab"
APP = os.path.join(LAB, "app")
sys.path.insert(0, os.path.join(LAB, "tools"))
sys.path.insert(0, os.path.join(APP, "legacy"))
import srclib  # noqa: E402
import vtf2png  # noqa: E402
import ai_package  # noqa: E402
import texture_detail  # noqa: E402
import tile_prep  # noqa: E402
import povrch  # noqa: E402

VERZE = 1
FIXED = (2026, 11, 12, 12, 0, 0, 3, 316, -1)   # zmrazeny cas korpusu (ctvrtek 12. 11. 2026 12:00:00 mistniho casu)
FIXED_EPOCH = _time.mktime(FIXED)
MAPY = ["d2_coast_07", "d1_trainstation_01", "d1_canals_01", "d3_c17_01"]
PAPRSKU_NA_MAPU = 40
STARE_VSTUPY = os.path.join(LAB, "removed", "uklid_20261112")   # work\\ presunuty 12. 11.


class FrozenTime(object):
    """Nahrada modulu time v orakulu: strftime/time/localtime vraci pevny cas (korpus 2x stejne)."""
    def strftime(self, fmt, t=None):
        return _time.strftime(fmt, _time.localtime(FIXED_EPOCH) if t is None else t)

    def time(self):
        return FIXED_EPOCH

    def localtime(self, t=None):
        return _time.localtime(FIXED_EPOCH if t is None else t)

    def sleep(self, s):
        pass

    def __getattr__(self, k):
        return getattr(_time, k)


FT = FrozenTime()


# ------------------------------------------------------------------ pomocne
def jdump(path, obj):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(obj, indent=1, ensure_ascii=False) + "\n")


def sha(b):
    return hashlib.sha256(b).hexdigest()


def rows_sha(rows):
    """Kanonicky otisk dekodovaneho obrazku: SHA-256 radku za sebou (bajty 0-255, bez paddingu)."""
    h = hashlib.sha256()
    for r in rows:
        h.update(bytes(r))
    return h.hexdigest()


class Capture(object):
    """stdout -> seznam radku (udalosti POVRCH:, vypisy own_surface)."""
    def __enter__(self):
        self.buf, self.old = io.StringIO(), sys.stdout
        sys.stdout = self.buf
        return self

    def __exit__(self, *a):
        sys.stdout = self.old
        self.text = self.buf.getvalue()
        return False


def log(*a):
    print(*a, flush=True)


# ------------------------------------------------------------------ cast: log
def cast_log(out):
    """samples_from + base_material + pick_map pro vsechny logy v measure\\; simulace hlidace (step) po radcich."""
    d = os.path.join(out, "log")
    vstupy = sorted(glob.glob(os.path.join(LAB, "measure", "*.log")) + glob.glob(os.path.join(LAB, "measure", "*.txt")))
    prehled = []
    for p in vstupy:
        raw = open(p, "rb").read()
        lines = raw.decode("latin-1").splitlines()
        sm = povrch.samples_from(lines, 0)
        for ev in sm:
            ev["base_material"] = list(povrch.base_material(ev["material"]))
            ev["pick_map"] = povrch.pick_map(dict(ev))
        name = os.path.basename(p)
        prehled.append({"soubor": name, "sha256": sha(raw), "radku": len(lines), "vzorku": len(sm)})
        if sm:
            jdump(os.path.join(d, "samples", name + ".json"), {"soubor": name, "sha256": sha(raw), "vzorky": sm})
            jdump(os.path.join(d, "step", name + ".json"), simuluj_step(lines))
    # umele pripady (zkraceny log, znacka bez dat, F6 prilepena znacka, vic map, mapa z nazvu patche)
    syn = umele_logy()
    for name, lines in syn:
        os.makedirs(os.path.join(d, "umele"), exist_ok=True)
        open(os.path.join(d, "umele", name), "wb").write(("\n".join(lines) + "\n").encode("latin-1"))
        sm = povrch.samples_from(lines, 0)
        for ev in sm:
            ev["base_material"] = list(povrch.base_material(ev["material"]))
        jdump(os.path.join(d, "umele", name + ".json"), {"soubor": name, "vzorky": sm, "step": simuluj_step(lines)})
    jdump(os.path.join(d, "prehled.json"), prehled)
    # base_material na vsech materialech z map korpusu (patche cubemap i bez nich)
    bm = {}
    for mp in MAPY:
        raw = povrch.map_bsp(mp)
        if raw:
            for s in povrch.lump(raw, 43).split(b"\0"):
                if s:
                    m = s.decode("latin-1")
                    bm[m] = list(povrch.base_material(m))
    jdump(os.path.join(d, "base_material.json"), bm)


def umele_logy():
    M = povrch.MARK
    a = ["Map: d2_coast_07", "neco", M, "setpos 1.5 -2.25 3.000000;setang 10.5 -170.25 0.000000",
         'hit material "maps/d2_coast_07/wood/woodfloor007a_790_5505_1577"', "Wrote 'screenshots/d2_coast_070012.jpg'"]
    b = ["Loading game from //MOD/save/d1_canals_01.HL1", "  map d3_c17_01  ", "ent_dump: no such entity" + M,
         "setang 1 2 3", "setpos 10 20 30", 'hit material "concrete/concretefloor026a"',
         "screenshots\\d3_c17_010001.jpg written"]
    c = [M] + ["x"] * 12 + ['hit material "a/b"', "setpos 0 0 0"]          # data az za 12 radky -> neplatny
    d = [M, "setpos -0 -0.5 .5;setang -89.99 359.99 0", 'hit material "Overlays/GravelPath01A"']
    e = ["map d2_coast_07", M, "setpos 1 2 3;setang 4 5 6", 'hit material "nature/blendgrassgravel001b"', M,
         "setpos 7 8 9;setang 1 1 0", 'hit material "nature/blendgrassgravel001b"', "Map: d1_trainstation_01"]
    return [("synt_patch.log", a), ("synt_f6_mapy.log", b), ("synt_daleko.log", c), ("synt_cisla.log", d),
            ("synt_dva.log", e)]


def simuluj_step(lines):
    """Hlidac (povrch.step) nad logem, ktery roste po radcich; make_task jen zaznamena vzorek. Scenare:
    A = stav prazdny od zacatku, B = prvni start (main: stare vzorky se nezpracuji) v pulce logu,
    C = po celem logu log zkraceny na tretinu a pak znovu cely (hra smazala/zkratila log)."""
    stav_soubor = os.path.join(TMP, "povrch_state.json")
    res = {}
    old = (povrch.read_log, povrch.make_task, povrch.tasks, povrch.STATE)
    try:
        povrch.tasks = lambda: []
        povrch.STATE = stav_soubor
        for scen in ("A", "B", "C"):
            zaz = []
            povrch.make_task = lambda ev, z=zaz: z.append({"line": ev["line"], "material": ev["material"]})
            state = {}
            delky = list(range(1, len(lines) + 1))
            if scen == "B":
                L0 = lines[:len(lines) // 2]
                state["radek"], state["hotove"] = len(L0), [e["line"] for e in povrch.samples_from(L0, 0)]
                delky = list(range(len(lines) // 2 + 1, len(lines) + 1))
            if scen == "C":
                delky = delky + [max(1, len(lines) // 3)] + [len(lines)]
            kroky = []
            for n in delky:
                povrch.read_log = lambda n=n: lines[:n]
                pred = len(zaz)
                with Capture():
                    povrch.step(state)
                if len(zaz) != pred:
                    kroky.append({"radku": n, "nove": zaz[pred:]})
            res[scen] = {"kroky": kroky, "stav": json.loads(json.dumps(state))}
    finally:
        povrch.read_log, povrch.make_task, povrch.tasks, povrch.STATE = old
    return res


# ------------------------------------------------------------------ cast: bsp
def cast_bsp(out):
    d = os.path.join(out, "bsp")
    for mp in MAPY:
        raw = povrch.map_bsp(mp)
        if not raw:
            log("  bsp: mapa %s nenalezena" % mp)
            continue
        faces = povrch.map_faces(raw)
        fl = [[list(n), dist, [list(p) for p in pts], mat] for n, dist, pts, mat in faces]
        txt = json.dumps(fl, ensure_ascii=False)
        os.makedirs(d, exist_ok=True)
        open(os.path.join(d, mp + "_faces.json"), "w", encoding="utf-8").write(txt + "\n")
        rnd = random.Random("korpus-" + mp)
        kand = [i for i, f in enumerate(faces) if not f[3].startswith("tools/") and len(f[2]) >= 3]
        rays = []
        for i in sorted(rnd.sample(kand, min(PAPRSKU_NA_MAPU, len(kand)))):
            (nx, ny, nz), dist, pts, mat = faces[i]
            c = [sum(p[k] for p in pts) / len(pts) for k in range(3)]
            off = 48.0 + rnd.random() * 200.0
            eye = (c[0] + nx * off, c[1] + ny * off, c[2] + nz * off)
            dv = (c[0] - eye[0], c[1] - eye[1], c[2] - eye[2])
            ln = math.sqrt(sum(x * x for x in dv)) or 1.0
            dv = [x / ln for x in dv]
            ang = (-math.degrees(math.asin(max(-1.0, min(1.0, dv[2])))), math.degrees(math.atan2(dv[1], dv[0])), 0.0)
            center, near = povrch.cone(raw, eye, ang)
            hp = None
            if center:
                vd = povrch.view_dir(ang)
                hp = [eye[k] + vd[k] * center[0][0] for k in range(3)]
            rays.append({"face": i, "eye": list(eye), "ang": list(ang), "view_dir": list(povrch.view_dir(ang)),
                         "face_ray": [list(h[:2]) + [list(h[2])] for h in povrch.face_ray(raw, eye, povrch.view_dir(ang))[:8]],
                         "center": [[h[0], h[1], list(h[2])] for h in center[:8]],
                         "near": {k: [v[0], v[1], list(v[2])] for k, v in near.items()},
                         "hit_point": hp, "overlays": povrch.overlays_at(raw, hp) if hp else []})
        # prekryvy: bod = stred (origin) kazdeho z prvnich 40 info_overlay (+ posun mimo rovinu)
        ov = povrch.lump(raw, 45)
        ovs = []
        for k in range(min(40, len(ov) // 352)):
            org = struct.unpack_from("<3f", ov, k * 352 + 328)
            nrm = struct.unpack_from("<3f", ov, k * 352 + 340)
            for posun in (0.0, 15.0, 17.0):
                p = [org[j] + nrm[j] * posun for j in range(3)]
                ovs.append({"overlay": k, "posun": posun, "p": p, "overlays": povrch.overlays_at(raw, p)})
        jdump(os.path.join(d, mp + "_rays.json"), {"mapa": mp, "bsp_sha256": sha(raw), "faces": len(faces),
                                                   "faces_sha256": sha((txt + "\n").encode("utf-8")),
                                                   "paprsky": rays, "prekryvy": ovs})
        log("  bsp %s: %d ploch, %d paprsku, %d bodu prekryvu" % (mp, len(faces), len(rays), len(ovs)))
    # vzorky F7 z logu: paprsek + kuzel + prekryvy presne jako make_task
    vz = []
    for p in sorted(glob.glob(os.path.join(LAB, "measure", "*.log"))):
        lines = open(p, "rb").read().decode("latin-1").splitlines()
        for ev in povrch.samples_from(lines, 0):
            mp = povrch.pick_map(dict(ev))
            raw = povrch.map_bsp(mp) if mp else None
            r = {"log": os.path.basename(p), "line": ev["line"], "material": ev["material"], "mapa": mp}
            if raw and ev.get("ang"):
                eye = (ev["pos"][0], ev["pos"][1], ev["pos"][2] + povrch.EYE)
                center, near = povrch.cone(raw, eye, ev["ang"])
                r["center"] = [[h[0], h[1], list(h[2])] for h in center[:8]]
                r["near"] = {k: [v[0], v[1], list(v[2])] for k, v in near.items()}
                if center:
                    vd = povrch.view_dir(ev["ang"])
                    hp = [eye[i] + vd[i] * center[0][0] for i in range(3)]
                    r["hit_point"], r["overlays"] = hp, povrch.overlays_at(raw, hp)
            vz.append(r)
    jdump(os.path.join(d, "vzorky_f7.json"), vz)


# ------------------------------------------------------------------ cast: analyza
def materialy_analyzy():
    mats = []
    for p in sorted(glob.glob(os.path.join(LAB, "measure", "*.log"))):
        for ev in povrch.samples_from(open(p, "rb").read().decode("latin-1").splitlines(), 0):
            mats.append(povrch.base_material(ev["material"])[0])
    mats += ["nature/blendgrassgravel001b", "overlays/gravelpath01a", "overlays/gravelpath01b", "nature/dirtfloor006a",
             "nature/gravelfloor004a", "nature/gravelpath01a", "nature/gravelpath01b"]
    mats += sorted(json.load(open(os.path.join(LAB, "out", "own_surfaces.json"), encoding="utf-8")))
    raw = povrch.map_bsp("d2_coast_07")
    if raw:
        vse = sorted({povrch.base_material(s.decode("latin-1"))[0] for s in povrch.lump(raw, 43).split(b"\0") if s})
        vse = [m for m in vse if not m.startswith("tools/")]
        mats += random.Random("korpus-analyza").sample(vse, min(40, len(vse)))
    return list(dict.fromkeys(mats))


def cast_analyza(out):
    d = os.path.join(out, "analyza")
    res = {}
    for mat in materialy_analyzy():
        a = povrch.analyze(mat)
        r = {"analyze": a, "category": povrch.category(mat, a.get("surfaceprop"))}
        if "hl2_rozmer" in a:
            r["recipe"], r["prompt"] = {}, {}
            for nz in (None, 0.0, 0.71, 1.0):
                o, kat, floor, planks = povrch.recipe(a, nz)
                r["recipe"][repr(nz)] = {"volby": o, "kat": kat, "floor": floor, "planks": bool(planks)}
                txt, negs, pom = povrch.prompt_text(a, kat, floor, planks, [])
                r["prompt"][repr(nz)] = {"text": txt, "negativ": negs, "pomer": pom}
        rz = povrch.rezerva(mat)
        if rz:
            r["rezerva"] = sorted(rz, key=lambda x: (x.get("verdict") != "LEPSI", -(x.get("corr") or 0)))[:3]
        res[mat] = r
    jdump(os.path.join(d, "analyza.json"), res)
    jdump(os.path.join(d, "ratio.json"), {"%d:%d" % (w, h): povrch.ratio(w, h)
                                          for w in (1, 16, 32, 100, 172, 256, 300, 512, 1024)
                                          for h in (1, 16, 32, 100, 172, 256, 300, 512, 1024)})
    kat = {}
    for m in ["wood/x", "woodx/y", "concrete/a", "nature/gravel01", "nature/rock02", "stone/cobble", "x/cobblestone",
              "metal/a", "plaster/b", "brick/c", "tile/d", "dirt/e", "nature/blend", "overlays/x"]:
        for sp in (None, "", "wood", "Gravel", "gravel", "metalpanel", "concrete", "dirt"):
            kat["%s|%s" % (m, sp)] = povrch.category(m, sp)
    jdump(os.path.join(d, "category.json"), kat)
    log("  analyza: %d materialu" % len(res))


# ------------------------------------------------------------------ cast: ukoly (make_task)
def cast_ukoly(out):
    """make_task nad vsemi vzorky F7 z logu (poradi podle nazvu logu), opakovany vzorek a rucni ukoly."""
    d = os.path.join(out, "ukoly")
    shots = os.path.join(d, "_vstup_screenshots")
    os.makedirs(shots, exist_ok=True)
    old = (povrch.UKOLY, povrch.SURF, povrch.SHOTS, povrch.time)
    povrch.UKOLY, povrch.SURF, povrch.SHOTS, povrch.time = os.path.join(d, "povrchy"), r"C:\addonlab\surfaces", shots, FT
    udalosti = []
    try:
        evs = []
        for p in sorted(glob.glob(os.path.join(LAB, "measure", "*.log"))):
            for ev in povrch.samples_from(open(p, "rb").read().decode("latin-1").splitlines(), 0):
                ev["_log"] = os.path.basename(p)
                evs.append(ev)
        # nahradni screenshoty (obsah deterministicky, mtime = 10 s pred zmrazenym casem)
        for i, ev in enumerate(evs):
            nm = ev.get("shot") or "nejnovejsi_%02d.jpg" % i
            fp = os.path.join(shots, nm)
            open(fp, "wb").write(b"\xff\xd8KORPUS " + nm.encode("latin-1") + b"\xff\xd9")
            os.utime(fp, (FIXED_EPOCH - 10, FIXED_EPOCH - 10))
        poradi = evs + [dict(evs[0])] if evs else []          # posledni = opakovany vzorek (DALSI VZOREK)
        for ev in poradi:
            e = {k: v for k, v in ev.items() if k != "_log"}
            with Capture() as c:
                try:
                    povrch.make_task(e)
                except Exception as ex:   # noqa: BLE001
                    print("POVRCH: CHYBA vzorku %s: %r" % (e.get("material"), ex))
            udalosti.append({"vstup": {"log": ev.get("_log"), "line": ev["line"], "material": ev["material"]},
                             "vystup": c.text.splitlines()})
        for mat in ("wood/woodshutters001a", "plaster/plasterwall029c"):   # povrch.py ukol <mat> --mapa=d2_coast_07
            with Capture() as c:
                povrch.make_task({"material": mat, "pos": [0, 0, 0], "maps": ["d2_coast_07"]})
            udalosti.append({"vstup": {"ukol": mat}, "vystup": c.text.splitlines()})
    finally:
        povrch.UKOLY, povrch.SURF, povrch.SHOTS, povrch.time = old
    jdump(os.path.join(d, "udalosti.json"), udalosti)
    log("  ukoly: %d volani make_task" % len(udalosti))


# ------------------------------------------------------------------ cast: obraz (dekody, PNG, tile_prep)
def cast_obraz(out):
    d = os.path.join(out, "obraz")
    os.makedirs(os.path.join(d, "vtf"), exist_ok=True)
    F, B = povrch.fs()
    # VTF: ruzne formaty ze zakladu hry (prvnich par od kazdeho formatu, deterministicky) + textury vzorku
    podle = {}
    for path in sorted(B.index):
        if not path.endswith(".vtf") or not path.startswith("materials/"):
            continue
        fmt = srclib.vtf_info(B.winner(path).read_head(path, 96)).get("format")
        if fmt and len(podle.setdefault(fmt, [])) < 3:
            podle[fmt].append(path)
    vybrane = [p for f in sorted(podle) for p in podle[f]]
    vybrane += ["materials/wood/woodfloor007a.vtf", "materials/overlays/gravelpath01a.vtf",
                "materials/nature/gravelfloor004a.vtf", "materials/nature/gravelfloor004a_normal.vtf",
                "materials/metal/metalwall066c.vtf", "materials/concrete/concretefloor026a.vtf"]
    res = []
    for path in dict.fromkeys(vybrane):
        w = B.winner(path)
        if not w:
            continue
        raw = w.read(path)
        stem = path[len("materials/"):-4].replace("/", "__")
        open(os.path.join(d, "vtf", stem + ".vtf"), "wb").write(raw)
        r = {"path": path, "vtf": "vtf/%s.vtf" % stem, "sha256": sha(raw), "info": srclib.vtf_info(raw[:96])}
        mo = texture_detail.mip_offsets(raw)
        r["mip_offsets"] = None if mo is None else {"offs": {str(k): list(v) for k, v in sorted(mo[0].items())},
                                                    "fmt": mo[1], "mips": mo[2], "w": mo[3], "h": mo[4]}
        for mx in (16, 512, 4096):
            try:
                mw, mh, rows, info = vtf2png.decode(raw, mx)
                r["decode_%d" % mx] = {"w": mw, "h": mh, "rgb_sha256": rows_sha(rows), "info": info}
            except Exception as ex:   # noqa: BLE001
                r["decode_%d" % mx] = {"chyba": repr(ex)}
        try:
            a = ai_package.decode_alpha(raw)
            r["alpha"] = None if a is None else {"w": a[0], "h": a[1], "rgb_sha256": rows_sha(a[2])}
        except Exception as ex:   # noqa: BLE001
            r["alpha"] = {"chyba": repr(ex)}
        res.append(r)
    jdump(os.path.join(d, "vtf.json"), res)
    # PNG: zapis (write_png) a cteni (read_png_any) – vlastni PNG z dekodu + obrazky v surfaces\\
    png = []
    mw, mh, rows, _ = vtf2png.decode(B.winner("materials/wood/woodfloor007a.vtf").read("materials/wood/woodfloor007a.vtf"), 256)
    fp = os.path.join(d, "write_png_woodfloor007a_256.png")
    vtf2png.write_png(fp, mw, mh, rows)
    png.append({"soubor": os.path.basename(fp), "w": mw, "h": mh, "rgb_sha256": rows_sha(rows), "png_sha256": sha(open(fp, "rb").read())})
    for p in sorted(glob.glob(os.path.join(LAB, "surfaces", "*.png"))):
        w_, h_, rgb, al = vtf2png.read_png_any(p, with_alpha=True)
        png.append({"vstup": os.path.relpath(p, LAB).replace("\\", "/"), "sha256": sha(open(p, "rb").read()),
                    "w": w_, "h": h_, "rgb_sha256": rows_sha(rgb), "alpha_sha256": rows_sha(al) if al else None})
    jdump(os.path.join(d, "png.json"), png)
    # tile_prep: auto_crop / prep / repeat
    tp = []
    for p in ["surfaces/woodfloor007a_01.png", "surfaces/wood_floor_008a_02.png", "surfaces/gravelpath01a_01.png",
              "surfaces/brick_wall_017a.png"]:
        src = os.path.join(LAB, p)
        if not os.path.exists(src):
            continue
        stem = os.path.splitext(os.path.basename(p))[0]
        r = {"vstup": p}
        with Capture() as c:
            try:
                r["auto_crop"] = list(tile_prep.auto_crop(src))
            except SystemExit as ex:
                r["auto_crop"] = {"chyba": str(ex)}
        r["auto_crop_vystup"] = c.text.splitlines()
        for nm, crop, ox, oy in (("prep_96x", None, 96, 0), ("prep_96y", None, 0, 96), ("prep_crop", [10, 20, 810, 700], 128, 96)):
            o = os.path.join(d, "tile_prep", "%s_%s.png" % (stem, nm))
            os.makedirs(os.path.dirname(o), exist_ok=True)
            r[nm] = list(tile_prep.prep(src, o, crop, ox, oy))
            r[nm + "_rgb_sha256"] = rows_sha(vtf2png.read_png_any(o)[2])
        o = os.path.join(d, "tile_prep", "%s_repeat2.png" % stem)
        r["repeat2"] = list(tile_prep.repeat(os.path.join(d, "tile_prep", "%s_prep_96x.png" % stem), o, 2))
        r["repeat2_rgb_sha256"] = rows_sha(vtf2png.read_png_any(o)[2])
        tp.append(r)
    jdump(os.path.join(d, "tile_prep.json"), tp)
    log("  obraz: %d VTF, %d PNG, %d tile_prep" % (len(res), len(png), len(tp)))


# ------------------------------------------------------------------ cast: own (own_surface.py)
def cast_own(out, jen=None):
    """own_surface.py (bez --nasad) pro kazdy recept z out\\own_surfaces.json: kazdy pripad ve vlastnim koreni
    (out\\scale_fix.json, phase4_keep.txt kopie; custom_src = korpus), preserve vypnuty, cas zmrazeny."""
    import own_surface
    mem = json.load(open(os.path.join(LAB, "out", "own_surfaces.json"), encoding="utf-8"))
    d = os.path.join(out, "own")
    prehled = []
    old = (own_surface.ROOT, own_surface.DEST, own_surface.MEMORY, own_surface.time, srclib.CUSTOM, srclib.preserve,
           sys.argv)
    try:
        for tex in sorted(mem):
            if jen and tex not in jen:
                continue
            e = mem[tex]
            src_rel = e["src"]
            src_abs = os.path.join(LAB, src_rel)
            if not os.path.exists(src_abs):
                src_abs = os.path.join(STARE_VSTUPY, src_rel)
            pripad = os.path.join(d, tex.replace("/", "__"))
            root = os.path.join(pripad, "root")
            if os.path.isdir(pripad):
                shutil.rmtree(pripad)
            os.makedirs(os.path.join(root, "out"))
            for f in ("scale_fix.json", "phase4_keep.txt"):
                shutil.copyfile(os.path.join(LAB, "out", f), os.path.join(root, "out", f))
            if not os.path.exists(src_abs):
                prehled.append({"material": tex, "chyba": "vstup %s neexistuje" % src_rel})
                continue
            os.makedirs(os.path.dirname(os.path.join(root, src_rel)), exist_ok=True)
            shutil.copyfile(src_abs, os.path.join(root, src_rel))
            volby = ["--%s=%s" % (k, e[k]) for k in own_surface.OPTS if k in e]
            own_surface.ROOT = root
            own_surface.DEST = os.path.join(root, "custom_src", "hd_aa_vlastni_povrchy")
            own_surface.MEMORY = os.path.join(root, "out", "own_surfaces.json")
            own_surface.time = FT
            srclib.CUSTOM = os.path.join(root, "custom_src")
            srclib.preserve = lambda p: None
            sys.argv = ["own_surface.py", os.path.join(root, src_rel), tex] + volby
            t0 = _time.time()
            with Capture() as c:
                try:
                    own_surface.main()
                    kod = 0
                except SystemExit as ex:
                    kod = str(ex.code)
                except Exception as ex:   # noqa: BLE001
                    kod = repr(ex)
            open(os.path.join(pripad, "vystup.txt"), "w", encoding="utf-8", newline="\n").write(c.text)
            sf_new = json.load(open(os.path.join(root, "out", "scale_fix.json"), encoding="utf-8"))
            sf_old = json.load(open(os.path.join(LAB, "out", "scale_fix.json"), encoding="utf-8"))
            os.remove(os.path.join(root, "out", "scale_fix.json"))   # kopie vstupu – v korpusu jen rozdil
            os.remove(os.path.join(root, "out", "phase4_keep.txt"))
            keep_old = open(os.path.join(LAB, "out", "phase4_keep.txt"), encoding="utf-8").read()
            prehled.append({"material": tex, "vstup": src_rel, "vstup_sha256": sha(open(src_abs, "rb").read()),
                            "volby": volby, "vysledek": kod,
                            "scale_fix_odebrano": sorted({x["material"] for x in sf_old} - {x["material"] for x in sf_new}),
                            "phase4_keep_pred": len(keep_old), "upscayl": "ultrasharp 2x" in c.text,
                            "trvani_s": round(_time.time() - t0)})
            log("  own %s: %s (%d s)" % (tex, kod, _time.time() - t0))
    finally:
        (own_surface.ROOT, own_surface.DEST, own_surface.MEMORY, own_surface.time, srclib.CUSTOM, srclib.preserve,
         sys.argv) = old
    jdump(os.path.join(d, "prehled.json"), [dict(p, trvani_s=None) for p in prehled])
    jdump(os.path.join(out, "own_trvani.json"), {p["material"]: p.get("trvani_s") for p in prehled})


# ------------------------------------------------------------------ manifest, otisk vstupu
def otisk_vstupu():
    """Otisk stavu, ze ktereho korpus vznikl: custom_src (cesta|velikost|mtime) a soubory hry. Paritni testy
    v C# podle nej poznaji zastaraly korpus (hra/custom_src se zmenily -> korpus vygenerovat znovu)."""
    h = hashlib.sha256()
    n = 0
    for root, dirs, fs in os.walk(os.path.join(LAB, "custom_src")):
        dirs.sort()
        for f in sorted(fs):
            p = os.path.join(root, f)
            st = os.stat(p)
            h.update(("%s|%d|%d\n" % (os.path.relpath(p, LAB).replace("\\", "/").lower(), st.st_size, int(st.st_mtime))).encode("utf-8"))
            n += 1
    g = hashlib.sha256()
    for s in srclib.base_sources():
        p = s.path
        if os.path.isfile(p):
            st = os.stat(p)
            g.update(("%s|%d|%d\n" % (s.label, st.st_size, int(st.st_mtime))).encode("utf-8"))
    return {"custom_src_souboru": n, "custom_src_sha256": h.hexdigest(), "hra_vpk_sha256": g.hexdigest()}


TEXTOVE = (".txt", ".json", ".vmt", ".log")


def normalizuj(data, out):
    """Textove soubory: absolutni cesta korpusu -> <KORPUS> (i ve tvaru JSON s \\\\), aby se 2 behy v ruznych
    slozkach daly porovnat. Stejne normalizuje paritni test v C#."""
    for enc in ("utf-8", "latin-1"):
        for tvar in (out, out.replace("\\", "\\\\")):
            data = data.replace(tvar.encode(enc), b"<KORPUS>")
    return data


def manifest(out):
    m = {}
    for root, dirs, fs in os.walk(out):
        dirs.sort()
        for f in sorted(fs):
            p = os.path.join(root, f)
            rel = os.path.relpath(p, out).replace("\\", "/")
            if rel in ("manifest.json", "korpus.json", "own_trvani.json"):
                continue
            data = open(p, "rb").read()
            m[rel] = sha(normalizuj(data, out) if f.lower().endswith(TEXTOVE) else data)
    jdump(os.path.join(out, "manifest.json"), m)
    return m


CASTI = ["log", "bsp", "analyza", "ukoly", "obraz", "own"]
TMP = None


def generuj(out, casti, jen_own=None):
    global TMP
    out = os.path.abspath(out)   # cesty se propisuji do prompt.txt a udalosti (paritni test nahradi koren znackou)
    os.makedirs(out, exist_ok=True)
    TMP = os.path.join(out, "_tmp")
    os.makedirs(TMP, exist_ok=True)
    t0 = _time.time()
    for c in casti:
        if os.path.isdir(os.path.join(out, c)) and c != "own":
            shutil.rmtree(os.path.join(out, c))
    log("korpus -> %s (casti: %s)" % (out, ", ".join(casti)))
    povrch.fs()
    for c in casti:
        t = _time.time()
        globals()["cast_" + c](out, jen_own) if c == "own" else globals()["cast_" + c](out)
        log("cast %s: %.0f s" % (c, _time.time() - t))
    shutil.rmtree(TMP)
    jdump(os.path.join(out, "korpus.json"), {"verze": VERZE, "casti": casti, "zmrazeny_cas": _time.strftime("%Y-%m-%d %H:%M:%S", FIXED),
                                             "vytvoreno": _time.strftime("%Y-%m-%d %H:%M:%S"), "vstupy": otisk_vstupu(),
                                             "python": sys.version.split()[0], "trvani_s": round(_time.time() - t0)})
    m = manifest(out)
    log("hotovo: %d souboru, %.0f s" % (len(m), _time.time() - t0))
    return m


def main():
    a = sys.argv[1:]
    o = {x[2:].split("=", 1)[0]: x.split("=", 1)[1] for x in a if x.startswith("--") and "=" in x}
    casti = o["casti"].split(",") if "casti" in o else CASTI
    jen = o["own"].split(",") if "own" in o else None
    if "--overit" in a:
        ma = generuj(os.path.join(APP, "parity", "overeni_a"), casti, jen)
        mb = generuj(os.path.join(APP, "parity", "overeni_b"), casti, jen)
        rozdil = sorted(k for k in set(ma) | set(mb) if ma.get(k) != mb.get(k))
        jdump(os.path.join(APP, "parity", "overeni.json"), {"souboru": len(ma), "lisi_se": rozdil})
        log("OVERENI: %d souboru, lisi se %d" % (len(ma), len(rozdil)))
        for k in rozdil[:50]:
            log("  " + k)
        sys.exit(1 if rozdil else 0)
    generuj(o.get("out", os.path.join(APP, "parity", "korpus")), casti, jen)


if __name__ == "__main__":
    main()
