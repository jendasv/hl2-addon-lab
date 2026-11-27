# Reserve – candidates from the addon reserve

Module `AddonLab.Core.Reserve`. Source: `povrch.py` `rezerva()`; `tools\rezerva.py` (rating – outside v1),
`tools\install_rezerva.py` (installation – v1 **calls it as a process**, like the deploy pipeline; port in v2 together
with rating). Rule "addons first" (CLAUDE rule 11): candidates are always shown for every layer.

## 1. Reading (`rezerva(mat)`)
- Files `C:\addonlab\out\rezerva\*.json` in `glob` order (NTFS – alphabetical; C# sorts ordinal-ignore-case).
  `wid` = file name without extension (workshop id).
- Each JSON recursively: a dict with both keys `material` **and** `verdict` = record (`dict(o, id=wid)` – a copy with
  `id` appended at the end); any other dict → recurse into its values (key order); list → its items. A record is not
  descended into.
- Invalid JSON (`ValueError`) → skip the file.
- Index `material → [records]` in discovery order; cached for the whole run (the oracle never refreshes – app:
  invalidate when files in `out\rezerva\` change).
- Record keys (written by `rezerva.py`): `material`, `tex`, `w`, `h`, `bump`, `cur_label`, `cur_w`, `hl2_w`, `corr`,
  `gain`, `verdict` ∈ {`LEPSI`, `JINY OBSAH`, `ROZMAZANA`, `NEPRINOS`} (better / different content / blurry / no gain).
  Verdicts are data; the UI shows localized labels (ADR-14).

## 2. Sorting and output
`sorted(rz, key=lambda x: (x.get("verdict") != "LEPSI", -(x.get("corr") or 0)))` – stable; `LEPSI` first, then by
correlation descending. At most 3 go into prompt.txt and the event ([prompts.md](prompts.md) §3, [tasks.md](tasks.md) §2).

## 3. Installation (native since 26 Nov: dialog "Install from addon")
The prompt.txt block `REZERVA` stays (data format), but the UI no longer shows it: the card "Installed surfaces" has the
button **Install from addon (N)** that opens the candidate dialog (user 26 Nov).

- **Candidates** (`Core.Reserve.WorkshopIndex`): every addon of the workshop folder (`paths.Workshop`,
  `…\workshop\content\220\<id>`), `*_dir.vpk` or else the folder (only `materials/`), like `rezerva.open_addon`; title =
  name of its `*.txt`. Index in memory (all VPK directories ~2 MB); an addon is read again only when its VPK directory /
  folder time changes. Candidate = has `materials/<mat>.vmt` or the layer's base texture VTF. N on the button =
  `AddonCandidates.Count` (index only).
- **Rating** (`Core.Reserve.AddonCandidates`) – port of `rezerva.evaluate`: texture = `$basetexture` of the addon VMT, else the
  layer's base texture; `corr` = `samples.corr` over the 64 px previews against the HL2 texture of the layer (base game
  only), `gain` = `sharp` at 1024 px × width ratio / `sharp` of HL2 (no HL2 sharpness → 9.9), both rounded to 2;
  verdict: corr < 0.85 `JINY OBSAH`; w > hl2_w and gain < 1.3 `ROZMAZANA`; w ≤ width of what the game shows now
  `NEPRINOS`; else `LEPSI`. No HL2 texture → `NOVA`, decode error → `CHYBA`, VMT without its own texture → not rated.
  A reserve record (`out\rezerva\<id>.json`, same material) wins for corr / gain / verdict (`fromReserve`).
  Cached in memory per (id, addon stamp, material, base texture, current width).
- **Completeness** (rule 21 Oct): every texture the addon VMT uses (`install_rezerva.vmt_textures(used_only=True)`, all
  `analyze.TEX_KEYS`, comments dropped, `env_cubemap`/numbers/`[..]` skipped, `$parallaxmap $flowmap $fallbackmaterial`
  ignored) exists in the addon, a custom_src folder or the base game – else `complete=false` + `missing`, no install.
- **Deployed**: the custom_src winner (`SurfaceSources.Current`) is an addon folder `hd_ws_<id>` or `…_<id>`, or it holds the
  candidate's base texture byte for byte (older `install_rezerva.py` installs into `hd_ab_rezerva_lepsi`).
- **Order**: complete first, `LEPSI` first (`JINY OBSAH` and `CHYBA` last), corr descending, w×h descending, id.
- **Previews**: `kand_<id>_<stem>.png` (512 px) on listing, `kand_<id>_<stem>_2k.png` (2048 px) on Compare, in the task
  folder through `PreservingWriter`; rewritten only when the addon's VPK directory / folder is newer.
- **Install** (`SurfaceSwitch.InstallFromWorkshopAsync`): incomplete / no files → refused before anything runs; deploy lock
  → game closed → `check_all.py pred` → `NoteCurrent` → files (`install_rezerva` set: the VMT + every texture it names that
  the addon has; without a VMT the base texture and bump map) written to `custom_src\hd_ws_<id>\…` through
  `PreservingWriter`; a phase 4 copy `0_tex\<same path>` is moved away (Preserve; it would win) → history record of the
  addon with all copied files → the shared end of `ReinstallAddonAsync` (what wins over the addon moved away, pipeline
  with the full scale fix, winner check, state `NASAZENO … (addon hd_ws_<id>; …)`, history, `novy_<stem>.png`) → event
  `AddonInstalled`. Afterwards it is an ordinary addon tile of "Installed surfaces" (archive / install again).
- CLI: `al addons candidates <material>`, `al addons install <material> --id <workshop id>`.
