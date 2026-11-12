# Tasks – task creation (`make_task`) and the state machine

Module `AddonLab.Core.Tasks`. Source: `povrch.py` `make_task`, `tasks`. Formats: [formats.md](formats.md),
prompt.txt: [prompts.md](prompts.md). Corpus: `app\parity\korpus\ukoly\` (`povrchy\…` = resulting folders,
`udalosti.json` = inputs and `POVRCH:` lines; 8 F7 samples from `measure\*.log` in log-name order, a repeat of the
first sample, manual tasks `wood/woodshutters001a` and `plaster/plasterwall029c` with `--mapa=d2_coast_07`).

## 1. Input
`ev` from `samples_from` (`line`, `maps`, `pos`, `material`, optionally `ang`, `shot`) or a manual task
`{"material": <m>, "pos": [0,0,0], "maps": [<map>] | []}` (`povrch.py ukol`). A manual task has no `ang` → no ray.

## 2. Procedure (order matters – it determines the order of layers, events and keys)
1. `mat0 = base_material(material)[0]`, `mp = pick_map(ev)`, `raw = map_bsp(mp)` (if mp).
2. `eye = pos + (0,0,64)`. If raw and ang: `center, near = cone(raw, eye, ang)`;
   `hits` = first hits of `center` with a unique material, at most 4 (break when 4 are reached);
   `okoli` = `near` in insertion order without the material of `hits[0]` (maps (t, m, n) → hit dict).
3. `okoli = [h for h in hits + okoli if h.material != mat0]`, then de-duplicate by material (first occurrence).
   (The final `okoli` therefore also contains centre-ray hits other than mat0.)
4. `mats = [mat0]`. Overlays: if raw, hits and ang: point `hp = eye + view_dir(ang) * hits[0].vzdalenost` (rounded to
   0.1!), `prek = overlays_at(raw, hp)`; non-empty → event `PREKRYV nad <mat0>: <p1, p2>`, `mats = prek + [mat0]`.
   Note: `hits[0]` need not be mat0 (engine trace vs. our ray) – the overlay is looked up at the nearest face.
5. `a0 = analyze(mat0)`; **blend**: `shader.lower() == "worldvertextransition"` and `basetex2` →
   `mats = prek + [a0.basetex, a0.basetex2]` (names of **textures**, not VMTs – `analyze("nature/…")` is then called
   = the VMT with the same name as the texture; it exists in HL2) and the event
   `<mat0> je prolinaci (WorldVertexTransition): ukoly pro <m1> + <m2>[ + …]`.
6. Folder `d = UKOLY/<mat0 with / → _>`, `makedirs`.
7. Screenshot: if `ev` has no `shot` and the `SHOTS` folder exists → newest `*.jpg` (extension case-insensitive) with
   `time.time() - mtime < 120` (`max` by mtime; a tie = first in `os.listdir`). `shot` = `SHOTS/<shot>` only if it exists.
8. `vz = {"pos", "ang": ev.get("ang"), "datum": "%Y-%m-%d %H:%M:%S"}`; `known = {material: json_path}` over all tasks
   (`tasks()`; on duplicates the **last** one in tasks order wins).
9. For each `mat` in `mats`:
   - `a = analyze(mat)`, `stem = re.sub(r"[^a-z0-9]+", "_", mat.split("/")[-1])`.
   - **existing layer** (`mat in known` **and** `ev` has `ang` – a manual task therefore always creates the layer anew
     and overwrites it): load the JSON, `vzorky.append(vz)` (setdefault), save (full rewrite); `shot` → copy into the
     folder **of that layer** as `screen_<HHMMSS>.jpg`; remember `(mat, stav, folder)`; next mat.
   - `nz` = `normala[2]` of the first hit in `hits + okoli` with this material; for an overlay (`mat in prek` and hits) = `hits[0].normala[2]`.
   - If `a.basetex`: for `(BASE, "hl2"), (FS, "hra")`: winner of `materials/<basetex>.vtf` → `decode(…, 1024)` →
     `<lab>_<stem>.png`. (The PNGs are written even if the layer is skipped afterwards.)
   - No `hl2_rozmer` → event `<mat>: bez HL2 textury (<chyba|?>) – rucne`, next mat.
   - `opts, kat, floor, planks = recipe(a, nz)`; `txt, negs, pom = prompt_text(...)`.
   - `cmd = "own_surface.py surfaces/%s_01.png %s %s --nasad" % (stem, mat, " ".join(opts))` (two spaces when opts is empty).
   - `role`: overlay → `PŘEKRYV (kreslí se přes podklad <mat0>)`; blend → `textura <i> prolínacího <mat0>`,
     `i = mats.index(mat) + 1 - len(prek)`; otherwise `povrch`.
   - write `ukol_<stem>.json` (keys see formats §2; `stav = "ceka na obrazek"`, `vzorky = [vz]`). **Overwrites** an
     existing file of the same name without a backup (manual task, or the same stem from another material – trap).
   - REZERVA: candidates `rezerva(mat)` sorted, event `REZERVA <mat>: <id> <verdict> <%.2f corr>, …` (max 3).
   - prompt.txt section ([prompts.md](prompts.md) §3), `nove.append(mat)`.
10. `screen.jpg`: if `shot` and (new layers or `screen.jpg` does not exist) → copy (overwrite).
11. Events `DALSI VZOREK <mat> (stav: <stav>) -> <folder>` for existing layers.
12. No new section → stop (prompt.txt unchanged).
13. Header + footer, write/append prompt.txt ([prompts.md](prompts.md) §3–4), event
    `UKOL <mat0> (mapa <mp>, vrstvy: <nove>) -> <prompt.txt>`.

## 3. Task state machine
```
ceka na obrazek ──image──► [process_image] ──ok──► zdroj hotov, ceka na nasazeni ──deploy──► NASAZENO <dd. mm. HH:MM> (<result>)
                                 └──error──► CHYBA zpracovani (zpracovani_<stem>.log)
any state ──new/changed <stem>_NN.png──► [process_image] …
```
- On success `process_image` also sets `obrazek`. The state is saved only in `step` after the return (`json.dump` of the whole `u`).
- Deploy writes the state of all tasks whose `material` is in `pending` – even when the deploy failed (`CHYBA …` inside
  the parentheses). App: state `CHYBA nasazeni (<step>: <line>)` instead of `NASAZENO (CHYBA …)` – **deviation**,
  reason: the oracle reports a failed deploy as deployed. The app shows old `NASAZENO … (CHYBA …)` records as an error.
- The app adds (ADR-12): `zpracovano, ceka na potvrzeni` (two-step mode), `ceka na zavreni hry` – new values only.

## 4. Oracle traps (keep unless stated otherwise)
- A manual `ukol` overwrites an existing `ukol_<stem>.json` (without `ang` no existing layer is looked up).
- Stem collision: two materials with the same last segment (e.g. `nature/x` and `overlays/x`) → one JSON overwrites the
  other. App: **deviation** – on a stem collision with a different material, do not create the task and report an error
  (data protection, PLAN rule 1).
- `known` is computed once at the start.
- The "N vrstvy" header does not match after an append.
- `vzorky` of a manual task: `ang: null`.
