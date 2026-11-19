# Deploy – calling the Python pipeline and the deploy lock

Module `AddonLab.Core.Deploy.PythonPipeline` + `DeployLock`. The pipeline is **not ported** (ADR-10) – the app runs the
scripts `C:\addonlab\tools\*.py` with `"C:\Program Files\LibreOffice\program\python.exe"` (path in settings),
`cwd = C:\addonlab`, `PYTHONIOENCODING=utf-8`, reads stdout/stderr (UTF-8, `errors=replace`) and the exit code.

## 1. What the oracle does today
**Watcher (`process_image` + `deploy`)** – the path the app replaces:
1. `check_all.py pred` (in `process_image`, **before** own_surface; output discarded, errors ignored)
2. `own_surface.py <png> <mat> <options>` (without `--nasad`)
3. (once the game is not running, once for all pending tasks) `mask_audit.py` → `make_fixes.py` → `check_all.py po` →
   `vpk_build.py nasad --ok`; after each step `last` = last non-empty stdout line; non-zero code → `CHYBA <script>: <last>` and stop.
4. success: `console.log` → copy to `C:\addonlab\measure\povrch_<MMDD_HHMM>.log` and **deletion** of `console.log`
   (exception from "never delete" – documented project procedure, only with the game closed). Result = `last` of `vpk_build`.

**`own_surface --nasad`** (manual path): `check_all pred` → processing → `mask_audit` → `scale_fix_update` (if
`full_scale`) or `make_fixes` → warning "0_fixes ma vlastni …" → `check_all po` (prints the `chybejici textury…` line)
→ game running? stop → `vpk_build nasad --ok` (last line).

**Oracle trap:** the watcher always calls `make_fixes`, even when own_surface would choose `scale_fix_update`
(`full_scale` does not reach the watcher process). App: `OwnSurface` returns `full_scale` and the pipeline calls
`scale_fix_update.py` accordingly (which itself runs `make_fixes`) – **deviation in favour of correctness** (matches the
manual `--nasad` path).

## 2. App pipeline (PLAN §10)
```
[deploy lock]  → game not running? (hl2.exe) otherwise state "ceka na zavreni hry"
1. check_all.py pred          (before the first custom_src change of the batch – for install-by-button BEFORE image processing)
2. (image processing / install_rezerva – changes custom_src)
3. mask_audit.py
4. scale_fix_update.py | make_fixes.py
5. check_all.py po            → parse "== chybejici textury (sachovnice ve hre): N VMT" and the listed lines;
                                 if the list contains a VMT of a material being deployed → STOP (incomplete asset)
6. vpk_build.py nasad --ok    → the last line must match `kontrola: hra vidi \d+ souboru, custom_src\+zaklad \d+, lisi se 0`,
                                 otherwise error "deploy mismatch"
7. archive console.log (game not running only): copy to measure\povrch_MMDD_HHMM.log, verify the copy size, then delete the original
[release the lock – finally]
```
- Each step: timeout (default 15 min), output into `C:\addonlab\out\app_logs\deploy_<date>.log` and live into the UI.
- Stable lines the app relies on (PLAN §17): exit code, `lisi se 0`, `chybejici textury`. Everything else is only
  displayed. Format changes → `C:\addonlab\lessons\tools-workflow.md`.
- The game is started during a deploy → UI warning; the pipeline is not interrupted (vpk_build writes via `.tmp`).
- Pipeline output is tool data (Czech, no diacritics) and is shown as-is; the surrounding UI is localized (ADR-14).

## 3. Deploy lock `C:\addonlab\out\deploy.lock` (ADR-13)
Content (UTF-8 JSON, `indent=1`):
```json
{"kdo": "app" | "cli" | "legacy" | "claude", "pid": 1234, "pid_start": "2026-11-12T12:00:00.123+01:00",
 "od": "2026-11-12 12:00:00", "material": "wood/woodfloor007a" | null, "token": "<32 hex>"}
```
(`kdo` = holder, `od` = since.)
- Created atomically with `FileMode.CreateNew` (Python `open(p, "x")`). Exists → load it; the holder is alive (process
  `pid` exists **and** its start time = `pid_start` – protection against PID reuse) → refuse (`DeployLocked`: holder,
  since, material). Dead → stale lock: content into `removed\` via Preserve ([gamefs.md](gamefs.md) §8), log it, create a new one.
- Pipeline steps receive `ADDONLAB_DEPLOY_TOKEN=<token>` in their environment.
- Shared `tools\vpk_build.py nasad` (and `legacy\povrch.py deploy`) – **change in F6** (approved 12 Nov): lock exists,
  the token in the environment does not match and the holder is alive → print `NASAZENI BEZI: <kdo> od <od> (<material>)`,
  exit code 3, change nothing; no lock → create its own (`kdo: "cli"`) for the duration of the run and delete it in `finally`.
  Python 3.8 stdlib: process liveness via `ctypes` `OpenProcess` + `GetProcessTimes` (no psutil).
- Release: in `finally` delete **only its own** lock (token matches). Deleting the lock does not violate "never delete" –
  it is an operational file, not content (to be recorded in PLAN as an exception together with q. 7).
- `al deploy unlock`: dead holder only, after confirmation; alive → refuse.

## 4. CLI
`al deploy [--dry]` (`--dry` = only print the steps and the lock/game state), `al deploy unlock`, `al check pred|po`.

## 5. Implementation notes (F6, 13 Nov)
- Python side = new shared module `tools\deploy_lock.py` (`acquire`, `release`, `held` context manager, `Locked`,
  `EXIT_LOCKED = 3`). `vpk_build.py nasad|zabal|vrat --ok` runs inside `held("cli")`; without `--ok` (listing) no lock.
  `legacy\povrch.py deploy` runs inside `held("legacy")`; a refusal returns the `NASAZENI BEZI …` line and `step`
  keeps the tasks pending (announced once) instead of marking them `NASAZENO`.
- A stale lock: Python moves it to `removed\deploy_lock\<yyyyMMdd_HHmmss>_deploy.lock` (unique name – `shutil.move`
  overwrites on Windows); C# uses Preserve (`removed\prepsano\<day>\_app\out\deploy.lock`).
- `pid_start`: process creation FILETIME truncated to milliseconds, local offset; compared as an instant (both sides).
  A half-written lock is read twice (0.2 s apart), then treated as dead.
- App holder id = `app` (GUI and `al`). `DeployService.DeployAsync` = own lock; `RunLockedAsync(handle, …)` = under a
  lock taken earlier (install: lock → check_all pred → processing → pipeline).
- The game is checked before the lock and again before `vpk_build` (it may be started during the slow steps).
- `measure\povrch_MMDD_HHMM.log` never overwrites an earlier archive (`_2`, `_3` …) – the oracle would overwrite.
- Events: `WaitingForGameExit`, `DeployLocked`, `DeployStepStarted` (app addition 19 Nov: script + args when a
  step starts, raised by `PythonPipeline.StepStarting`; the UI `StepProgress` shows the running step with a timer),
  `DeployStepDone`, `Deployed`, `DeployFailed` (legacy texts for the first
  three with an oracle line + `Deployed`).
