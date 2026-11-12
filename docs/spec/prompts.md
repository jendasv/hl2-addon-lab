# Prompty – šablona a `prompt.txt`

Moduly `AddonLab.Core.Prompts.Template` (texty jako JSON resource), `AddonLab.Core.Tasks.PromptFile` (bloky, hash).
Zdroj: `povrch.py` `SLOVA`, `KAT`, `prompt_text`, skládání v `make_task`. Korpus: `analyza\analyza.json` (`prompt`)
a `ukoly\povrchy\*\prompt.txt`.

## 1. Tabulky (resource `prompt_template.cs.json`, texty **přesně** jako v povrch.py)
- `SLOVA` – seznam dvojic (část názvu, popis), **první shoda** v pořadí: shutter, woodboard, floor, stair, step, roof,
  ceiling, door, window, trim, tile, wall, fence, pipe, plank, board, crate, sidewalk, road, ground.
- `KAT` – kategorie → (materiál česky, zvětrání, negativ navíc) pro wood, concrete, plaster, brick, metal, stone, tile, dirt.
- Výchozí (kategorie `None`): `(None, "povrch poškozený počasím, skvrny od vody, prach a nečistota, vybledlé barvy", "nový čistý povrch")`.
Texty převzít kopií ze zdroje (generátor resource ze `povrch.py` v testu, aby se nerozešly do cutoveru).

## 2. `prompt_text(a, kat, floor, planks, hits)` → (text, negativ, poměr)
```
pom = ratio(x1-x0, y1-y0)                    # z vyuzito
name = material.split("/")[-1]
popis = první SLOVA, kde k in name, jinak None
kmat, zvetr, neg = KAT.get(kat, výchozí)
obsah = " ".join(x for x in (popis, "(%s)" % kmat if kmat and popis else kmat) if x) or "[DOPLNIT: co je na hl2.png]"
if floor and "podlaha" not in obsah: obsah += ", vodorovná plocha (podlaha / chodník)"
smer = {"vodorovna": "hlavní linie (prkna, spáry, lamely) vedou vodorovně", "svisla": "… svisle"}.get(struktura)
L[0] = "Fotorealistická textura, pohled %s (ortogonálně, bez perspektivy): %s. " % ("kolmo shora" if floor else "přesně zepředu", obsah)
       + "Vyplňuje celý obrázek od okraje k okraji, poměr stran %s%s." % (pom, " na výšku" if y1-y0 > x1-x0 else "")
L[1] = "Rozvržení přesně podle přiloženého originálu (hl2.png): stejný počet a poloha prvků%s." % ("; " + smer if smer else "")
planks → + věta o prknech; overlays/ nebo decals/ → + věta o překryvu; jinak bezesva → + "Textura musí být bezešvá – …"
+ "Postapokalyptický svět, 20 let bez údržby: %s." % zvetr
+ věta o světle (pevný text)
text = "\n".join(L);  negativ = "%s, lesk, perspektiva, okolní scéna, rozmazání, text, vodoznak, osvětlení s ostrými stíny" % neg
```
`hits` se nepoužívá. Pomlčky „–“ a uvozovky jsou Unicode – soubor UTF-8.

## 3. `prompt.txt` – nový soubor (make_task)
Řádky spojené `\n`, na konci `\n`, zapsáno UTF-8 s BOM, `\n` → `\r\n`.
```
Vzorek: <mat0> – mapa <mp>, <n> vrstva|vrstvy|vrstev           (n==1 / n<5 / jinak; mp může být None → "None")
Pozice: setpos %.0f %.0f %.0f[; setang %.0f %.0f 0]             (setang jen když ev má ang)
Screenshot: <d>\screen.jpg                                      (i když screenshot neexistuje)
[Už rozpracované vrstvy (nový prompt se nedělá): <mat> (<stav>, <složka>), …]
<prázdný řádek>
<sekce vrstev>
----------------------------------------------------------------------      (70×"-")
Zásahy paprsku (od nejbližšího): <mat> (%.0f), … | -
Jiné povrchy v okolí zaměřovače (±10°, pozor na malé plochy před zdí): <mat> (%.0f), … | nic jiného
Jiný povrch: python app\legacy\povrch.py ukol <material> --mapa=<mp>
```
Sekce vrstvy (číslo = pořadí mezi **nově** zakládanými vrstvami):
```
======================================================================       (70×"=")
VRSTVA <k>: <mat> – <role>
======================================================================
<prázdný>
[REZERVA (pravidlo: nejdřív addony – před generováním zkontrolovat):
  addon <id>: <w>x<h>, <verdict> (shoda s HL2 <corr>, zisk detailu <gain>) -> python tools\install_rezerva.py <id> hd_ab_rezerva_lepsi --material=<mat>   (max 3)
<prázdný>]
PROMPT
<prázdný>
<text promptu, kde "\n" → "\n\n" (odstavce oddělené prázdným řádkem)>
<prázdný>
Negativně: <negativ>
<prázdný>
Přilož do generátoru: <d>\hl2_<stem>.png (rozvržení originálu)
Ve hře teď: <d>\hra_<stem>.png
Ulož jako: C:\addonlab\surfaces\<stem>_01.png (poměr <pom>, aspoň 1024 px)
<prázdný>
HL2 textura %dx%d, využito %d,%d–%d,%d, bezešvá|není bezešvá, struktura <s>[, normála]; ve hře teď <hra> <hra_rozmer>
Zpracování (spustí se samo, když hlídač běží): own_surface.py surfaces/<stem>_01.png <mat> <volby…> --nasad
<prázdný>
```
- REZERVA: `corr`/`gain` přes `%s` (repr floatu nebo `None`), `w`,`h` přes `%s`. Řazení kandidátů:
  `(verdict != "LEPSI", -(corr or 0))` stabilně. Řádek události `REZERVA` používá `%.2f` z `corr or 0`.
- `<hra_rozmer>` = Python repr seznamu `[2048, 2048]` nebo `None`; `<hra>` label nebo `None`.
- `<d>` = absolutní cesta složky úkolu (`os.path.join(UKOLY, …)` – zpětná lomítka).
- Text „Zpracování (spustí se samo, když hlídač běží)“ je v aplikaci zastaralý (ADR-12: instalace tlačítkem) –
  **ponechat do F8 beze změny** (parita); po cutoveru nový text = změna šablony s novým ADR.

## 4. Připojení k existujícímu `prompt.txt` („DALŠÍ VZOREK“)
```
old = open(pt, encoding="utf-8-sig").read().rstrip("\n").split("\n")      # čte s BOM, \r zůstává? viz pozn.
k = počet řádků old začínajících "VRSTVA "
přečíslovat nové sekce: VRSTVA <k+1>, …
add = ["", "#"*70, "DALŠÍ VZOREK %s: " % strftime("%d. %m. %H:%M") + head[1]] + sekce + tail
zapsat "\n".join(old + add) + "\n" (BOM, CRLF)
```
Pozn.: soubor se otevírá v textovém režimu bez `newline=` → univerzální konce řádků, `\r\n` se čte jako `\n`.
**Celý soubor se přepíše** (old + add) – ruční úpravy zůstanou, protože se vrací tak, jak byly přečteny (kromě
normalizace konců řádků na CRLF a odstranění koncových prázdných řádků `rstrip("\n")`). Hlavička (`Vzorek:`) se nemění –
počet vrstev v ní pak neodpovídá (past orákula).

## 5. Bloky pro aplikaci (PLAN §7.3) – `PromptFile`
Parser rozdělí text (po dekódování, konce řádků zachované v modelu) na bloky:
1. **hlavička** – od začátku po řádek před prvním `======` (70×`=`);
2. **VRSTVA n** – od `======` / `VRSTVA n: …` / `======` až po řádek před dalším `======`, `----------` (70×`-`)
   nebo `######` (70×`#`); obsahuje podbloky: REZERVA, PROMPT (od řádku začínajícího `PROMPT` po `Negativně:`),
   `Negativně:` (jeden řádek), technické řádky (`Přilož…`, `Ve hře teď…`, `Ulož jako…`, `HL2 textura…`, `Zpracování…`);
3. **patička** – od `----------` po další `######` nebo konec;
4. **DALŠÍ VZOREK** – od prázdného řádku před `######` přes řádek `DALŠÍ VZOREK …` (pak opět vrstvy a patička).

Kritéria:
- `serialize(parse(x)) == x` bajtově pro všechny `prompt.txt` v `app\data\povrchy\` a v korpusu (BOM, CRLF, koncový CRLF,
  i soubory ručně upravené Claudem – např. `PROMPT (upřesněno Claudem …)`, sloučené odstavce).
- Hash bloku: SHA-256 bajtů bloku v UTF-8 (bez BOM, konce řádků jak jsou v souboru), hex malými, uložený v
  `ukol_<stem>.json` jako `prompt_hash` = `{ "vrstva": <hash bloku VRSTVA dané vrstvy>, "prompt": <hash podbloku PROMPT+Negativně> }`
  (nový klíč – staré úkoly ho nemají → blok se bere jako **ručně upravený**, aplikace ho nepřepíše a nabídne diff).
- Vrstva se v souboru najde podle řádku `VRSTVA <n>: <material> – …` (materiál, ne číslo – po připojení se čísla posouvají).
  Vrstva v souboru víckrát (opakované `ukol`) → bere se **poslední** výskyt.
- Připojení nového bloku = jen na konec, stejným textem jako orákulum (§4), ale **bez přepisu zbytku souboru**
  (append bajtů) – výsledek je bajtově stejný jako orákulum, pokud původní soubor končil právě jedním CRLF; jinak
  orákulum ořízne koncové prázdné řádky – aplikace je ponechá (odchylka: aplikace nemaže ruční text; zapsáno do testů).
