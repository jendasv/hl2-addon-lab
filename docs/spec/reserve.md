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

## 3. Installation (v1 = process)
`python tools\install_rezerva.py <wid> hd_ab_rezerva_lepsi --material=<mat>` (cwd `C:\addonlab`), then deploy
([deploy.md](deploy.md)). Installation changes `custom_src` → runs **under the deploy lock** as a step before CheckAll after
(order: CheckAll before → install_rezerva → MaskAudit → Fixes → CheckAll after → VpkBuild). CLI `al reserve install`.
Process output into the task log `rezerva_<stem>.log`.
