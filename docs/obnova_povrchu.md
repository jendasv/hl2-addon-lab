# Obnova povrchů (textur ploch map) – popis featury

Podklad pro desktop aplikaci. Popisuje stav k 12. 11. 2026, jak je implementován ve skriptech `C:\addonlab\tools\`.
Zdroj pravdy je kód: `C:\addonlab\app\legacy\povrch.py` (hlídač a úkoly; do 12. 11. `tools\povrch.py`), `tools\own_surface.py` (zpracování obrázku),
`tools\tile_prep.py` (příprava bezešvé dlaždice). Zkušenosti a pasti: `lessons\surfaces.md`.

---

## 1. Účel

Hráč chodí po mapě HL2 (MMod) a narazí na povrch, který vypadá zastarale: rozmazaná, nízko rozlišená textura z roku 2004.
Featura umožní **jedním stiskem klávesy ve hře** povrch „nasnímat“. Z toho vznikne úkol s hotovým promptem pro AI
generátor obrázků. Hotový obrázek se pak **automaticky zpracuje na texturu Source enginu a nasadí do hry**.

Vizuální cíl je postapokalyptický svět „20 let bez údržby“ (zvětralé, prašné, vybledlé povrchy) se střídmým leskem.
Rozvržení musí zůstat stejné jako u originálu HL2: počet prken, spáry, okna a lamely musí sedět na geometrii mapy.

Generátor obrázků je dnes **ChatGPT** (ručně, viz kapitola 8).

Hlavní myšlenka: **hráč vybírá, AI generuje, skripty dělají všechno technické.** Uživatel nemusí znát VMT, VTF,
měřítka ani BSP.

---

## 2. Celkový tok

```
 ┌──────────── HRA (hl2.exe, -console -condebug) ─────────────┐
 │ hráč míří na povrch → F7                                    │
 │   echo ##POVRCH## ; getpos ; mat_crosshair ; jpeg           │
 └──────────────┬──────────────────────────────────────────────┘
                │ console.log (+ screenshots\*.jpg)
                ▼
 ┌──────────── HLÍDAČ (povrch.py watch, smyčka á 2 s) ─────────┐
 │ 1. najde značku → pozice, úhel, materiál, screenshot         │
 │ 2. vybere mapu → načte BSP → paprsek + kužel → zásahy        │
 │ 3. překryvy (info_overlay) v bodě zásahu                     │
 │ 4. prolínací materiál (WorldVertexTransition) → 2 textury    │
 │ 5. rozbor každé vrstvy (HL2 VTF) → recept + prompt           │
 │ 6. založí složku povrchy\<materiál>\ (prompt.txt, PNG, JSON) │
 └──────────────┬──────────────────────────────────────────────┘
                │ uživatel: prompt + hl2_*.png → AI generátor
                │ výsledek uloží do surfaces\<vrstva>_01.png
                ▼
 ┌──────────── HLÍDAČ – zpracování ────────────────────────────┐
 │ 7. nový PNG v surfaces\ → own_surface.py s volbami úkolu     │
 │    (upscale, pbrtool, normála, VTF, VMT) → zdroj custom_src  │
 │ 8. hra neběží? → deploy (mask_audit, make_fixes, check_all,  │
 │    vpk_build nasad --ok) ; jinak čeká na zavření hry         │
 └──────────────┬──────────────────────────────────────────────┘
                ▼
           test ve hře (setpos z prompt.txt) → spokojen / nový obrázek _02
```

---

## 3. Snímání ve hře

### 3.1 Předpoklady
- Hra se spouští s parametry `-console -condebug`. Engine pak zapisuje konzoli do
  `C:\Program Files (x86)\Steam\steamapps\sourcemods\HL2MMod_HL2\console.log`. **Jiný kanál ze hry ven není.**
- Klávesa F7 je nabindovaná v `custom_src\0_fixes\cfg\autoexec.cfg`. Soubor generuje `tools\make_fixes.py`, řádek ~343:
  ```
  bind "F7" "echo ##POVRCH##; getpos; mat_crosshair; jpeg"
  ```

### 3.2 Co F7 zapíše do logu
| příkaz | výstup v console.log | k čemu |
|---|---|---|
| `echo ##POVRCH##` | `##POVRCH##` | značka začátku vzorku |
| `getpos` | `setpos X Y Z;setang P Y R` | pozice nohou hráče a úhel pohledu |
| `mat_crosshair` | `hit material "maps/d2_coast_07/nature/blend..._12_-34_56"` nebo `"wood/woodfloor007a"` | materiál pod zaměřovačem (trasa enginu) |
| `jpeg` | `Wrote 'screenshots/d2_coast_070012.jpg'` | screenshot (`HL2MMod_HL2\screenshots\`) |

### 3.3 Parsování (`samples_from`)
- Hledá řádek se značkou `##POVRCH##`. V následujících 12 řádcích čte `setpos`, `setang`, `hit material` a název jpg.
- Vzorek je platný, když má pozici a materiál.
- **Mapa** se určuje z dřívějších řádků logu: `Loading game from //MOD/save/X.HL1`, `map X` nebo `Map: X`.
  Prohledá se BSP, které obsahuje název materiálu.
- Materiál `maps/<mapa>/<mat>_x_y_z` je patch cubemapy. Z něj se bere základní materiál a mapa.
- Screenshot: když název není v logu, vezme se nejnovější jpg mladší než 2 minuty.

### 3.4 Pasti snímání (důležité pro aplikaci)
- **Značka se může přilepit na předchozí řádek.** Výstup F6 (`ent_dump: no such entity`) nekončí novým řádkem, takže v logu vznikne
  `ent_dump: no such entity##POVRCH##`. Řešení: při každém průchodu se znovu čte posledních 30 řádků a zpracované
  vzorky se poznají podle čísla řádku (`state["hotove"]`).
- Zkrácený nebo smazaný log se čte znovu od začátku.
- Při prvním startu hlídače se staré vzorky v logu nezpracují.
- `mat_crosshair` často vrátí **zeď ZA malou plochou** (okenice o 30 j vedle). Proto se navíc střílí vlastní paprsek a
  kužel (viz 4.2) a v prompt.txt je seznam zásahů a okolí.
- **Překryvy (info_overlay)** trasa ani paprsek nezasáhnou, protože se kreslí přes plochu. Musí se hledat zvlášť (4.3).
- Uživatel občas použije Steam F12 místo F7. Takový screenshot je ve
  `C:\Program Files (x86)\Steam\userdata\<id>\760\remote\<appid>\screenshots\`, ale bez značky v logu.

---

## 4. Analýza vzorku (`povrch.py make_task`)

### 4.1 Souborový systém hry
`srclib.FileSystem` simuluje search paths Source enginu:
- **HRA** = všechny addony v `custom_src` a základ hry; vyhrává první v pořadí, stejně jako ve hře.
- **BASE** = jen základ HL2, tedy originál.

Z obou se čtou VMT, VTF i BSP. Výsledek je „co je originál“ a „co hra opravdu načte teď“.

### 4.2 Paprsek po plochách mapy
- BSP se čte přímo: lumpy faces 7 a 58 (HDR), planes, verts, edges, surfedges, texinfo, texdata a stringtable.
- Plochy s příznaky nodraw, hint a skip se vynechají.
- Oko je ve výšce `pos.z + 64`. Ze směru `setang` se spočítá paprsek a najdou se plochy otočené k hráči, seřazené podle vzdálenosti.
- **Kužel**: dalších 24 paprsků ve vzdálenosti ±3, 6 a 10° (8 směrů). Dává „jiné povrchy v okolí zaměřovače“.
- Materiály `tools/*` se ignorují.

### 4.3 Překryvy (info_overlay, lump 45)
- Záznam `doverlay_t` má 352 B. Offsety: texinfo +4, UVPoints +280 (4× vec3), origin +328, basis normal +340.
- Bod zásahu se promítne do roviny překryvu (tolerance 16 j). Pak se testuje, jestli leží uvnitř čtyřúhelníku UV bodů.
- Je-li uvnitř, je **překryv hlavní vrstva**, protože ho hráč vidí. Podklad je další vrstva.
- Příklad: cesta na d2_coast_07 je řetěz překryvů. Uprostřed leží `overlays/gravelpath01a`, na koncích `gravelpath01b`
  s roztřepeným okrajem. **Všechny díly musí vzniknout ze stejného obrázku**, jinak mají konce jinou texturu.

### 4.4 Prolínací materiál terénu
Shader `WorldVertexTransition` má `$basetexture` a `$basetexture2` (např. tráva a štěrk). Každá textura má v HL2 vlastní
VMT, takže **vznikají 2 úkoly**. K tomu se přidají případné překryvy, takže jeden vzorek může mít 3–4 vrstvy.

### 4.5 Rozbor textury (`analyze`)
Pro každou vrstvu se z originálu HL2 a z verze ve hře spočítá:

| klíč | význam |
|---|---|
| `shader`, `basetex`, `basetex2`, `bump`, `surfaceprop`, `alphamask`, `translucent` | z VMT |
| `hl2_rozmer`, `hra_rozmer`, `hra` (kdo vyhrál ve FS), `hra_meritko` | velikosti a měřítko ve hře |
| `vyuzito` | využitá oblast textury. HL2 má někdy nevyužitý černý zbytek, např. okenice 172/256 px |
| `bezesva` | srovnání protilehlých okrajů (poměr < 2,5) |
| `struktura` | vodorovná, svislá nebo bez směru (energie gradientu x vs. y) |
| `alfa` | má textura alfa kanál (průhlednost překryvu nebo maska lesku) |

### 4.6 Kategorie a recept (`category`, `recipe`)
**Kategorie** se určuje podle cesty materiálu nebo surfaceprop: wood, concrete, plaster, brick, metal, stone, tile, dirt.
Ke každé kategorii patří český popis zvětrání a negativní prompt (tabulka `KAT`). Typ objektu se bere z názvu
(tabulka `SLOVA`: shutter → okenice, floor → podlaha, …).

**Recept** = volby pro `own_surface.py`, zaběhnuté z předchozích povrchů:

| situace | volby |
|---|---|
| využita jen část textury | `--sirka/--vyska`, `--oblast=x0,y0,x1,y1 --stretch=1` |
| dřevěná podlaha nebo prkna | `--crop=auto --normala=planks --relief=0.35` (+ `--meritko`, `--odraz=pbr_surfaces/cube_uvnitr,0.08`, má-li HL2 normálu) |
| podlaha s normálou (kromě hlíny) | `--meritko=k --odraz=…,0.06` |
| zrnitý povrch (štěrk, hlína, kámen, beton) | `--normala=hladka`, protože normála z jasu = šum a ve hře kostičky |
| překryv nebo obtisk s alfou | `--alfa=hl2` (tvar a průhlednost z originálu) |
| zrnitý překryv | navíc `--prolnutx=96 --prolnuty=96 --opakovat=2` |

Měřítko `k = 2048 × měřítko_ve_hře / šířka_ve_hře`, aby povrch měl ve světě **stejnou velikost jako teď ve hře**.

### 4.7 Rezerva addonů (pravidlo „nejdřív addony“)
- `out\rezerva\*.json` obsahuje hodnocení materiálů z workshop addonů (`tools\rezerva.py`). Verdikty jsou LEPSI,
  JINY OBSAH, ROZMAZANA a NEPRINOS.
- Pokud pro vrstvu existují kandidáti, dostane prompt.txt **informační blok REZERVA** s příkazem
  `install_rezerva.py`. Prompt se přesto vypisuje vždy celý; uživatel výslovně chce prompt u každé vrstvy.

---

## 5. Adresáře a soubory

### 5.1 Přehled
| cesta | obsah |
|---|---|
| `C:\addonlab\app\data\povrchy\` | úkoly; **jeden vzorek = jedna složka** (do 12. 11. `C:\addonlab\povrchy\`) |
| `C:\addonlab\surfaces\` | obrázky z AI generátoru (`<vrstva>_NN.png`), sem je ukládá uživatel |
| `C:\addonlab\custom_src\hd_aa_vlastni_povrchy\materials\…` | výsledné VTF a VMT (zdroj addonu) |
| `C:\addonlab\custom_src\0_fixes\` | opravy (VMT s měřítkem, autoexec s F7), generuje make_fixes |
| `…\HL2MMod_HL2\addonlab_vpk\pak_dir.vpk` | co hra opravdu čte (sestaví vpk_build) |
| `C:\addonlab\app\data\povrch_state.json` | stav hlídače |
| `C:\addonlab\out\povrch_watch.log` | výstup hlídače (řádky `POVRCH: …`) |
| `C:\addonlab\out\own_surfaces.json` | paměť voleb own_surface podle materiálu; další verze obrázku je převezme |
| `C:\addonlab\removed\` | vše přepsané nebo odsunuté (`srclib.preserve`). **Nic se nemaže.** |
| `C:\addonlab\measure\povrch_MMDD_HHMM.log` | archiv console.log po nasazení |

### 5.2 Složka úkolu `povrchy\<materiál pod zaměřovačem>\`
Název složky = materiál z `mat_crosshair`, kde `/` je nahrazené `_`. Příklady: `wood_woodfloor007a`,
`nature_blendgrassgravel001b`. `<stem>` = poslední část názvu vrstvy (např. `gravelpath01a`).

| soubor | kdo ho tvoří | obsah |
|---|---|---|
| `prompt.txt` | hlídač; Claude ho upřesňuje | hlavička + sekce VRSTVA n + patička (5.3). UTF-8 s BOM, CRLF |
| `ukol_<stem>.json` | hlídač | data vrstvy (5.4); jeden soubor na vrstvu |
| `hl2_<stem>.png` | hlídač | originál HL2 (max 1024 px). **Přiložit do generátoru** jako referenci rozvržení |
| `hra_<stem>.png` | hlídač | textura, kterou hra načítá teď (pro srovnání) |
| `screen.jpg` | hlídač | screenshot z F7 |
| `screen_HHMMSS.jpg` | hlídač | screenshoty dalších vzorků téže vrstvy |
| `novy_<stem>.png` | zpracování | náhled výsledné textury |
| `zpracovani_<stem>.log` | zpracování | výstup own_surface.py |

### 5.3 Struktura `prompt.txt`
```
Vzorek: <materiál> – mapa <mapa>, N vrstvy
Pozice: setpos X Y Z; setang P Y 0           ← dá se vložit do konzole hry
Screenshot: <cesta>\screen.jpg
[Už rozpracované vrstvy: …]

======================================================================
VRSTVA 1: overlays/gravelpath01a – PŘEKRYV (kreslí se přes podklad …)
======================================================================
[REZERVA … info + příkaz install_rezerva]
PROMPT
<odstavce promptu>
Negativně: <negativní prompt>
Přilož do generátoru: …\hl2_<stem>.png
Ve hře teď: …\hra_<stem>.png
Ulož jako: C:\addonlab\surfaces\<stem>_01.png (poměr 1:1, aspoň 1024 px)
HL2 textura 512x512, využito …, bezešvá/není, struktura …, normála; ve hře teď <addon> [w, h]
Zpracování (spustí se samo, když hlídač běží): own_surface.py … --nasad
======================================================================
VRSTVA 2: …
----------------------------------------------------------------------
Zásahy paprsku: …     Jiné povrchy v okolí: …     Jiný povrch: povrch.py ukol <materiál> --mapa=…
```
- Pokud složka už má prompt.txt, nový vzorek s novými vrstvami se **PŘIPOJÍ** na konec jako
  `DALŠÍ VZOREK <datum>`. Číslování VRSTVA pokračuje. Nic se nepřepisuje, protože prompty už mohl upřesnit Claude.
- Vrstva, která už má úkol (i v jiné složce), se nezakládá znovu. Do jejího JSON se přidá jen vzorek a uloží se `screen_HHMMSS.jpg`.

### 5.4 `ukol_<stem>.json`
```json
{
 "material": "wood/woodfloor007a",      // vrstva = VMT/VTF, který se nahradí
 "mapa": "d2_coast_07",
 "role": "povrch" | "PŘEKRYV (…)" | "textura 1 prolínacího …",
 "prolinaci": null | "nature/blendgrassgravel001b",
 "pos": [x,y,z], "ang": [p,y,r], "crosshair": "<mat_crosshair>",
 "paprsek": [{"vzdalenost":70.6,"material":"…","normala":[0,1,0]}, …],
 "okoli":   [ … ],
 "rozbor":  { … viz 4.5 … },
 "volby":   ["--crop=auto","--normala=planks", …],   // recept pro own_surface
 "soubor":  "woodfloor007a",                         // stem → surfaces\woodfloor007a_NN.png
 "datum":   "2026-11-06 14:02",
 "stav":    "ceka na obrazek",
 "vzorky":  [{"pos":…,"ang":…,"datum":…}, …],
 "obrazek": "woodfloor007a_01.png"                   // po zpracování
}
```

### 5.5 Stavový automat úkolu (`stav`)
```
ceka na obrazek ──(PNG v surfaces\)──► zpracování ──ok──► zdroj hotov, ceka na nasazeni ──(hra neběží)──► NASAZENO <datum> (<poslední řádek vpk_build>)
                                           └──chyba──► CHYBA zpracovani (zpracovani_<stem>.log)
NASAZENO / CHYBA ──(nový PNG <stem>_02.png nebo přepsaný _01)──► zpracování …
```

### 5.6 `app\data\povrch_state.json`
```json
{"radek": 246,                                     // přečtené řádky console.log
 "hotove": [239],                                  // řádky značek už zpracovaných (posledních 200 řádků)
 "obrazky": {"woodfloor007a_01.png|<mtime>": "wood/woodfloor007a"},  // zpracované obrázky (název + mtime)
 "hlaseno": [ … ]}                                 // čeká na zavření hry (už ohlášeno)
```

---

## 6. Hlídače

### 6.1 `povrch.py watch` – hlavní hlídač
- Spuštění: `C:\addonlab\app\legacy\hlidac_povrchu.cmd` (dvojklik) nebo z `C:\addonlab`
  `"C:\Program Files\LibreOffice\program\python.exe" -u app\legacy\povrch.py watch`.
- Smyčka každé 2 s (`step`):
  1. přečte console.log a zpracuje nové vzorky F7 (kapitola 4);
  2. projde všechny úkoly a v `surfaces\` hledá `<soubor>_\d+.png`, které ještě nejsou v `obrazky`
     (klíč název+mtime, soubor starší než 3 s, aby byl dopsaný) → `process_image`;
  3. úkoly ve stavu „zdroj hotov“: když **hra neběží** (`tasklist` hl2.exe), spustí `deploy`; jinak jednou ohlásí
     „nasadím po zavření hry“.
- Chyba jednoho vzorku hlídač neshodí: vypíše `POVRCH: CHYBA …` a pokračuje.
- Další režimy:
  - `povrch.py once` – jeden průchod;
  - `povrch.py ukol <materiál> [--mapa=…]` – ruční úkol bez F7.

### 6.2 Události (stdout, řádky `POVRCH: …`)
Jsou to rozhraní pro jakékoli UI. Dnes je čte Claude Code Monitorem přes
`tail -F out\povrch_watch.log | grep "POVRCH:|Traceback|Error"`.

| událost | význam |
|---|---|
| `hlidam <log> a <surfaces>` | start |
| `PREKRYV nad <mat>: …` | nalezen překryv |
| `<mat> je prolinaci (WorldVertexTransition): ukoly pro A + B` | dvě textury |
| `REZERVA <mat>: <id> <verdikt> <shoda>` | kandidát z addonů |
| `UKOL <mat> (mapa …, vrstvy: …) -> <prompt.txt>` | nový úkol |
| `DALSI VZOREK <mat> (stav: …) -> <složka>` | opakovaný vzorek |
| `<mat>: bez HL2 textury – rucne` | nelze automaticky |
| `zpracovavam <png> -> <mat>` | start zpracování |
| `CHYBA <mat> – viz <log>` | zpracování selhalo |
| `hotovo ve zdroji: … – nasadim po zavreni hry` | čeká na hru |
| `NASAZENO <mat,…>: <… lisi se 0>` | ve hře |

### 6.3 Druhý „hlídač“ – sledování událostí
Claude Code (Monitor) sleduje log hlídače, reaguje na nové úkoly (upřesní prompt) a hlásí výsledky uživateli.
Platnost monitoru je 30 min. **V aplikaci ho nahradí přímé napojení na události** (6.2) nebo na změny JSON.

---

## 7. Zpracování obrázku (`own_surface.py`)

Volání: `own_surface.py <png> <materiál> <volby úkolu>`. Při `--nasad` navíc nasadí.

1. **Cíl** = rozměr HL2 × r (r = 2048 / šířka HL2, typicky ×4). Obrázek menší než cíl se zvětší **AI upscalerem**
   (Upscayl, model `ultrasharp-4x`, ×2).
2. **Příprava zdroje** (`tile_prep.py`):
   - `--crop=auto` (výřez podle spár prken), `--prolnutx/y` (bezešvá dlaždice s lineárním prolnutím okrajů);
   - `--opakovat=N` zopakuje dlaždici N×N uvnitř textury. Překryv natáhne celou texturu přes svůj čtyřúhelník
     (~300–430 j) a měřítko VMT u obtisku nefunguje.
3. **pbrtool own** (C#, `tools\pbrtool\pbrtool.exe`): výřez v poměru cíle, spáry a čáry na pozice HL2
   (`--grid`, `--liny`), prolnutí okrajů, **barva přenásobená na průměr HL2** (stejný odstín jako sousední povrchy;
   `--oblast` = průměr jen z části).
4. **Normála**:
   - `pbrtool self` (z jasu), `--normala=hladka` (rozmazaný jas) nebo `--normala=planks` (drážky spár, maska lesku v alfě);
   - nesla-li normála HL2 masku lesku, dostane nová alfa průměr masky.
5. **VTF**: DXT1 nebo DXT5 (s alfou: `--alfa=hl2` = alfa HL2 beze změny) → `custom_src\hd_aa_vlastni_povrchy\materials\…`.
   Stará verze jde přes `srclib.preserve` do `removed\`.
6. **VMT**:
   - HL2 bez `$bumpmap` → relief **zapečený do barvy**, protože mapa nemá bump lightmapy. Vlastní VMT má měřítko
     `$basetexturetransform scale r`.
   - HL2 s `$bumpmap` → VMT z `0_fixes` (scale_fix), nebo s `--meritko` vlastní VMT s normálou a případně `--odraz`
     (pevná cubemapa + `$envmaptint` nahoře ve VMT).
   - `$decal 1` (překryv nebo obtisk) → VMT HL2 **bez měřítka**.
   - VMT se píše v latin-1 (žádné české znaky ani pomlčky „–“ v komentářích).
7. **Paměť voleb** → `out\own_surfaces.json`. Další obrázek téhož materiálu bez voleb je převezme.
8. **Nasazení**:
   1. `check_all pred`
   2. `mask_audit`
   3. `make_fixes` nebo `scale_fix_update`
   4. `check_all po` (řádek „chybejici textury“)
   5. `vpk_build nasad --ok`, který musí končit **„lisi se 0“**

Hlídač volá own_surface **bez** `--nasad`. Nasazuje sám až po zavření hry (`deploy`). console.log pak přesune do `measure\`.

Doba zpracování: desítky sekund na vrstvu, nasazení řádově sekundy až minutu.

---

## 8. Co dělá AI (a kdo)

| krok | kdo | poznámka |
|---|---|---|
| výběr povrchu | **člověk** ve hře (F7) | |
| rozbor, recept, kostra promptu | **skript** (deterministicky) | šablony `SLOVA`, `KAT`, `prompt_text` |
| **upřesnění promptu** | **Claude (LLM)** | podle `screen.jpg` a `hl2_*.png` popíše, co na originálu skutečně je (počet prken, barvy, skvrny); odliší osvětlení od barvy (zelený nádech = světlo → negativ); hlídá, aby se neopakoval výrazný prvek |
| **generování obrázku** | **ChatGPT** (generování obrázků; externí, uživatel ručně v chatu) | vstup: prompt + negativ + `hl2_<stem>.png` jako reference rozvržení; výstup PNG ≥ 1024 px (překryvy ≥ 2048) |
| zvětšení | **AI upscaler** Upscayl `ultrasharp-4x` | jen když je obrázek menší než cíl |
| převod na texturu, normála, VMT, nasazení | **skripty** | |
| kontrola výsledku | **člověk** ve hře (`setpos` z prompt.txt) | zpětná vazba → upravený prompt → `<stem>_02.png` |

Zásady pro prompty, ověřené na hotových povrzích:
- Pohled kolmo (ortogonálně), rovnoměrné rozptýlené světlo, bez stínů a lesku. Lesk dělá engine.
- Rozvržení podle originálu: počet a poloha prvků, směr linií.
- Postapo zvětrání rovnoměrně po ploše, **žádný výrazný jednotlivý prvek**, protože se při opakování okamžitě pozná.
- Bezešvost, má-li ji originál.
- **Překryv**: vyplnit CELÝ obrázek od okraje k okraji, bez pozadí. Tvar a průhlednost dodá alfa HL2.
- Všechny díly jednoho překryvu (např. cesta 01a a 01b) z jednoho obrázku.

---

## 9. Závislosti a prostředí

| co | cesta | poznámka |
|---|---|---|
| Python 3.8 (jen stdlib) | `C:\Program Files\LibreOffice\program\python.exe` | všechny skripty |
| pbrtool (C#, vlastní) | `C:\addonlab\tools\pbrtool\pbrtool.exe` (`pbrtool.cs`, `build.cmd`) | úpravy obrazu, normály, VTF |
| Upscayl | `C:\Program Files\Upscayl\resources\bin\upscayl-bin.exe` + `models\` | AI upscale |
| hra | `…\steamapps\sourcemods\HL2MMod_HL2`, spouštět `-console -condebug` | |
| knihovny projektu | `tools\srclib.py` (FS, preserve, VTF info), `vtf2png.py` (dekód VTF, PNG), `ai_package.py` (alfa) | |
| kontroly a nasazení | `check_all.py`, `mask_audit.py`, `make_fixes.py`, `scale_fix_update.py`, `vpk_build.py` | |
| rezerva | `rezerva.py`, `install_rezerva.py`, `out\rezerva\*.json` | |

Pravidla projektu, která aplikace musí dodržet:
- **Nic nemazat.** Vše jde přes `srclib.preserve` do `removed\`.
- **Nasazovat jen se zavřenou hrou** a jen kompletní asset: každá textura, na kterou VMT odkazuje, musí existovat.
- Pořadí nasazení: `check_all pred` → změna → `make_fixes` → `check_all po` → `vpk_build nasad --ok` → „lisi se 0“.
- Opravy cizích souborů jen přes `0_fixes` (make_fixes vždy vše přegeneruje).
- Před změnou `gameinfo.txt` nebo stažením nástroje se zeptat uživatele.

---

## 10. Známé pasti (shrnutí z `lessons\surfaces.md`)
- Normála z jasu u štěrku a hlíny = šum, ve hře kostičky → `--normala=hladka`.
- Mapa bez bump lightmap ignoruje normálu → relief zapéct do barvy.
- `$envmaptint` v `_DX9` bloku přepíší patche mapy (`maps/<mapa>/…_x_y_z`) cubemapou 32 px → psát ho nahoru.
- Maska odlesku v LightmappedGeneric je obrácená (černá = lesklé).
- Zastaralý `out\mask_audit.json` nechal make_fixes zapsat starý VMT → mask_audit vždy před make_fixes.
- Překryv natahuje celou texturu → kamínky 2× větší → `--opakovat=2`.
- Zelený nebo modrý nádech ve screenshotu je často osvětlení mapy, ne barva povrchu.
- Bash heredoc kazí zpětná lomítka a češtinu → skripty psát do souboru.

---

## 11. Náměty pro desktop aplikaci

**Obrazovky:**
1. **Přehled úkolů**: seznam složek `povrchy\` a vrstev. U každé stav, mapa, náhledy hl2 / hra / nový vedle sebe
   a filtr podle stavu.
2. **Detail vrstvy**:
   - editovatelný prompt a negativ (tlačítko „kopírovat“);
   - tlačítko „otevřít hl2_*.png“ pro přiložení do generátoru;
   - drop zóna pro výsledek (uloží jako `surfaces\<stem>_NN.png`);
   - volby receptu (formulář místo CLI);
   - log zpracování;
   - `setpos` ke zkopírování.
3. **Hlídač**: start a stop, živý proud událostí (6.2), indikátor „hra běží / neběží“, fronta „čeká na nasazení“.
4. **Porovnání**: slider původní / nový, varianty `_01`, `_02`… a výběr vítěze.
5. **Rezerva**: kandidáti z addonů s náhledem a tlačítkem instalace.

**Integrace:**
- Backend může zůstat Python. Aplikace volá `povrch.py` a `own_surface.py` jako procesy a čte JSON a události.
  Alternativně z `povrch.py` udělat modul s API: `make_task`, `process_image`, `deploy`, `tasks`.
- Upřesnění promptu přes Claude API: vstup `screen.jpg`, `hl2_*.png`, `hra_*.png` + kostra promptu; výstup prompt
  a negativ v češtině.
- Napojení na generátor obrázků přes API (volitelné, např. OpenAI Images API – stejný model jako v ChatGPT). Dnes ručně v ChatGPT: vložit prompt + negativ, přiložit `hl2_<stem>.png`, stáhnout PNG do `C:\addonlab\surfaces\` (pod názvem z prompt.txt).
- Notifikace: nový úkol, zpracováno, nasazeno, chyba.

**Na co pamatovat:**
- Zápis do `prompt.txt` a JSON nesmí přepsat ruční úpravy. Dnes platí „přidat, nepřepisovat“.
- Stav musí přežít restart (`povrch_state.json`).
- Hra a nasazení se vylučují (zámek podle procesu `hl2.exe`).
- Kódování: prompt.txt je UTF-8 s BOM a CRLF, console.log latin-1, VMT latin-1.
