# AddonLab Surfaces

A Windows 11 app that makes it easy to replace map surface textures in **Half-Life 2: MMod** (Source SDK 2013 SP).
Press **F7** on a surface in the game and the app creates a task from it. For the task you pick a new texture (your own
image from an image generator, a Poly Haven material or a texture from a Workshop addon), compare it with the original
and deploy it into the game with one click.

- **GUI** `AddonLab.exe` (WPF + WebView2, UI in Vue 3) and **CLI** `al.exe` on a shared core (.NET 10)
- English and Czech (switchable in the app)
- nothing is deleted – overwritten and removed files are moved to `removed\`, everything can be undone

![Main window – tasks on the left, layer detail on the right](docs/images/main.png)

## Interface

- **Top bar** – menu (settings, Poly Haven materials), F7 watcher switch, Events, game state, deploy lock and game
  launcher (HL2 / Episode 1 / Episode 2).
- **Tasks (left)** – F7 sample folders and their layers with state and preview; filter by state and map, search.
  Above the list: images ready to install.
- **Layer detail (right)** – everything about the selected layer (see below).
- **Agent console (bottom)** – Claude Code CLI for judgement over images and text.
- **Flash message** – the result of every action (done / warning / error) shows for 3 s under the top bar in a
  coloured box with a short chime, and is written to **Events**.

## Task and its states

One F7 sample = one task folder, every hit material (blend layers included) = one layer. Layer states:

| state | meaning |
|---|---|
| waiting for image | task created, prompt ready |
| source ready | image processed into a texture, waiting for deploy |
| waiting for game to close | deploy runs once the game is closed |
| deployed | the texture is in the game (verified: "lisi se 0" = no difference) |
| processing failed / deploy failed | details in the layer log |

## Layer detail

The detail is shown on the right of the main window above.

- **Header** – material, state, map, `setpos` to copy (where to stand in the game) and previews: HL2 original,
  new texture, the game at sample time (F7), screenshot.
- **Installed surfaces** – tiles of everything that exists for the layer: pasted images, Poly Haven, addons.
  Label **Deployed / Archive / Not deployed**, buttons **Deploy**, **Process only**, **Install again**.
  Paste an image with Ctrl+V or drop it. For 2:1 textures a region of the pasted image is picked in an editor.
- **Comparison** – slider, side by side or 3×3 tiles (shows repetition), **Enlarge (2k)** button.
- **Prompt for the image generator** – a ready prompt (scale, mood, layout), **Copy prompt** and
  **Refine with Claude** (the agent looks at the screenshot and suggests a better prompt).

![Comparison at 2048 px](docs/images/compare.png)

![Prompt for the image generator and the agent console](docs/images/prompt.png)

## Sources of a new texture

### Install from addon

![Install from addon](docs/images/addons.png)

Rule "addons first": the **Install from addon (N)** button shows every Workshop addon (and the addon reserve) that has
this material. Each tile shows size, match with the HL2 original, verdict (better / no gain / blurry / different
content) and completeness (a missing texture blocks the install). **Compare** shows the candidate at 2048 px next to
what is in the game now, or next to the original. **Install** copies its files into `custom_src\hd_ws_<id>` and deploys.

### Poly Haven

![Poly Haven](docs/images/polyhaven.png)

Pick a CC0 material from polyhaven.com, sorted by area, previewed at the same scale as in the game, with rotation,
reflections and gloss. After deploy, the **Deployed material** window tunes the gloss mask and relief (normal map
with map lighting recomputed). All deployed materials are listed in the **Poly Haven materials** menu.

### Own image

An image from the generator (made from the prompt) is pasted into Installed surfaces. **Deploy** turns it into a
seamless texture (AI upscale, VTF) and deploys it.

## Deploy

Deploys run only with the game closed and under the lock `out\deploy.lock`, so two deploys never run at once. Order:
check before → mask audit → fixes and scale → check after → VPK build → verify the game sees the same files as the
source ("lisi se 0"). Progress of the steps is shown next to the button.

## Build

```
build.cmd          # everything: lint, types, tests, build (Release)
build.cmd fast     # without npm ci and dotnet format
```

Requires: .NET 10 SDK, Node.js, WebView2, LibreOffice's Python and the tools in `C:\addonlab\tools\` (deploy pipeline).
CLI: `al --help` (e.g. `al addons candidates <material>`, `al installed list <material>`).

Plan and status (Czech): [PLAN.md](PLAN.md) · specs: [docs/spec](docs/spec) · rules for Claude: [CLAUDE.md](CLAUDE.md)
