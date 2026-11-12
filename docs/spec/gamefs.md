# GameFs – souborový systém hry (port `srclib`)

Zkušenosti: `C:\addonlab\lessons\source-filesystem.md`. Modul `AddonLab.Core.GameFs`.

## 1. Cesty (konstanty srclib → nastavení aplikace)
| srclib | hodnota | |
|---|---|---|
| `STEAMAPPS` | `C:\Program Files (x86)\Steam\steamapps` | |
| `MOD` | `…\sourcemods\HL2MMod_HL2` | console.log, screenshots, addonlab_vpk |
| `MMOD_BASE` | `…\sourcemods\HL2MMod` | |
| `PAK` | `MOD\addonlab_vpk\pak_dir.vpk` | |
| `CUSTOM` | `C:\addonlab\custom_src`, **když existuje `PAK` i `custom_src`**, jinak `MOD\custom` | |
| `HL2` | `…\common\Half-Life 2` | |
| `SDK` | `…\common\Source SDK Base 2013 Singleplayer` | |

## 2. `norm(p)`
`\` → `/`, `strip()`, `lower()`, zdvojená `//` → `/` (opakovaně), odstranit úvodní `/`. Klíč všech indexů.

## 3. Zdroje (`Source`)
- `dir`: rekurzivní `os.walk`, klíč `norm(relpath)`, hodnota velikost. Chyba `getsize` → soubor vynechat.
- `vpk`: `VPK(path)`; neexistující soubor/adresář → prázdný zdroj (žádná chyba).
- `read(rel)` celý soubor, `read_head(rel, n)` prvních n bajtů.

### VPK (v1 i v2)
Hlavička `<III` sig `0x55AA1234`, verze, velikost stromu; délka hlavičky 12 (v1) / 28 (v2); data za stromem začínají
na `hdr + tree`. Strom: `ext\0` → `dir\0` → `name\0` → 18 B `<IHHIIH` (crc, preload, archiv, offset, délka, terminátor)
+ preload bajty; prázdný řetězec ukončuje úroveň. Plná cesta: `dir + "/"` jen když `dir.strip()` není prázdný (VPK
používá `" "` pro kořen), `"." + ext` jen když `ext.strip()` neprázdný. Klíč `norm(full)`.
Čtení: `ln == 0` → jen preload; archiv `0x7FFF` → data v `_dir.vpk` na `data_base + off`; jinak `<base>_%03d.vpk`
(base = cesta bez `_dir.vpk`). `size = ln + len(preload)`. Offsety `long`.

## 4. Pořadí zdrojů
**HRA (`FS` v povrch.py):** `[Source(a, "dir", CUSTOM\a) for a in custom_addons()] + base_sources()`.
`custom_addons()`: podsložky `CUSTOM`, řazené `key=str.lower` (stabilně) – v custom_src i `0_fixes`, `zz_merged`, … .
**BASE:** jen `base_sources()`.

`base_sources()` – pořadí (existující soubory/složky, jinak vynechat):
1. `mod:scripts-root` dir `MOD\scripts`
2. `mod:loose` dir `MOD` – odfiltrovat klíče začínající `custom/`, `vpks/`, `save/`, `screenshots/`, `addonlab_vpk/`
3. `mod:VPKs/Art`, `mod:VPKs/Misc` (`MOD\VPKs\Art_dir.vpk`, `Misc_dir.vpk`)
4. `mmod:VPKs/Art`, `mmod:VPKs/Audio`, `mmod:VPKs/Misc`
5. `mmod:loose` dir `MMOD_BASE` – bez `vpks/`, `bin/`, `bin_episodic/`
6. pro `hl2` (HL2) pak `sdk` (SDK): `hl2_sound_vo_english`, `hl2_pak`, `hl2_textures`, `hl2_sound_misc`, `hl2_misc` (`<root>\hl2\<v>_dir.vpk`), pak `platform_misc` (`<root>\platform\platform_misc_dir.vpk`)
7. pro `hl2`, pak `sdk`: `<tag>:hl2-loose` dir `<root>\hl2`, `<tag>:platform-loose` dir `<root>\platform`

Pozn.: `mod:loose` = celá složka módu (stovky MB názvů); indexuje se celá, i `maps/`, `materials/` volně ležící.
Pak `addonlab_vpk` v BASE není (je to kopie custom_src) – „co hra opravdu čte“ v orákulu = custom_src + base.

## 5. `FileSystem`
`index: path → [Source…]` v pořadí zdrojů. `winner(rel)` = první, `providers(rel)` = všichni, `exists(rel)`.
`Source.label` se vypisuje (`r["hra"]` v rozboru = label vítěze, např. `hd_ai_povrchy`, `hl2:hl2_textures`).

Výkon: orákulum staví FS jednou za běh hlídače (`fs()` cache) – **změny v custom_src za běhu hlídače nevidí** (past;
aplikace má FS invalidovat po nasazení/zpracování nebo FSW na custom_src).

## 6. `decode_text(raw)`
BOM UTF-16 (`FF FE`/`FE FF`) → UTF-16; BOM UTF-8 se odstraní; pokus UTF-8, při chybě latin-1.

## 7. `vtf_info(raw)` (stačí prvních 96 B)
Signatura `VTF\0`, jinak `{"error": …}`. `<IIIHHIHH>` od 4: verze major/minor, hsize, w, h, flags, frames, first;
`fmt` `<i` @52; `mips` = bajt @56; `depth` `<H` @63 (jen ≥ 7.2, 0 → 1); `faces` = 6 nebo 7 u ENVMAP (0x4000)
(6 když ≥ 7.5 nebo first == 0xFFFF). Tabulka formátů a `mip_bytes`: [imaging.md](imaging.md) §1. Výstup dict
(`version` "7.2", `w`, `h`, `format` jméno, `fmt_id`, `mips`, `flags`, `flagnames`, `data_bytes`, `vram_bytes`, `pow2`).
V povrch.py se používá jen `w`, `h`.

## 8. `preserve(path)` → `Core.Preserve`
Jen soubory pod `CUSTOM` (porovnání `abspath.lower().startswith(CUSTOM.lower())`), jinak nic. Cíl:
`C:\addonlab\removed\prepsano\<YYYYMMDD>\<relpath vůči CUSTOM>`; existuje-li, přidá se `.<HHMMSS>`.
`shutil.move` (zachová mtime). Žádný journal (journal.json patří `cleanup.py`).

**Rozšíření v aplikaci** (PLAN pravidlo 1 – vše přes Preserve): stejné umístění pro soubory pod `CUSTOM`; pro soubory
jinde (např. `deploy.lock` mrtvého držitele, přepis `prompt.txt` blokem) `removed\prepsano\<YYYYMMDD>\_app\<relativní
cesta vůči C:\addonlab>`. Kolize jménem → `.<HHMMSS>`, při další kolizi `.<HHMMSS>_<n>` (orákulum by v téže sekundě
přepsalo – v aplikaci nepřípustné). Testy: F1.
