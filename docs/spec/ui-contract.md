# UI ↔ host contract (F7)

Transport: WebView2 `postMessage`, every message `{ "type": string, "payload"?: any }` (JSON, camelCase).
C#: `AddonLab.Host/Contract` (`HostMessage`, `Rpc.cs`), router `AddonLab.Host/Ui/UiHost.cs`, methods `Ui/UiMethods.cs`,
read models `Ui/TaskQueries.cs`. TypeScript: `ui/src/host/bridge.ts`, `ui/src/host/rpc.ts`, stores in `ui/src/stores/`.

## 1. Message types

| type | direction | payload |
|---|---|---|
| `ui.ready` | UI → host | – (host answers with `settings.language`, starts the status timer) |
| `settings.language` | host → UI | `{ language }` |
| `settings.setLanguage` | UI → host | `{ language }` |
| `rpc` | UI → host | `{ id, method, params? }` |
| `rpc.result` | host → UI | `{ id, ok, result, error: { code, message } \| null }` – always sent for a request (not after window close) |
| `event` | host → UI | `{ code, text, time, data }` – every core `AppEvent`; `code` = record name, `text` localized (`EventText`), `time` HH:mm:ss, `data` = the record's properties (camelCase) for UI listeners |
| `status` | host → UI | `StatusInfo` every 2 s and right after watcher / install / deploy changes |
| `console.output` | host → UI | `{ data }` – agent console text (VT, UTF-8 decoded across reads) |
| `console.exit` | host → UI | `{ code }` – after the last output (the console is closed 250 ms after the process ends, then EOF) |

**Events = the app's change notifications.** Every action publishes an `AppEvent` on the core `IEventBus` – core
services (tasks, processing, deploy, Poly Haven, refinement) and the UI's own RPC actions (`image.save` / `image.crop`
→ `SurfaceImageSaved { material, image, source }`, `image.remove` → `SurfaceImageRemoved { material, image, backup }`).
An installable image saved by the app is "ready to install" only once it is older than `InstallService.MinAge` (3 s,
guard against half-written files): the host calls `InstallService.Detect(image)` 3.5 s after the save →
`ImageDetected { image, material }`.
The host store logs each one (Events drawer) and hands it to `ui/src/host/events.ts`: `onEvent(code | '*', handler)`
returns an unsubscribe function. The tasks store listens to `'*'` and refreshes the task list, the layer detail and
the install bar (`install.list`) 300 ms after the last event of a burst. A new action = publish an event (+ `event.<Code>`
text in both `.resx`); a new reaction = one `onEvent`.

`rpc` handlers run off the WPF UI thread; posting back is marshalled by the window. Error codes: `badRequest`,
`unknownMethod`, `notFound`, `failed`, `busy` (another install/deploy runs in this window), `noImage`, `notHosted`
(UI outside WebView2). The UI translates `rpc.error.<code>`; `message` is a technical detail (path, material).

## 2. Methods (F7a)

| method | params | result |
|---|---|---|
| `status.get` | – | `StatusInfo { gameRunning, lock: { holder, since, material, alive } \| null, watcher, watcherHere, busy }`; `watcher` = `Running` (this window) or the `WatchBlock` name (`None` = free, `AlreadyRunning` = another app / `al watch`, `LegacyRunning` = `povrch.py`) |
| `tasks.list` | – | `TaskFolder[] { folder, layers: LayerSummary[] }`, newest folder first; `LayerSummary { material, stem, role, map, state: { kind, text, label }, image, thumb, modified }` |
| `task.detail` | `folder, material` | `LayerDetail { folder, summary, blendOf, setpos, options, images: { hl2?, game?, new?, screen? }, prompt, layerText, surfaces: [{ name, url, ready, modified }], nextImage, saveAs, log, polyHaven?, ratio?, sources?: [same as surfaces], generatorNote?, installed?: [{ kind (image\|polyhaven\|addon), name, url, state (deployed\|archive\|notDeployed), date, ready, rotate?, env?, tint?, available }], addonCandidates? }` – `ratio` = `a:b` of the used HL2 part (layer line `HL2 textura WxH, využito …`, else `hl2_<stem>.png`); `sources` = pasted `<stem>_zdroj_NN.png`; `generatorNote` = notes put in front of the prompt: `PromptTemplate.TwoToOneSquareNote` for 2:1 (§4 Region editor) and always `PromptScale.Note` – scale and tiling: the real area of one texture repetition from `out\near_area.json` (units per texture width × 2.54 cm; 128 = 3.25 m when unknown), a zoomed-out view with a lot of material, tiny numerous details, no recognizable motif; it wins over an older area stated in the prompt text; `installed` = the card "Installed surfaces": every image of the layer, every Poly Haven asset and addon of the task history `nasazeni` (`DeployHistory`; derived from `obrazek`/state/`polyhaven`/`polyhaven_predchozi` for older tasks) plus what wins in custom_src now (`SurfaceSources.Current`: the VMT winner without `0_fixes` → its `$basetexture` → the VTF winner; `pbr_surfaces` = Poly Haven, `hd_aa_vlastni_povrchy` = our image, other folder = addon, `0_tex` = the folder it was copied from); order deployed, archive (newest first), not deployed; Poly Haven url = `novy_<stem>.png` when deployed, else the CDN thumbnail; addon url = `addon_<addon>_<stem>.png` (task folder, from its base texture or the backup); `polyHaven` is set only while Poly Haven wins |
| `watch.start` | – | `{ started, block }` (`block` = why not: `AlreadyRunning`, `LegacyRunning`) |
| `watch.stop` | – | null |
| `install.list` | – | `{ ready: [{ material, image, folder }], pending: [material] }` |
| `install.run` | `material, folder?, image?, processOnly?, upscaler?` | `{ status (InstallStatus), summary, preview }` – answers when processing + deploy end; when the image is the task's processed source still waiting (`SourceReady` + same `obrazek`) and `processOnly` is false, it only deploys (no second processing) |
| `deploy.pending` | – | `{ status (DeployStatus), summary, preview: null }` |
| `image.save` | `folder, material, data` (base64 PNG), `region?` | `{ name, path, width, height, source }` (§4); a 2:1 layer + an image not 2:1 (±2 %) → saved as the source `<stem>_zdroj_NN.png` (`source: true`); `region: true` never makes a source |
| `image.rows` | `folder, material, image` (a source) | `{ width, height, rows[] }` – mean brightness 0–255 of each row (region editor presets find the line between the variants) |
| `image.crop` | `folder, material, image` (a source), `x, y, w, h` | `{ name, path, width, height, source: false }` – the 2:1 frame (±1 px, inside the image, else `badRequest`) cut on the host into the next `<stem>_NN.png` |
| `prompt.proposal` | `folder, material` | `{ block, note, applied }` or null; `applied` = `pouzito` stamp, `yes` when the PROMPT block already equals the proposal, null |
| `prompt.refine` | `folder, material` | same as `prompt.proposal` after the agent ran (error `agent` when the CLI fails); minutes |
| `prompt.apply` | `folder, material` | `{ outcome }` = `ApplyOutcome` (`Applied`, `AlreadyApplied`, `Conflict`, `NoProposal`, `NoLayer`) |
| `settings.get` | – | `SettingsInfo { settings: { paths, ai: { upscalerModel, upscayl, gpu, agent } }, missingPaths, secrets: { openai: bool }, models: [{ id, name, upscayl, sizeMb, license, state }], file }` |
| `settings.save` | `settings` (same shape), `secrets?: { openai: value \| "" (remove) }` | `SettingsInfo`; unknown keys and the language stay; takes effect after an app restart |
| `image.remove` | `folder, material, image` | `{ removed, backup }` – moves the layer's own `surfaces\<stem>_NN.png` to `removed\` (Preserve; nothing is deleted); refused while an operation runs (`busy`); other names → `notFound` |
| `polyhaven.search` | `folder, material, query?` | `PhSearchResult { supported, family, floor, profile, tileM, tileEstimated, conflicts[], current, catalog, assets[] }` – candidates by the material kind (catalog: app cache 1 day → API → `work\pbr\ph_textures.json`) |
| `addons.candidates` | `folder, material` | `[{ id, title, url, w, h, hl2W, curW, corr, verdict, verdictLabel, fromReserve, complete, missing, deployed, folder }]` – dialog "Install from addon": workshop addons with the layer's material, rated and sorted ([reserve.md](reserve.md) §3); `url` = `kand_<id>_<stem>.png` (512 px) in the task folder; `addonCandidates` of `task.detail` = their number (index only) |
| `addons.preview2k` | `folder, material, id` | `{ url }` – `kand_<id>_<stem>_2k.png` (2048 px) for the comparison dialog; unknown id / no texture → `notFound` |
| `addons.install` | `folder, material, id` | `OperationResult` – `SurfaceSwitch.InstallFromWorkshopAsync` into `custom_src\hd_ws_<id>` (exclusive like the other installs) |
| `installed.reinstallAddon` | `folder, material, addon` | `OperationResult` – `SurfaceSwitch.ReinstallAddonAsync`: deploy lock, check_all pred, the addon's files back from their backups, what would win over it moved to `removed\` (VMTs ahead of it, our textures of the same names; Poly Haven withdrawn), pipeline with `scale_fix_update`, winner check; images go through `install.run` (before its deploy `ClearForImage` moves a winning Poly Haven / addon VMT that does not use the HL2 texture name), Poly Haven through `polyhaven.apply` with the tile's `rotate/env/tint` |
| `polyhaven.apply` | `folder, material, asset, rotate, env (uvnitr\|venku), tint?` | `OperationResult` – recipe line + `surf.py build` + pipeline (`busy` while another operation runs); errors `noCatalog`, `notFound` |
| `polyhaven.gloss` | `folder, material, tint` | `OperationResult` – only the gloss of the deployed material: `tint=` in its recipe line → `surf.py build` (cached textures, new VMT) → pipeline (~1 min) |
| `relief.info` | `material, folder?` (without folder: the material's newest task, or none) | `ReliefInfoView { material, supported, reason (noRecipe\|notWinner), asset, env, tint, glossLow, glossHigh, glossExplicit, mask { cover, mean, dead, smoothLow, smoothHigh, suggestedLow, suggestedHigh }?, variant, sampleMap, maps[] { map, faces, native, selected, built, sample }, secondsPerMap, normalStrength, envLocal, originalEnvmap, glossAo, deployed { maskMean, tint, strength, envmap }?, state (Ok\|Weak\|Strong\|EmptyMask\|LocalCubemap\|Matte\|Metal)?, hasTask }` – deployed material window (blocks Reflections / Gloss / Relief; `deployed` measured from the deployed VMT + mask texture, reference 0.03 with a fixed map); maps from `out\app_relief\map_index.json` (all game maps, first scan ~10 s) |
| `relief.apply` | `material, folder?, maps[], tint, env, glossLow?, glossHigh?, normalStrength?, envLocal?, glossAo?` | `OperationResult` – recipe line (tint, env, gloss range, `normal_strength`, `env_local=0` when envLocal=false, `gloss_ao_low/high` 0.75/0.90 when glossAo; without a task the task state is not written; empty mask → suggested range automatically) + `surfaces\relief.json` + `bsp_rename --map` / `bsp_wvt_scale` (changed maps) + `surf.py build` (material and variant) + `bsp_bump --map=<m>` per map (vrad ~3 min, cached) + pipeline |
| `relief.list` | – | `MaterialGlossView[] { material, asset, profile, deployed { maskMean, tint, strength, envmap }, state, aoMask, folder, area, maps }` – sorted by area (m², dface_t.area of all maps the game loads, renamed copies with the same pbr_surfaces base texture included; map index cache v2), every recipe with a Poly Haven asset whose VMT is in `custom_src\pbr_surfaces` (page „Poly Haven materials“ in the menu; `al relief list`) |
| `relief.cancel` | – | `{ state: cancelling\|idle\|packing }` – stops a running `relief.apply` (not through the busy slot): the script is killed, the recipe, relief.json, map lists and the material's/variant's VMT + textures are restored from a snapshot taken before the first write (newer files to `removed\`), touched maps and 0_fixes are rebuilt; `relief.apply` then returns status `Cancelled`. Refused (`packing`) once `vpk_build` started – the VPK is never left half-packed |
| `polyhaven.revert` | `folder, material` | `OperationResult` – undoes the last apply (task key `polyhaven_predchozi`: previous recipe line, winner, moved VMTs, scale fix); error `nothingToRevert` |
| `console.start` | `cols, rows` | `{ started }` – starts the agent CLI in a pseudo console (once per window; a running one is only resized); error `agent` |
| `console.input` | `data` (typed text / VT) | null |
| `console.resize` | `cols, rows` | null |
| `console.stop` | – | null – closes the pseudo console, the agent ends |
| `console.status` | – | `{ running }` |
| `game.options` | – | `GameOption[] { id (hl2, ep1, ep2), folder, path, available (gameinfo.txt), addons (= paths.game) }` |
| `game.launch` | `id` | `{ launched }` – `steam.exe -applaunch 243730 -game <path> -console -condebug`; errors `gameRunning`, `deploying` (live deploy lock), `noSteam`, `notFound` |

`state.kind` = `TaskStateKind` name; `state.text` = raw `stav` (data); `state.label` = localized label.
`setpos` = first sample rounded half-to-even (same as the prompt header).

## 3. Files in the UI

WebView2 virtual hosts (read-only folder mappings set by the window):
- `https://tasks.addonlab.local/<folder>/<file>` → tasks root (`app\data\povrchy`): `hl2_/hra_/novy_<stem>.png`, `screen.jpg`;
- `https://surfaces.addonlab.local/<file>` → `C:\addonlab\surfaces` (`<stem>_NN.png`).

Every URL ends with `?v=<mtime ticks>` so a rewritten preview reloads. Folder names with `..`, `/` or `\` are refused.

## 4. Screens

- **Tasks (F7b)**: `TaskList.vue` (folders → layers, filters state / map / search in `stores/tasks.ts filterFolders`,
  reload debounced 700 ms after any `event`) and `LayerDetail.vue` (`task.detail`; copy setpos, prompt without the
  `PROMPT …` heading (`promptForClipboard`) and the save-as path; install / process-only per generated image via
  `install.run`). The tag shows the short UI label `state.<kind>`; the full localized label (with detail) is the tooltip.
- **Image paste (F7b+)**: in the layer detail Ctrl+V, drag & drop (file or image from a browser) or the "Paste from
  clipboard" button send `image.save { folder, material, data: base64 PNG }` (non-PNG is converted to PNG in the UI
  via canvas; PNG is sent byte-exact). The host checks the PNG signature + IHDR (`notImage`), writes
  `surfaces\.<stem>_<guid>.part` and renames it to the next free `<stem>_NN.png` (never overwrites, `noStem` when the
  layer has no stem). Result `{ name, path, width, height }`. Clipboard read is allowed only for the app's own origin.
- **Watcher and install (F7c)**: `StatusBar.vue` in the header (game, deploy lock with holder / stale lock, `busy`,
  watcher switch – disabled when the watcher runs elsewhere: `AlreadyRunning`, `LegacyRunning`), `EventsDrawer.vue`
  (event stream, newest first, clear), `InstallBar.vue` above the task list (`install.list`: ready images → open the
  layer, pending materials → `deploy.pending`). Overview reloads with the task list after events.
- **Comparison (F7d)**: `ComparePanel.vue` in the layer detail – slider (left image clipped over the right one) or side by
  side between any two of hl2 / game / new / `<stem>_NN.png` versions (default hl2 × new, `compare.ts`), and a 3×3 tile
  of one image. Going back to an older version = Install on it (processed and deployed again).
- **Settings (F7e)**: `SettingsPage.vue` (header button toggles it with the layer detail; picking a layer returns to the
  detail). API keys are write-only (DPAPI, `SecretProtector`), never sent back to the UI.
- **Agent console (F7f, ADR-17)**: `AgentConsolePanel.vue` at the bottom (xterm.js 5.5 + fit addon): collapsed bar, first
  expand starts the agent, top edge drag sets the height (localStorage), Start / Stop, Enter restarts after an exit.
  Host: `Terminal/PseudoConsole.cs` (ConPTY via Win32, `STARTF_USESTDHANDLES` with null handles), `Ui/ConsoleMethods.cs`
  (workspace prepared by `AgentWorkspace.Ensure`, `al.exe` found next to the app or in the CLI build output).
- **Game launcher**: `GameLauncher.vue` in the header – dropdown (game), Launch button, the chosen game shown next to it
  (remembered in localStorage); disabled while the game runs.
- **Delete image**: a ✕ button appears on hover over a generated image in the detail; a confirmation (the current
  state's image says the deployed texture stays) and then `image.remove`.
- **Poly Haven dialog (F7g, ADR-20)**: `PolyHavenDialog.vue` from the images card of the detail – candidate grid (thumbnails
  from the Poly Haven CDN), search, HL2 3×3 next to the asset at the same world scale (`phTileSize`), rotate 90°,
  reflections inside/outside, list of addons that would win (moved to `removed\` on Use), Use. Core: `PolyHaven/`
  (`PolyHavenCatalog`, `PolyHavenMatch`, `PolyHavenInstall`); CLI `al polyhaven search|apply`.
- **Gloss** (13. 11.): `PhSearchResult.gloss { current, default, profile, original }`; default = 0 (matte, no `$envmap`) when the
  HL2 original VMT has no `$envmap`, else the profile tint from `surfaces\profiles.txt`. The recipe line always carries
  `tint=`. Dialog: slider 0–0.6 (marks matte / profile), "Change gloss only" when the deployed asset is shown and the value differs.
- **Deployed-look preview** (13. 11.): after a Poly Haven apply (and a revert back to an asset) `novy_<stem>.png` is written from
  the `pbr_surfaces` VTF repeated over one game tile (tileM / asset size, aspect of `hl2_<stem>.png`); after a revert to an own
  surface it is rewritten from `hd_aa_vlastni_povrchy`, otherwise moved to `removed\`. `LayerDetail.polyHaven` = deployed asset;
  the detail shows the previews in the order HL2 original, deployed ("Deployed – Poly Haven <asset>"), at sample time, screenshot.
  CLI `al polyhaven preview <mat>`.
- **Deployed material window (19. 11.)**: `DeployedMaterialDialog.vue`, opened by „Deployed material…“ in the Poly Haven
  dialog when an asset is deployed. Look: environment, gloss, gloss mask range (two-handle slider 0–1) with the mask
  cover of the asset's roughness and a warning + „Use suggested“ when the mask is empty. Relief in light: checkbox list
  of the maps using the material (faces, tags sample / has bump lighting (disabled) / relief ready); default = the maps
  in relief.json, else the sample map; buttons Sample map only / All / None; estimate (maps needing vrad × 3 min). The
  variant (same-length name, `ReliefConfig.VariantName`) is built once from the original's recipe and reused in every
  map. `StepProgress` shows the steps incl. `bsp_rename` / `bsp_bump` with their maps. Core `Relief/` (`ReliefService`,
  `ReliefConfig`, `MapMaterialIndex`, `GlossMask`), `PolyHaven/RecipeOptions`; CLI `al relief info|apply`.
- **Header and menu (18. 11.)**: one row, 52 px. Left: `AppMenu.vue` (hamburger – three lines, open = middle fades, outer
  two cross; dropdown Settings / Close settings and Quit AddonLab → host message `app.quit` closes the window, disabled while
  `status.busy`), status bar (lock, busy, F7 watcher, events), host tag. Right edge: `GameLauncher.vue` with the game state tag
  (`status-game`, moved from the status bar) before the game choice and Launch. The title "AddonLab Surfaces – New map
  surfaces for HL2: MMod" is the page title; the window copies it (`DocumentTitleChanged`) next to the icon. Language is only
  in Settings.
- **Region editor (2:1 textures, 18. 11.)**: generators (Gemini) do not offer 2:1. For a layer with `ratio` 2:1 the shown and
  copied prompt starts with `generatorNote` (a 1:1 image with two 2:1 variants stacked; prompt.txt, the template and
  `povrch.py` stay unchanged). A pasted image that is not 2:1 is saved as a source `surfaces\<stem>_zdroj_NN.png` – it does not
  match `<stem>_\d+\.png`, so neither the install scan nor the legacy watcher processes it. Sources have only "Select region"
  (and ✕) in the images card; `RegionEditor.vue` (n-modal) shows the source with a 2:1 frame: drag = move, corner = resize with
  the ratio kept (`regionFrame.ts`), presets Top / Bottom half (dividing line from `image.rows`: rows in 45–55 % height differing
  from the band median by > 40, else a 1 % margin) and Largest; Confirm = `image.crop` → next `<stem>_NN.png`, which behaves like
  any generated image (install, process only, compare, delete); the editor stays open, Close ends it.
  Right click on a source: the window adds "Select 2:1 region…" to the WebView2 menu "More tools" (`ContextMenuRequested`,
  submenu whose name contains `tools`, else at the end) → host message `image.editRegion { name }` → the detail opens the editor.
