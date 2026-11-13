# Watcher – F7 watcher, image detection, installation, events

Modules `AddonLab.Core.Watch.F7Watcher` (BackgroundService), `ImageDetector`, `InstallService`, `IEventBus`.
Source: `povrch.py` `step`, `main`, `process_image`, `deploy`, `game_running`, `say`. Split according to ADR-12.

## 1. Oracle – one pass of `step(state)` (every 2 s)
1. Log → samples → `make_task` ([console-log.md](console-log.md) §5).
2. **Images**: for each task (`tasks()`), for each file in `sorted(os.listdir(SURF))` matching
   `re.match(re.escape(soubor) + r"_\d+\.png$", f, re.I)`: key `"%s|%d" % (f, mtime)`; if the key is not in
   `state.obrazky` **and** the file is older than 3 s → record the key (before processing – an error is not retried),
   `process_image`, on success add the material to `pending`; save the task JSON.
   - `soubor` = stem; `gravelpath01a` matches `gravelpath01a_01.png` but not `gravelpath01ab_01.png` (match from the start,
     `_\d+` right after the stem). The same image may belong to several tasks with the same `soubor` (gravelpath01a/01b
     have different stems – a shared image must be saved under both names, or run `own_surface` manually).
   - Overwriting `_01.png` (new mtime) = new key = new processing.
3. Tasks in state `zdroj hotov, ceka na nasazeni` → into `pending` (no duplicates).
4. `pending`: game running (`tasklist /FI "IMAGENAME eq hl2.exe"`, `"hl2.exe" in stdout.lower()`) → announce once
   (`state.hlaseno != pending`) `hotovo ve zdroji: <…> – nasadim po zavreni hry`; otherwise `deploy`, state `NASAZENO …`
   for all pending tasks, event `NASAZENO <…>: <result>`, drop `hlaseno`.
5. Rewrite `povrch_state.json`.

`process_image(png, path, u)`: `check_all pred` → `own_surface.py <png> <material> <options>` (cwd `C:\addonlab`,
captured text) → log into `zpracovani_<soubor>.log` → error: `stav = CHYBA zpracovani (<log>)`, event
`CHYBA <mat> – viz <log>`; success: decode `custom_src\hd_aa_vlastni_povrchy\materials\<rozbor.basetex>.vtf`
(mip ≤ 1024) → `novy_<soubor>.png`, `stav = zdroj hotov, ceka na nasazeni`, `obrazek = <png name>`.
The preview is taken from `rozbor.basetex` (equal to `material` for a blend layer).

## 2. App (ADR-12)
**F7Watcher** = step 1 only (+ state `radek`/`hotove` in the same `povrch_state.json`; keys `obrazky`/`hlaseno` are
kept unchanged, the app reads them because of coexistence with legacy until F8). Start/stop from the UI and
`al watch start|stop|status`, option "start watcher on app start". A sample error → `WatcherError`, the watcher keeps
running. Detection of a running `povrch.py watch` (a python process with arguments `povrch.py` and `watch`) → the F7
watcher does not start, the UI explains why.

**ImageDetector** = step 2 without processing: the same name matching and the "older than 3 s" condition (file fully
written), FSW on `C:\addonlab\surfaces\` + a scan on open. The image is marked on the layer as "ready to install" and is
recorded in `obrazky` **only after successful processing** (app) – deviation from the oracle (which records it before
processing), because installation is triggered by a button and an error must be retryable.

**InstallService** (button "Install", `al install <stem> [--soubor=] [--jen-zpracovat]`): deploy lock → check_all pred
→ OwnSurface (port) → preview → game not running: rest of the pipeline ([deploy.md](deploy.md)); running: state
`ceka na zavreni hry` (queue), deploy after the game closes only with the option "deploy after the game closes".
Processing runs even while the game is running (it only changes `custom_src`), but only after `check_all pred` – that is
why the lock is held from the start of processing.

**Game running**: process `hl2.exe` (WMI `Win32_Process` event or polling every 5 s with `Process.GetProcessesByName("hl2")`).

## 3. Events (`IEventBus`) ↔ `POVRCH:` lines
Events are typed (code + parameters). The UI and CLI render them **localized** (ADR-14). The legacy text format
(`POVRCH: ` + text, exactly as the oracle) is written to `out\povrch_watch.log` and printed by `al watch --format=legacy`
– it is not localized (parity, consumers like the Claude Code Monitor). Mapping:

| event | oracle text |
|---|---|
| `WatcherStarted` | `hlidam <log> a <surfaces> (F7 ve hre)` |
| `OverlayFound` | `PREKRYV nad <mat0>: <p1>, <p2>` |
| `BlendFound` | `<mat0> je prolinaci (WorldVertexTransition): ukoly pro <a> + <b>` |
| `ReserveCandidates` | `REZERVA <mat>: <id> <verdict> <%.2f>, …` |
| `TaskCreated` | `UKOL <mat0> (mapa <mp>, vrstvy: <…>) -> <prompt.txt>` |
| `SampleAppended` | `DALSI VZOREK <mat> (stav: <stav>) -> <folder>` |
| `WatcherError` (layer) | `<mat>: bez HL2 textury (<chyba>) – rucne` |
| `WatcherError` (sample) | `CHYBA vzorku <mat>: <exception repr>` |
| `ProcessingStarted` | `zpracovavam <png> -> <mat>` |
| `ProcessingFailed` | `CHYBA <mat> – viz <log>` |
| `WaitingForGameExit` | `hotovo ve zdroji: <mat, …> – nasadim po zavreni hry` |
| `Deployed` | `NASAZENO <mat, …>: <result>` |
| `WatcherStopped`, `ImageDetected`, `DeployLocked` | new (no model): `hlidac zastaven`, `novy obrazek <png> -> <mat>`, `NASAZENI BEZI: <kdo> od <od> (<mat>)` |

The texts contain `–` (U+2013) – `out\povrch_watch.log` is UTF-8.

## 4. Implementation notes (F6, 13 Nov)
- `F7Watcher` reloads the state file before every pass (the install adds `obrazky` keys to the same file, possibly from
  another process) and saves only when the bytes change.
- One watcher at a time: exclusively opened `out\app_watch.lock` (FileShare.None, DeleteOnClose) – released by the OS
  when the process dies (a named mutex is thread-affine and breaks with async code).
- Legacy watcher detection: CIM `Win32_Process` command lines of `python*` containing `povrch.py` and the token `watch`.
- `InstallService`: holder `app`; `check_all pred` output ignored (oracle); processing log `zpracovani_<stem>.log` UTF-8 CRLF
  through Preserve; failure → `CHYBA zpracovani (zpracovani_<stem>.log)`; success → preview, `zdroj hotov, ceka na nasazeni`,
  `obrazek`, `plne_meritko: true` when OwnSurface needs `scale_fix_update` (removed otherwise); the image key goes to
  `obrazky` only now. Deploy result → `NASAZENO dd. MM. HH:mm (<last>)` or `CHYBA nasazeni (<summary>)`; game running /
  locked → the task stays pending. `al deploy --pending` deploys all pending tasks at once (scale_fix_update if any needs it).
- Events: `ImageDetected`, `ProcessingStarted`, `ProcessingFailed` (legacy texts as in §3).
