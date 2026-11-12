# Tasks – založení úkolu (`make_task`) a stavový automat

Modul `AddonLab.Core.Tasks`. Zdroj: `povrch.py` `make_task`, `tasks`. Formáty: [formats.md](formats.md),
prompt.txt: [prompts.md](prompts.md). Korpus: `app\parity\korpus\ukoly\` (`povrchy\…` = výsledné složky,
`udalosti.json` = vstupy a řádky `POVRCH:`; 8 vzorků F7 z `measure\*.log` v pořadí názvů logů, opakování prvního
vzorku, ruční úkoly `wood/woodshutters001a` a `plaster/plasterwall029c` s `--mapa=d2_coast_07`).

## 1. Vstup
`ev` ze `samples_from` (`line`, `maps`, `pos`, `material`, volitelně `ang`, `shot`) nebo ruční úkol
`{"material": <m>, "pos": [0,0,0], "maps": [<mapa>] | []}` (`povrch.py ukol`). Ruční úkol nemá `ang` → bez paprsku.

## 2. Postup (pořadí je podstatné – určuje pořadí vrstev, událostí a klíčů)
1. `mat0 = base_material(material)[0]`, `mp = pick_map(ev)`, `raw = map_bsp(mp)` (když mp).
2. `eye = pos + (0,0,64)`. Když raw a ang: `center, near = cone(raw, eye, ang)`;
   `hits` = první zásahy `center` s unikátním materiálem, max 4 (break po dosažení 4);
   `okoli` = `near` v pořadí vložení bez materiálu `hits[0]` (mapuje (t, m, n) → hit dict).
3. `okoli = [h for h in hits + okoli if h.material != mat0]`, pak deduplikace podle materiálu (první výskyt).
   (Výsledné `okoli` tedy obsahuje i zásahy středového paprsku jiné než mat0.)
4. `mats = [mat0]`. Překryvy: když raw, hits a ang: bod `hp = eye + view_dir(ang) * hits[0].vzdalenost` (zaokrouhlená
   na 0,1!), `prek = overlays_at(raw, hp)`; neprázdné → událost `PREKRYV nad <mat0>: <p1, p2>`, `mats = prek + [mat0]`.
   Pozor: `hits[0]` nemusí být mat0 (trasa enginu vs. paprsek) – překryv se hledá v bodě nejbližší plochy.
5. `a0 = analyze(mat0)`; **prolínání**: `shader.lower() == "worldvertextransition"` a `basetex2` →
   `mats = prek + [a0.basetex, a0.basetex2]` (jména **textur**, ne VMT – pro ně se pak volá `analyze("nature/…")`
   = VMT stejného jména jako textura; v HL2 existuje) a událost
   `<mat0> je prolinaci (WorldVertexTransition): ukoly pro <m1> + <m2>[ + …]`.
6. Složka `d = UKOLY/<mat0 s / → _>`, `makedirs`.
7. Screenshot: když `ev` nemá `shot` a složka `SHOTS` existuje → nejnovější `*.jpg` (přípona case-insensitive) s
   `time.time() - mtime < 120` (`max` podle mtime; remíza = první v `os.listdir`). `shot` = `SHOTS/<shot>` jen když existuje.
8. `vz = {"pos", "ang": ev.get("ang"), "datum": "%Y-%m-%d %H:%M:%S"}`; `known = {material: cesta_json}` ze všech
   úkolů (`tasks()`, při duplicitě vyhrává **poslední** v pořadí tasks).
9. Pro každou `mat` v `mats`:
   - `a = analyze(mat)`, `stem = re.sub(r"[^a-z0-9]+", "_", mat.split("/")[-1])`.
   - **existující vrstva** (`mat in known` **a** `ev` má `ang` – ruční úkol tedy vrstvu vždy založí znovu a přepíše):
     načíst JSON, `vzorky.append(vz)` (setdefault), uložit (celý přepis); `shot` → kopie do složky **té vrstvy**
     jako `screen_<HHMMSS>.jpg`; zapamatovat `(mat, stav, složka)`; další mat.
   - `nz` = `normala[2]` prvního zásahu v `hits + okoli` s tímto materiálem; pro překryv (`mat in prek` a hits) = `hits[0].normala[2]`.
   - Když `a.basetex`: pro `(BASE, "hl2"), (FS, "hra")`: vítěz `materials/<basetex>.vtf` → `decode(…, 1024)` → `<lab>_<stem>.png`.
     (PNG vzniknou i když se vrstva dál přeskočí.)
   - Bez `hl2_rozmer` → událost `<mat>: bez HL2 textury (<chyba|?>) – rucne`, další mat.
   - `opts, kat, floor, planks = recipe(a, nz)`; `txt, negs, pom = prompt_text(...)`.
   - `cmd = "own_surface.py surfaces/%s_01.png %s %s --nasad" % (stem, mat, " ".join(opts))` (při prázdných opts dvě mezery).
   - `role`: překryv → `PŘEKRYV (kreslí se přes podklad <mat0>)`; prolínání → `textura <i> prolínacího <mat0>`,
     `i = mats.index(mat) + 1 - len(prek)`; jinak `povrch`.
   - zapsat `ukol_<stem>.json` (klíče viz formats §2; `stav = "ceka na obrazek"`, `vzorky = [vz]`). **Přepíše** existující
     soubor stejného jména bez zálohy (ruční úkol, nebo stejný stem z jiného materiálu – past).
   - REZERVA: kandidáti `rezerva(mat)` seřazení, událost `REZERVA <mat>: <id> <verdict> <%.2f corr>, …` (max 3).
   - sekce prompt.txt ([prompts.md](prompts.md) §3), `nove.append(mat)`.
10. `screen.jpg`: když `shot` a (nové vrstvy nebo `screen.jpg` neexistuje) → kopie (přepis).
11. Události `DALSI VZOREK <mat> (stav: <stav>) -> <složka>` pro existující vrstvy.
12. Žádná nová sekce → konec (prompt.txt se nemění).
13. Hlavička + patička, zápis/připojení prompt.txt ([prompts.md](prompts.md) §3–4), událost
    `UKOL <mat0> (mapa <mp>, vrstvy: <nove>) -> <prompt.txt>`.

## 3. Stavový automat úkolu
```
ceka na obrazek ──obrázek──► [process_image] ──ok──► zdroj hotov, ceka na nasazeni ──deploy──► NASAZENO <dd. mm. HH:MM> (<výsledek>)
                                   └──chyba──► CHYBA zpracovani (zpracovani_<stem>.log)
každý stav ──nový/změněný <stem>_NN.png──► [process_image] …
```
- `process_image` při úspěchu nastaví i `obrazek`. Stav se ukládá až v `step` po návratu (`json.dump` celého `u`).
- Nasazení zapisuje stav všem úkolům, jejichž `material` je v `pending` – i když nasazení selhalo (`CHYBA …` uvnitř
  závorky). Aplikace: stav `CHYBA nasazeni (<krok>: <řádek>)` místo `NASAZENO (CHYBA …)` – **odchylka**, odůvodnění:
  orákulum hlásí chybné nasazení jako nasazené. Staré záznamy `NASAZENO … (CHYBA …)` aplikace zobrazí jako chybu.
- Aplikace přidává (ADR-12): `zpracovano, ceka na potvrzeni` (dvoukrokový režim), `ceka na zavreni hry` – jen nové hodnoty.

## 4. Pasti orákula (zachovat, pokud spec neříká jinak)
- Ruční `ukol` přepíše existující `ukol_<stem>.json` (bez `ang` se nehledá existující vrstva).
- Stem kolize: `concretewall059a` vs. jiný materiál se stejným posledním segmentem (např. `nature/x` a `overlays/x`) → jeden
  JSON přepíše druhý. Aplikace: **odchylka** – při kolizi stemu s jiným materiálem nezakládat a ohlásit chybu
  (ochrana dat, PLAN pravidlo 1).
- `known` se počítá jednou na začátku – dvě vrstvy stejného materiálu v jednom vzorku (překryv i podklad stejné?) nenastávají.
- Hlavička „N vrstvy“ po připojení nesouhlasí.
- `vzorky` ručního úkolu: `ang: null`.
