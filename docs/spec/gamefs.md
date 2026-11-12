# GameFs – game file system (port of `srclib`)

Lessons: `C:\addonlab\lessons\source-filesystem.md`. Module `AddonLab.Core.GameFs`.

## 1. Paths (srclib constants → app settings)
| srclib | value | |
|---|---|---|
| `STEAMAPPS` | `C:\Program Files (x86)\Steam\steamapps` | |
| `MOD` | `…\sourcemods\HL2MMod_HL2` | console.log, screenshots, addonlab_vpk |
| `MMOD_BASE` | `…\sourcemods\HL2MMod` | |
| `PAK` | `MOD\addonlab_vpk\pak_dir.vpk` | |
| `CUSTOM` | `C:\addonlab\custom_src` **if both `PAK` and `custom_src` exist**, otherwise `MOD\custom` | |
| `HL2` | `…\common\Half-Life 2` | |
| `SDK` | `…\common\Source SDK Base 2013 Singleplayer` | |

## 2. `norm(p)`
`\` → `/`, `strip()`, `lower()`, collapse `//` → `/` (repeatedly), strip the leading `/`. Key of all indexes.

## 3. Sources (`Source`)
- `dir`: recursive `os.walk`, key `norm(relpath)`, value = size. `getsize` error → skip the file.
- `vpk`: `VPK(path)`; a missing file/folder → empty source (no error).
- `read(rel)` whole file, `read_head(rel, n)` first n bytes.

### VPK (v1 and v2)
Header `<III` sig `0x55AA1234`, version, tree size; header length 12 (v1) / 28 (v2); data after the tree starts at
`hdr + tree`. Tree: `ext\0` → `dir\0` → `name\0` → 18 B `<IHHIIH` (crc, preload, archive, offset, length, terminator)
+ preload bytes; an empty string ends a level. Full path: `dir + "/"` only if `dir.strip()` is non-empty (VPK uses `" "`
for the root), `"." + ext` only if `ext.strip()` is non-empty. Key `norm(full)`.
Reading: `ln == 0` → preload only; archive `0x7FFF` → data inside `_dir.vpk` at `data_base + off`; otherwise
`<base>_%03d.vpk` (base = path without `_dir.vpk`). `size = ln + len(preload)`. Offsets as `long`.

## 4. Source order
**GAME (`FS` in povrch.py):** `[Source(a, "dir", CUSTOM\a) for a in custom_addons()] + base_sources()`.
`custom_addons()`: subfolders of `CUSTOM`, sorted with `key=str.lower` (stable) – in custom_src including `0_fixes`, `zz_merged`, … .
**BASE:** `base_sources()` only.

`base_sources()` – order (existing files/folders only, others skipped):
1. `mod:scripts-root` dir `MOD\scripts`
2. `mod:loose` dir `MOD` – filter out keys starting with `custom/`, `vpks/`, `save/`, `screenshots/`, `addonlab_vpk/`
3. `mod:VPKs/Art`, `mod:VPKs/Misc` (`MOD\VPKs\Art_dir.vpk`, `Misc_dir.vpk`)
4. `mmod:VPKs/Art`, `mmod:VPKs/Audio`, `mmod:VPKs/Misc`
5. `mmod:loose` dir `MMOD_BASE` – without `vpks/`, `bin/`, `bin_episodic/`
6. for `hl2` (HL2) then `sdk` (SDK): `hl2_sound_vo_english`, `hl2_pak`, `hl2_textures`, `hl2_sound_misc`, `hl2_misc` (`<root>\hl2\<v>_dir.vpk`), then `platform_misc` (`<root>\platform\platform_misc_dir.vpk`)
7. for `hl2`, then `sdk`: `<tag>:hl2-loose` dir `<root>\hl2`, `<tag>:platform-loose` dir `<root>\platform`

Note: `mod:loose` = the whole mod folder; it is indexed completely, including loose `maps/` and `materials/`.
The `addonlab_vpk` pak is not in BASE (it is a copy of custom_src) – "what the game actually reads" in the oracle =
custom_src + base.

## 5. `FileSystem`
`index: path → [Source…]` in source order. `winner(rel)` = first, `providers(rel)` = all, `exists(rel)`.
`Source.label` is printed (`r["hra"]` in the analysis = label of the winner, e.g. `hd_ai_povrchy`, `hl2:hl2_textures`).

Performance: the oracle builds the FS once per watcher run (`fs()` cache) – **it does not see custom_src changes while
the watcher runs** (trap; the app must invalidate the FS after deploy/processing or watch custom_src with FSW).

## 6. `decode_text(raw)`
UTF-16 BOM (`FF FE`/`FE FF`) → UTF-16; UTF-8 BOM is stripped; try UTF-8, on error latin-1.

## 7. `vtf_info(raw)` (the first 96 B suffice)
Signature `VTF\0`, otherwise `{"error": …}`. `<IIIHHIHH>` from offset 4: version major/minor, hsize, w, h, flags, frames,
first; `fmt` `<i` @52; `mips` = byte @56; `depth` `<H` @63 (only ≥ 7.2, 0 → 1); `faces` = 6 or 7 for ENVMAP (0x4000)
(6 if ≥ 7.5 or first == 0xFFFF). Format table and `mip_bytes`: [imaging.md](imaging.md) §1. Output dict (`version`
"7.2", `w`, `h`, `format` name, `fmt_id`, `mips`, `flags`, `flagnames`, `data_bytes`, `vram_bytes`, `pow2`).
povrch.py uses only `w`, `h`.

## 8. `preserve(path)` → `Core.Preserve`
Only files under `CUSTOM` (comparison `abspath.lower().startswith(CUSTOM.lower())`), otherwise nothing happens. Target:
`C:\addonlab\removed\prepsano\<YYYYMMDD>\<relpath to CUSTOM>`; if it exists, `.<HHMMSS>` is appended. `shutil.move`
(keeps mtime). No journal (journal.json belongs to `cleanup.py`).

**App extension** (PLAN rule 1 – everything via Preserve): same location for files under `CUSTOM`; for files elsewhere
(e.g. `deploy.lock` of a dead holder, block rewrite of `prompt.txt`) `removed\prepsano\<YYYYMMDD>\_app\<path relative to
C:\addonlab>`. Name collision → `.<HHMMSS>`, further collision → `.<HHMMSS>_<n>` (the oracle would overwrite within the
same second – not acceptable in the app). Tests: F1.
