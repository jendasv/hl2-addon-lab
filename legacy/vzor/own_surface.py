"""Vlastni povrch z obrazku uzivatele (4. 11.) – jednim prikazem od PNG az do hry.

  python own_surface.py <obrazek.png> <textura bez materials/, napr. concrete/concretewall047c> [volby] [--nasad]

Postup (upravy obrazu dela pbrtool.exe `own` – C#, sekundy; drive cisty Python = minuty):
  1. cil = rozmer HL2 textury x r (r = 2048 / sirka HL2, typicky 4); obrazek mensi nez cil -> ultrasharp 2x (upscayl)
  2. pbrtool own: vyrez stredu v pomeru cile -> plosne na cil -> spary/cary na pozice HL2 -> vodorovne prolnuti
     okraju -> barva nasobena na prumer HL2 (stejny odstin)
  3. normala pbrtool self; kdyz HL2 normala nese masku lesku v alfe, nova normala dostane alfu = PRUMER masky HL2
     (vzor masky by na novy obsah nesedel) -> DXT5
  4. VTF do custom_src/hd_aa_vlastni_povrchy (stara verze srclib.preserve)
  5. HL2 VMT bez $bumpmap -> relief ZAPECENY do barvy (mapa nema bump lightmapy, 5. 11.), vlastni VMT (BEZ normaly, $basetexturetransform/$bumptransform scale r, $detailscale x r)
     a zaznam materialu ze scale_fix.json pryc (vlastni VMT ma ve scale auditu vyjimku); HL2 VMT s $bumpmap ->
     VMT dal z 0_fixes (scale_fix_update)
  6. --nasad: check_all pred (pred zmenou) ... scale_fix_update, check_all po, vpk_build nasad --ok; hra nesmi bezet
Volby (pamatuji se v out/own_surfaces.json pro dalsi verzi obrazku; v pixelech cile):
  --grid=648,1352/712,1372   spary dlazby (svisle/vodorovne) -> najde je v obrazku a posune na tyto pozice
  --liny=112,1956            vodorovne cary (spara pod rimsou, hrana soklu) -> nejtmavsi radek v okoli +-8 %
  --blendx=128               vodorovne bezesve: prolnuti okraju
  --crop=x0,y0,x1,y1         vyrez z puvodniho obrazku (napr. jen tolik spar, kolik ma HL2), pak na pomer cile
  --stretch=1                vyrez bez orezu na pomer cile (osy v ruznem meritku, dorovnat --remapy)
  --remapy=s0,s1,..:d0,d1,.. radky vystupu po castech linearne (pasy schodu na pozice HL2)
  --bandmean=0-192:r,g,b;..  barva po pasech (napr. naslap = podlaha, celo = HL2)
  --vyska=448                pbrtool vyrobi jen horni cast, zbytek do vysky HL2 cerny
  --sirka=1376               totez pro sirku: jen leva cast, zbytek vpravo cerny (okenice woodshutters001a 172/256)
  --bump=<textura>           jina normala nez <textura>_normal
  --oblast=0,50,130,330      barva = prumer HL2 jen v teto oblasti (px HL2; omitka bez dveri/okna)
  --normala=hladka[=4,1]     normala z ROZMAZANEHO jasu, slabsi (strk, hlina, kamen – jinak sum = kosticky ve hre)
  --normala=planks           normala prken/dlazby (pbrtool planks): plocha zeslabena, spary a spoje = drazky se
                             zaoblenou hranou, alfa = maska lesku (hrany leskle); jinak normala z jasu (self)
  --crop=auto                vyrez podle spar prken + prolnuti 96 px (tile_prep.auto_crop; molo = rucni vyrez)
  --opakovat=2               prekryv/obtisk: bezesvou dlazdici zopakovat 2x2 v texture (kaminky polovicni; meritko VMT u obtisku nejde)
  --prolnutx=128 --prolnuty=96  bezesva dlazdice uz ze ZDROJE (tools/tile_prep.py): --crop + linearni prolnuti
                             okraju; v pasu prolnuti nesmi byt spara/spoj (molo woodfloor008a: spara na okraji vyrezu)
  --meritko=8                HL2 s $bumpmap: VLASTNI VMT (jinak VMT z 0_fixes) se $basetexturetransform/$bumptransform
                             scale 8 (velikost ve svete = sirka textury / meritko; 1024+$texscale 4 = 2048+scale 8)
  --odraz=pbr_surfaces/cube_uvnitr,0.08  pevna cubemapa + $envmaptint NAHORE ve VMT (ne v _DX9 – tam ho patche
                             mapy maps/<mapa>/..._x_y_z prepisuji mistni cubemapou 32 px = odraz nefunguje); bez --odraz
                             VMT bez odrazu
  --relief=0.25              sila reliefu zapeceneho do barvy (HL2 bez $bumpmap; s --normala=planks i s normalou); 1.0 = lesk jak lestene
  --alfa=hl2|sklo            barva DXT5 s alfou HL2 BEZE ZMENY (maska odlesku $basealphaenvmapmask; v LightmappedGeneric
                             OBRACENA: odlesk = 1 - alfa, cerna = leskle, overeno 5. 11.); sklo = inverze (NEPOUZIVAT – lesk cele zdi)
                             (lesk jen sklo oken); rozvrzeni musi sedet na HL2
"""
import json
import os
import re
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import srclib  # noqa: E402
import vtf2png  # noqa: E402
import ai_package  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PY = sys.executable
UPSCAYL = r"C:\Program Files\Upscayl\resources\bin\upscayl-bin.exe"
MODELS = r"C:\Program Files\Upscayl\resources\models"
PBRTOOL = os.path.join(ROOT, "tools", "pbrtool", "pbrtool.exe")
DEST = os.path.join(srclib.CUSTOM, "hd_aa_vlastni_povrchy")
MEMORY = os.path.join(ROOT, "out", "own_surfaces.json")
OPTS = ("grid", "gridx", "liny", "blendx", "bump", "crop", "stretch", "remapy", "bandmean", "vyska", "alfa", "relief", "oblast", "normala",
        "prolnutx", "prolnuty", "meritko", "odraz", "sirka", "opakovat")


def run(args, quiet=False):
    r = subprocess.run([str(x) for x in args], capture_output=True, text=True)
    if r.returncode != 0:
        raise RuntimeError("%s: %s" % (os.path.basename(str(args[0])), (r.stderr or r.stdout)[-400:]))
    if not quiet and r.stdout.strip():
        print("  " + r.stdout.strip().replace("\n", "\n  "))
    return r.stdout


def game_running():
    r = subprocess.run(["tasklist"], capture_output=True, text=True)
    return "hl2.exe" in r.stdout.lower()


def own_vmt(hl2_text, tex, bump, r):
    """HL2 VMT (bez normaly nebo se sdilenou normalou) -> vlastni VMT s meritkem r; bump=None = BEZ normaly
    (5. 11.: HL2 bez $bumpmap = plochy mapy bez bump lightmap; pridana normala = hra cte osvetleni odjinud ->
    plocha bila/cerna, „svitici“ fasada plasterwall029c) – relief je pak zapeceny v barve."""
    hl2_text = re.sub(r'(?im)^[ \t]*"?\$bumpmap"?[ \t]+"[^"]*"[ \t]*\r?\n?', "", hl2_text)
    if re.search(r'(?i)"?\$decal"?\s+"?1', hl2_text):
        # (6. 11.) prekryv/obtisk: UV 0..1 natazene pres ctyruhelnik prekryvu – meritko by texturu opakovalo r-krat
        return ("// vlastni povrch (tools/own_surface.py, %s): prekryv/obtisk - BEZ meritka (UV pres ctyruhelnik)\r\n"
                % time.strftime("%d. %m.") + hl2_text)
    t = re.sub(r'(?i)"?\$detailscale"?\s+"?([\d.]+)"?',
               lambda m: '"$detailscale" "%.2f"' % (float(m.group(1)) * r), hl2_text)
    add = '\t"$basetexturetransform" "center 0 0 scale %g %g rotate 0 translate 0 0"\r\n' % (r, r)
    if bump:
        add = ('\t"$bumpmap" "%s"\r\n' % bump.replace("/", "\\") + add
               + '\t"$bumptransform" "center 0 0 scale %g %g rotate 0 translate 0 0"\r\n' % (r, r))
    i = t.rindex("}")
    return ("// vlastni povrch (tools/own_surface.py, %s): %s + meritko %g\r\n"
            % (time.strftime("%d. %m."), "normala" if bump else "relief zapeceny v barve", r) + t[:i] + add + t[i:])


RELIEF = "0.25"   # sila zapeceni (5. 11.): obrazek generatoru uz stinovani reliefu MA; 1.0 = zdvojene, omitka jak lestena


def bake(color, nrm, out, shade=RELIEF):
    """relief normaly do barvy (plochy bez bump lightmap; pbrtool bake jako surf.py)"""
    run([PBRTOOL, "bake", color, nrm, "-", out, str(shade)], quiet=True)
    return out


def main():
    t0 = time.time()
    args = [x for x in sys.argv[1:] if not x.startswith("--")]
    src, tex = os.path.abspath(args[0]), args[1].replace("\\", "/").lower()
    opts = {x[2:].split("=", 1)[0]: x.split("=", 1)[1] for x in sys.argv[1:] if x.startswith("--") and "=" in x}
    # starsi jmena voleb
    for old, new in (("mrizka", "grid"), ("linky-y", "liny"), ("prolnout-x", "blendx")):
        if old in opts:
            opts[new] = opts.pop(old)
    mem = json.load(open(MEMORY, encoding="utf-8")) if os.path.exists(MEMORY) else {}
    if not any(k in opts for k in OPTS) and tex in mem:
        opts.update({k: v for k, v in mem[tex].items() if k in OPTS})
        print("rozvrzeni z pameti:", {k: v for k, v in opts.items() if k in OPTS})
    nasad = "--nasad" in sys.argv
    if nasad:
        if game_running():
            sys.exit("HRA BEZI – nejdriv ji zavri (nic jsem nezmenil)")
        run([PY, os.path.join(ROOT, "tools", "check_all.py"), "pred"], quiet=True)

    base = srclib.FileSystem(srclib.base_sources())
    t = "materials/%s.vtf" % tex
    ow, oh, orgb, _ = vtf2png.decode(base.winner(t).read(t), 4096)
    # --oblast=x0,y0,x1,y1 (px HL2, 5. 11.): barva podle prumeru jen te oblasti (omitka mimo dvere/okno) – jinak
    # podil dveri/okna na obrazku generatoru meni odstin cele steny (029e zelenejsi a tmavsi nez sousedni steny)
    ob = [int(v) for v in opts["oblast"].split(",")] if "oblast" in opts else [0, 0, ow, oh]
    nob = float((ob[2] - ob[0]) * (ob[3] - ob[1]))
    om = [int(round(sum(orgb[y][x * 3 + c] for y in range(ob[1], ob[3]) for x in range(ob[0], ob[2])) / nob)) for c in range(3)]
    # (5. 11.) podle delsi strany – pasek 32x512 by s 2048//sirka dal r=64 (2048x32768, 44 MB)
    r = max(1, 2048 // max(ow, oh))
    W, H = ow * r, oh * r
    wd = os.path.join(ROOT, "work", "own_" + os.path.basename(tex))
    os.makedirs(wd, exist_ok=True)
    with open(src, "rb") as f:
        head = f.read(24)
    iw, ih = int.from_bytes(head[16:20], "big"), int.from_bytes(head[20:24], "big")
    # (6. 11.) bezesva dlazdice uz ze zdroje: vyrez + prolnuti okraju (drive rucni skript ve scratchpadu)
    if opts.get("crop") == "auto":   # (6. 11.) vyrez podle spar prken, prolnuti kolmo na spary
        import tile_prep
        c_, ax_ = tile_prep.auto_crop(src)
        opts["crop"] = ",".join(str(v) for v in c_)
        opts.pop("prolnutx", None), opts.pop("prolnuty", None)
        opts["prolnuty" if ax_ == "x" else "prolnutx"] = "96"
    if "prolnutx" in opts or "prolnuty" in opts:
        import tile_prep
        crop = [int(v) for v in opts["crop"].split(",")] if "crop" in opts and opts["crop"] != "auto" else None
        prep = os.path.join(wd, "tile.png")
        iw, ih = tile_prep.prep(src, prep, crop, int(opts.get("prolnutx", 0)), int(opts.get("prolnuty", 0)))
        print("dlazdice: vyrez %s, prolnuti %s/%s px -> %dx%d" % (crop, opts.get("prolnutx", 0), opts.get("prolnuty", 0), iw, ih))
        src_img = prep
    else:
        src_img = src
    if int(opts.get("opakovat", 1)) > 1:
        # (6. 11.) prekryv/obtisk: dlazdici zopakovat n x n uvnitr textury (meritko VMT u obtisku nefunguje)
        import tile_prep
        n_ = int(opts["opakovat"])
        rep = os.path.join(wd, "repeat.png")
        iw, ih = tile_prep.repeat(src_img, rep, n_)
        print("opakovani %dx%d -> %dx%d" % (n_, n_, iw, ih))
        src_img = rep
    inp = src_img
    if iw < W or ih < H:
        inp = os.path.join(wd, "up2.png")
        run([UPSCAYL, "-i", src_img, "-o", inp, "-m", MODELS, "-n", "ultrasharp-4x", "-s", "2", "-f", "png"], quiet=True)
        print("ultrasharp 2x: %dx%d -> %dx%d" % (iw, ih, iw * 2, ih * 2))
    color = os.path.join(wd, "color.png")
    # (5. 11., schod 007a) --vyska=448: pbrtool dela jen horni cast, zbytek do H dole cerny (nepouzita cast HL2);
    # --bandmean: barva po pasech misto jednoho prumeru
    hh = int(opts.get("vyska", H))
    ww = int(opts.get("sirka", W))
    cmd = [PBRTOOL, "own", inp, color, ww, hh]
    if "bandmean" not in opts:
        cmd.append("mean=%d,%d,%d" % tuple(om))
        if "oblast" in opts:
            cmd.append("meanrect=" + ",".join(str(v * r) for v in ob))
    if hh < H:
        cmd.append("padbottom=%d" % (H - hh))
    if ww < W:
        cmd.append("padright=%d" % (W - ww))
    cmd += ["%s=%s" % (k, opts[k]) for k in ("stretch", "remapy", "bandmean") if k in opts]
    cmd += ["%s=%s" % (k, opts[k]) for k in ("grid", "gridx", "liny", "blendx") if k in opts]
    if "crop" in opts and src_img == src:   # v pixelech PUVODNIHO obrazku (s prolnutim uz oriznuto v tile_prep) -> po ultrasharp 2x nasobit
        k = 2 if inp != src_img else 1
        cmd.append("crop=" + ",".join(str(int(v) * k) for v in opts["crop"].split(",")))
    run(cmd)
    nrm, rough = os.path.join(wd, "normal.png"), os.path.join(wd, "rough.png")
    sargs = []
    if opts.get("normala", "").startswith("hladka"):
        # (6. 11., strk gravelfloor004a) zrnity povrch: normala z jasu = sum -> DXT1 bloky + barevne kosticky pod
        # bump lightmapou (cesta d2_coast_07). hladka[=blur,sila]: vyska rozmazana, slabsi (vychozi 4 px, sila 1 – overeno na strku)
        hp = (opts["normala"].split("=", 1)[1] if "=" in opts["normala"] else "4,1").split(",")
        sargs = ["blur=" + hp[0], "sila=" + (hp[1] if len(hp) > 1 else "0.5")]
    run([PBRTOOL, "self", color, nrm, rough] + sargs, quiet=True)
    planks = opts.get("normala") == "planks"
    if planks:
        nrm_p = os.path.join(wd, "normal_planks.png")
        run([PBRTOOL, "planks", color, nrm_p])

    v = "materials/%s.vmt" % tex
    bv = base.winner(v)
    hl2_text = srclib.decode_text(bv.read(v)) if bv else ""
    m = re.search(r'(?i)"?\$bumpmap"?\s+"([^"]+)"', hl2_text)
    hl2_bump = m.group(1).replace(chr(92), "/").lower() if m else None
    bump = opts.get("bump", tex + "_normal")
    # (4. 11., concretewall059e) HL2 sdili normalu jineho materialu (059d_normal) -> vlastni normala + vlastni VMT,
    # sdilena normala zustane netknuta (jinak by se zmenil i druhy material)
    shared = bool(hl2_bump and "bump" not in opts and hl2_bump != bump)
    if shared:
        print("normala HL2 sdilena (%s) -> vlastni %s + vlastni VMT" % (hl2_bump, bump))
    out_c = os.path.join(DEST, "materials", tex.replace("/", os.sep) + ".vtf")
    out_n = os.path.join(DEST, "materials", bump.replace("/", os.sep) + ".vtf")
    nobump = bool(bv) and not hl2_bump
    for p in (out_c, out_n):
        srclib.preserve(p)
        os.makedirs(os.path.dirname(p), exist_ok=True)
    if planks and "relief" in opts and not nobump:
        # (5. 11., woodfloor008a) normala na rozptylenem svetle (stin, obloha) skoro nic neudela – spary/hrany
        # slabe zapecene do barvy, aby byla hloubka videt vzdy (mat_bumpmap 0/1 ve hre: maly rozdil)
        color = bake(color, nrm_p, os.path.join(wd, "color_baked.png"), opts["relief"])
        print("planks: relief %s zapeceny do barvy (+ normala)" % opts["relief"])
    if nobump:
        color = bake(color, nrm, os.path.join(wd, "color_baked.png"), opts.get("relief", RELIEF))
        print("HL2 bez $bumpmap (mapa bez bump lightmap) -> relief zapeceny do barvy, VMT bez normaly")
    if opts.get("alfa") in ("hl2", "sklo"):
        # (5. 11., plasterwall029c) alfa barvy = maska odlesku ($basealphaenvmapmask): BILA = LESKLE (DXT1 = alfa 1
        # = leskne se cela plocha -> ve hre bila/cerna zed podle cubemapy). Rozvrzeni sedi na HL2 -> HL2 alfa
        # bilinearne zvetsena; „sklo“ = obracena (fasady HL2 maji bilou zed a tmave sklo -> lesk jen sklo okna).
        import own_alpha
        ha = ai_package.decode_alpha(base.winner(t).read(t))
        aw, ah, ar = ha[:3]
        A = own_alpha.bilinear([[float(row[x * 3]) for x in range(aw)] for row in ar], aw, ah, W, H)
        cw, ch, crgb = vtf2png.read_png_any(color)[:3]
        rows = []
        for y in range(H):
            row = bytearray(W * 4)
            row[0::4], row[1::4], row[2::4] = bytes(crgb[y][0::3]), bytes(crgb[y][1::3]), bytes(crgb[y][2::3])
            inv = opts["alfa"] == "sklo"
            row[3::4] = bytes(min(255, max(0, int(round(255 - v if inv else v)))) for v in A[y])
            rows.append(row)
        rgba = os.path.join(wd, "color_rgba.png")
        own_alpha.write_rgba(rgba, W, H, rows)
        run([PBRTOOL, "vtf", rgba, out_c, "dxt5", "color"], quiet=True)
        print("barva DXT5 + alfa HL2%s (maska odlesku, LightmappedGeneric: cerna = leskle)" % (" obracena" if opts["alfa"] == "sklo" else ""))
    else:
        run([PBRTOOL, "vtf", color, out_c, "dxt1", "color"], quiet=True)
    nb = "materials/%s.vtf" % (hl2_bump if shared else bump)
    a = ai_package.decode_alpha(base.winner(nb).read(nb)) if base.winner(nb) else None
    if nobump:
        pass
    elif planks:
        run([PBRTOOL, "vtf", nrm_p, out_n, "dxt5", "normal"], quiet=True)
        print("normala: planks (drazky spar/spoju, alfa = maska lesku hran) DXT5")
    elif a:
        aw, ah, arows = a[:3]
        amean = int(round(sum(row[x * 3] for row in arows for x in range(aw)) / float(aw * ah)))
        nrm_a = os.path.join(wd, "normal_rgba.png")
        run([PBRTOOL, "setalpha", nrm, nrm_a, amean], quiet=True)
        run([PBRTOOL, "vtf", nrm_a, out_n, "dxt5", "normal"], quiet=True)
        print("normala: alfa = prumer masky lesku HL2 %d (DXT5)" % amean)
    else:
        run([PBRTOOL, "vtf", nrm, out_n, "dxt1", "normal"], quiet=True)

    # (6. 11.) zmensena kopie faze 4 v 0_tex vyhrava nad hd_aa_vlastni_povrchy -> odsunout + nezmensovat znovu
    NL = chr(10)
    keep = os.path.join(ROOT, "out", "phase4_keep.txt")
    kt = open(keep, encoding="utf-8").read()
    for rel in {t, "materials/%s.vtf" % bump}:
        cp = os.path.join(srclib.CUSTOM, "0_tex", rel.replace("/", os.sep))
        if os.path.exists(cp):
            srclib.preserve(cp)
            print("0_tex: zmensena kopie %s odsunuta (vyhravala by)" % rel)
        if rel not in kt:
            open(keep, "a", encoding="utf-8").write(("" if kt.endswith(NL) else NL) + rel + NL)
            kt += NL + rel + NL

    # VMT
    sp = os.path.join(ROOT, "out", "scale_fix.json")
    full_scale = True   # plny scale_fix_update (74 s, vsechny mapy) jen kdyz je potreba
    if bv and hl2_bump and "meritko" in opts:
        # (6. 11., woodfloor008a) vlastni VMT i pro HL2 s normalou: meritko + odraz mimo _DX9 (patche mapy)
        full_scale = False
        k = float(opts["meritko"])
        sp_m = re.search(r'(?i)"?\$surfaceprop"?\s+"?([\w]+)', hl2_text)
        L = ['"LightmappedGeneric"', "{",
             "	// vlastni povrch (tools/own_surface.py, %s): %s, normala %s, meritko %g%s" % (
                 time.strftime("%d. %m."), os.path.relpath(src, ROOT).replace("\\", "/"),
                 "planks" if planks else "z jasu", k, ", odraz " + opts["odraz"] if "odraz" in opts else ", bez odrazu"),
             '	"$basetexture" "%s"' % tex, '	"$bumpmap" "%s"' % bump,
             '	"$basetexturetransform" "center 0 0 scale %g %g rotate 0 translate 0 0"' % (k, k),
             '	"$bumptransform" "center 0 0 scale %g %g rotate 0 translate 0 0"' % (k, k),
             '	"$surfaceprop" "%s"' % (sp_m.group(1) if sp_m else "default")]
        if "odraz" in opts:
            cube, tint = (opts["odraz"].split(",") + ["0.1"])[:2]
            L += (['	"$normalmapalphaenvmapmask" 1'] if (planks or a) else []) + [
                '	"$envmap" "%s"' % cube, '	"$envmapcontrast" 1', '	"$envmapsaturation" 1',
                '	"$envmaptint" "[ %s %s %s ]"' % (tint, tint, tint)]
        L.append("}")
        pv = os.path.join(DEST, v.replace("/", os.sep))
        srclib.preserve(pv)
        CRLF = chr(13) + chr(10)
        open(pv, "w", encoding="latin-1", newline="").write(CRLF.join(L) + CRLF)
        sf = json.load(open(sp, encoding="utf-8"))
        n = len(sf)
        sf = [x for x in sf if x["material"] != tex]
        if len(sf) != n:
            json.dump(sf, open(sp, "w", encoding="utf-8"), indent=1)
        print("VMT: vlastni s normalou, meritko %g, %s" % (k, "odraz " + opts["odraz"] if "odraz" in opts else "bez odrazu"))
    elif bv and (not hl2_bump or shared):
        full_scale = False   # vlastni VMT ma meritko samo, staci make_fixes (10 s) – zahodi pripadny VMT v 0_fixes
        pv = os.path.join(DEST, v.replace("/", os.sep))
        srclib.preserve(pv)
        open(pv, "w", encoding="latin-1", newline="").write(own_vmt(hl2_text, tex, None if nobump else bump, r))
        sf = json.load(open(sp, encoding="utf-8"))
        n = len(sf)
        sf = [x for x in sf if x["material"] != tex]
        if len(sf) != n:
            json.dump(sf, open(sp, "w", encoding="utf-8"), indent=1)
        print("VMT: vlastni %s, meritko %d" % ("bez normaly (relief v barve)" if nobump else "s normalou", r))
    else:
        # VMT z 0_fixes: kdyz uz ma zaznam se stejnym rozmerem textury, meritko se nemeni -> staci make_fixes
        sf = json.load(open(sp, encoding="utf-8")) if os.path.exists(sp) else []
        mine = [x for x in sf if x.get("tex") == t]
        if mine and all(x.get("w") == W for x in mine):
            full_scale = False
        print("VMT: z 0_fixes (HL2 ma normalu) – %s" % ("meritko beze zmeny" if not full_scale else "prepocet meritek"))

    mem[tex] = dict({k: opts[k] for k in OPTS if k in opts}, src=os.path.relpath(src, ROOT).replace("\\", "/"),
                    date=time.strftime("%Y-%m-%d"))
    json.dump(mem, open(MEMORY, "w", encoding="utf-8"), indent=1, ensure_ascii=False)
    print("obraz hotov za %.0f s: %s" % (time.time() - t0, color))

    if nasad:
        # (6. 11.) zastaraly out/mask_audit.json nechal make_fixes psat stary VMT do 0_fixes (prebil vlastni)
        run([PY, os.path.join(ROOT, "tools", "mask_audit.py")], quiet=True)
        run([PY, os.path.join(ROOT, "tools", "scale_fix_update.py" if full_scale else "make_fixes.py")], quiet=True)
        if os.path.exists(os.path.join(srclib.CUSTOM, "0_fixes", v.replace("/", os.sep))):
            print("POZOR: 0_fixes ma vlastni %s – prebije VMT z hd_aa_vlastni_povrchy (zkontrolovat)" % v)
        po = run([PY, os.path.join(ROOT, "tools", "check_all.py"), "po"], quiet=True)
        m = re.search(r"chybejici textury[^\n]*", po)
        print(m.group(0) if m else "check_all po: ?")
        if game_running():
            sys.exit("HRA BEZI – zdroj je hotovy, nasazeni: vpk_build.py nasad --ok")
        out = run([PY, os.path.join(ROOT, "tools", "vpk_build.py"), "nasad", "--ok"], quiet=True)
        print(out.strip().splitlines()[-1])
    print("celkem %.0f s" % (time.time() - t0))


if __name__ == "__main__":
    main()
