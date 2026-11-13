# Prompts – template and `prompt.txt`

Modules `AddonLab.Core.Prompts.Template` (texts as a JSON resource), `AddonLab.Core.Tasks.PromptFile` (blocks, hash).
Source: `povrch.py` `SLOVA`, `KAT`, `prompt_text`, assembly in `make_task`. Corpus: `analyza\analyza.json` (`prompt`) and
`ukoly\povrchy\*\prompt.txt`.

The prompt content is **Czech data** for the image generator, not UI text – it is not localized (ADR-14).

## 1. Tables (resource `prompt_template.cs.json`, texts **exactly** as in povrch.py)
- `SLOVA` – list of pairs (part of name, description), **first match** in order: shutter, woodboard, floor, stair, step,
  roof, ceiling, door, window, trim, tile, wall, fence, pipe, plank, board, crate, sidewalk, road, ground.
- `KAT` – category → (material in Czech, weathering, extra negative) for wood, concrete, plaster, brick, metal, stone, tile, dirt.
- Default (category `None`): `(None, "povrch poškozený počasím, skvrny od vody, prach a nečistota, vybledlé barvy", "nový čistý povrch")`.
Copy the texts from the source (a test generates the resource from `povrch.py` so they cannot diverge before cutover).

## 2. `prompt_text(a, kat, floor, planks, hits)` → (text, negative, ratio)
```
pom = ratio(x1-x0, y1-y0)                    # from vyuzito
name = material.split("/")[-1]
popis = first SLOVA entry where k in name, else None
kmat, zvetr, neg = KAT.get(kat, default)
obsah = " ".join(x for x in (popis, "(%s)" % kmat if kmat and popis else kmat) if x) or "[DOPLNIT: co je na hl2.png]"
if floor and "podlaha" not in obsah: obsah += ", vodorovná plocha (podlaha / chodník)"
smer = {"vodorovna": "hlavní linie (prkna, spáry, lamely) vedou vodorovně", "svisla": "… svisle"}.get(struktura)
L[0] = "Fotorealistická textura, pohled %s (ortogonálně, bez perspektivy): %s. " % ("kolmo shora" if floor else "přesně zepředu", obsah)
       + "Vyplňuje celý obrázek od okraje k okraji, poměr stran %s%s." % (pom, " na výšku" if y1-y0 > x1-x0 else "")
L[1] = "Rozvržení přesně podle přiloženého originálu (hl2.png): stejný počet a poloha prvků%s." % ("; " + smer if smer else "")
planks → + sentence about planks; overlays/ or decals/ → + sentence about the overlay; else bezesva → + "Textura musí být bezešvá – …"
+ "Postapokalyptický svět, 20 let bez údržby: %s." % zvetr
+ sentence about lighting (fixed text)
text = "\n".join(L);  negative = "%s, lesk, perspektiva, okolní scéna, rozmazání, text, vodoznak, osvětlení s ostrými stíny" % neg
```
`hits` is unused. Dashes "–" and quotes are Unicode – the file is UTF-8.

## 3. `prompt.txt` – new file (make_task)
Lines joined with `\n`, trailing `\n`, written as UTF-8 with BOM, `\n` → `\r\n`.
```
Vzorek: <mat0> – mapa <mp>, <n> vrstva|vrstvy|vrstev           (n==1 / n<5 / otherwise; mp may be None → "None")
Pozice: setpos %.0f %.0f %.0f[; setang %.0f %.0f 0]             (setang only if ev has ang)
Screenshot: <d>\screen.jpg                                      (even if the screenshot does not exist)
[Už rozpracované vrstvy (nový prompt se nedělá): <mat> (<stav>, <folder>), …]
<empty line>
<layer sections>
----------------------------------------------------------------------      (70×"-")
Zásahy paprsku (od nejbližšího): <mat> (%.0f), … | -
Jiné povrchy v okolí zaměřovače (±10°, pozor na malé plochy před zdí): <mat> (%.0f), … | nic jiného
Jiný povrch: python app\legacy\povrch.py ukol <material> --mapa=<mp>
```
Layer section (number = position among the **newly** created layers):
```
======================================================================       (70×"=")
VRSTVA <k>: <mat> – <role>
======================================================================
<empty>
[REZERVA (pravidlo: nejdřív addony – před generováním zkontrolovat):
  addon <id>: <w>x<h>, <verdict> (shoda s HL2 <corr>, zisk detailu <gain>) -> python tools\install_rezerva.py <id> hd_ab_rezerva_lepsi --material=<mat>   (max 3)
<empty>]
PROMPT
<empty>
<prompt text where "\n" → "\n\n" (paragraphs separated by an empty line)>
<empty>
Negativně: <negative>
<empty>
Přilož do generátoru: <d>\hl2_<stem>.png (rozvržení originálu)
Ve hře teď: <d>\hra_<stem>.png
Ulož jako: C:\addonlab\surfaces\<stem>_01.png (poměr <pom>, aspoň 2048 px)
<empty>
HL2 textura %dx%d, využito %d,%d–%d,%d, bezešvá|není bezešvá, struktura <s>[, normála]; ve hře teď <hra> <hra_rozmer>
Zpracování (spustí se samo, když hlídač běží): own_surface.py surfaces/<stem>_01.png <mat> <options…> --nasad
<empty>
```
- REZERVA: `corr`/`gain` via `%s` (float repr or `None`), `w`,`h` via `%s`. Candidate order:
  `(verdict != "LEPSI", -(corr or 0))`, stable. The `REZERVA` event line uses `%.2f` of `corr or 0`.
- `<hra_rozmer>` = Python list repr `[2048, 2048]` or `None`; `<hra>` label or `None`.
- `<d>` = absolute path of the task folder (`os.path.join(UKOLY, …)` – backslashes).
- The text "Zpracování (spustí se samo, když hlídač běží)" is outdated in the app (ADR-12: install by button) – **keep it
  unchanged until F8** (parity); after cutover a new text = template change with a new ADR.

## 4. Appending to an existing `prompt.txt` ("DALŠÍ VZOREK")
```
old = open(pt, encoding="utf-8-sig").read().rstrip("\n").split("\n")
k = number of lines in old starting with "VRSTVA "
renumber new sections: VRSTVA <k+1>, …
add = ["", "#"*70, "DALŠÍ VZOREK %s: " % strftime("%d. %m. %H:%M") + head[1]] + sections + tail
write "\n".join(old + add) + "\n" (BOM, CRLF)
```
The file is opened in text mode without `newline=` → universal newlines, `\r\n` is read as `\n`.
**The whole file is rewritten** (old + add) – manual edits survive because they are written back as read (except for
newline normalization to CRLF and removal of trailing empty lines by `rstrip("\n")`). The header (`Vzorek:`) is not
changed – its layer count then no longer matches (oracle trap).

## 5. Blocks for the app (PLAN §7.3) – `PromptFile`
The parser splits the text (after decoding, newlines preserved in the model) into blocks:
1. **header** – from the start up to the line before the first `======` (70×`=`);
2. **VRSTVA n** – from `======` / `VRSTVA n: …` / `======` up to the line before the next `======`, `----------`
   (70×`-`) or `######` (70×`#`); it contains sub-blocks: REZERVA, PROMPT (from the line starting with `PROMPT` up to
   `Negativně:`), `Negativně:` (one line), technical lines (`Přilož…`, `Ve hře teď…`, `Ulož jako…`, `HL2 textura…`, `Zpracování…`);
3. **footer** – from `----------` up to the next `######` or the end;
4. **DALŠÍ VZOREK** – from the empty line before `######` through the `DALŠÍ VZOREK …` line (then layers and a footer again).

Criteria:
- `serialize(parse(x)) == x` byte for byte for every `prompt.txt` in `app\data\povrchy\` and in the corpus (BOM, CRLF,
  trailing CRLF, including files edited by Claude – e.g. `PROMPT (upřesněno Claudem …)`, merged paragraphs).
- Block hash: SHA-256 of the block bytes in UTF-8 (without BOM, newlines as in the file), lowercase hex, stored in
  `ukol_<stem>.json` as `prompt_hash` = `{ "vrstva": <hash of the layer's VRSTVA block>, "prompt": <hash of the PROMPT+Negativně sub-block> }`
  (a new key – old tasks do not have it → the block is treated as **manually edited**; the app does not overwrite it and offers a diff).
- A layer is located by the line `VRSTVA <n>: <material> – …` (by material, not number – numbers shift after appends).
  If a layer occurs several times (repeated `ukol`), the **last** occurrence wins.
- Adding a block = append only, with the same text as the oracle (§4), but **without rewriting the rest of the file**
  (byte append) – the result is byte-identical to the oracle if the original file ended with exactly one CRLF; otherwise
  the oracle strips trailing empty lines while the app keeps them (deviation: the app never removes manual text; covered by tests).
