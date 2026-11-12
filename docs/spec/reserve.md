# Reserve – kandidáti z rezervy addonů

Modul `AddonLab.Core.Reserve`. Zdroj: `povrch.py` `rezerva()`; `tools\rezerva.py` (hodnocení – mimo v1),
`tools\install_rezerva.py` (instalace – v1 se **volá jako proces**, stejně jako pipeline nasazení; port až v2 s hodnocením).
Pravidlo „nejdřív addony“ (CLAUDE pravidlo 11): kandidáti se ukazují u každé vrstvy vždy.

## 1. Čtení (`rezerva(mat)`)
- Soubory `C:\addonlab\out\rezerva\*.json` v pořadí `glob` (NTFS – abecedně; C# řadit ordinal-ignore-case).
  `wid` = jméno souboru bez přípony (workshop id).
- Každý JSON rekurzivně: dict s klíči `material` **a** `verdict` = záznam (`dict(o, id=wid)` – kopie s přidaným `id`
  na konci); jiný dict → rekurze do hodnot (pořadí klíčů); list → prvky. Záznam se dál nezanořuje.
- Neplatný JSON (`ValueError`) → soubor přeskočit.
- Index `material → [záznamy]` v pořadí nalezení; cache na celý běh (orákulum nikdy neobnoví – aplikace: invalidovat
  při změně souborů v `out\rezerva\`).
- Klíče záznamu (tvoří `rezerva.py`): `material`, `tex`, `w`, `h`, `bump`, `cur_label`, `cur_w`, `hl2_w`, `corr`, `gain`,
  `verdict` ∈ {`LEPSI`, `JINY OBSAH`, `ROZMAZANA`, `NEPRINOS`}.

## 2. Řazení a výstup
`sorted(rz, key=lambda x: (x.get("verdict") != "LEPSI", -(x.get("corr") or 0)))` – stabilní; `LEPSI` první, pak podle
korelace sestupně. Do prompt.txt a události max 3 ([prompts.md](prompts.md) §3, [tasks.md](tasks.md) §2).

## 3. Instalace (v1 = proces)
`python tools\install_rezerva.py <wid> hd_ab_rezerva_lepsi --material=<mat>` (cwd `C:\addonlab`), pak nasazení
([deploy.md](deploy.md)). Instalace mění `custom_src` → běží **pod zámkem nasazení** jako krok před CheckAll po
(pořadí: CheckAll před → install_rezerva → MaskAudit → Fixes → CheckAll po → VpkBuild). CLI `al reserve install`.
Výstup procesu do logu úkolu `rezerva_<stem>.log`.
