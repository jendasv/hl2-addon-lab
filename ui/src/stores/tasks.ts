import { defineStore } from 'pinia'
import { computed, getCurrentScope, onScopeDispose, ref } from 'vue'
import { ANY_EVENT, onEvent } from '../host/events'
import { call } from '../host/rpc'
import { useHostStore } from './host'

/** Mirrors `AddonLab.Host.Ui` read models (docs/spec/ui-contract.md §2). */
export interface StateInfo {
  kind: string
  text: string
  label: string
}

export interface LayerSummary {
  material: string
  stem: string | null
  role: string | null
  map: string | null
  state: StateInfo
  image: string | null
  thumb: string | null
  modified: string
}

export interface TaskFolder {
  folder: string
  layers: LayerSummary[]
}

export interface SurfaceImage {
  name: string
  url: string
  ready: boolean
  modified: string
}

/** A tile of the card "Installed surfaces" (`InstalledSurface` on the host). */
export interface InstalledSurface {
  kind: 'image' | 'polyhaven' | 'addon'
  /** Image file, Poly Haven asset id or addon folder. */
  name: string
  url: string | null
  state: 'deployed' | 'archive' | 'notDeployed'
  date: string | null
  ready?: boolean
  /** Poly Haven: parameters of the last install (for "install again"). */
  rotate?: boolean | null
  env?: string | null
  tint?: number | null
  /** Addon: its files (or their backups) still exist. */
  available?: boolean
}

/** Key of a non-image tile in `RunningInstall.image` (only that tile spins). */
export function installedKey(s: Pick<InstalledSurface, 'kind' | 'name'>): string {
  return s.kind === 'image' ? s.name : `${s.kind}:${s.name}`
}

export interface LayerDetail {
  folder: string
  summary: LayerSummary
  blendOf: string | null
  setpos: string | null
  options: string[]
  images: Partial<Record<'hl2' | 'game' | 'new' | 'screen', string>>
  prompt: string | null
  layerText: string | null
  surfaces: SurfaceImage[]
  nextImage: string
  saveAs: string
  log: string | null
  /** Deployed Poly Haven asset; the 'new' preview then shows it over one game tile. */
  polyHaven?: string | null
  /** Aspect ratio of the HL2 texture (`2:1`), null = unknown. */
  ratio?: string | null
  /** Pasted source images `<stem>_zdroj_NN.png` (2:1 layers): only the region editor, no install. */
  sources?: SurfaceImage[]
  /** Note put in front of the prompt for the generator (2:1: a 1:1 image with two variants). */
  generatorNote?: string | null
  /** Card "Installed surfaces": images, Poly Haven and addons with their state (older hosts: missing). */
  installed?: InstalledSurface[]
  /** Number of workshop addons with the layer's material (button "Install from addon"); older hosts: missing. */
  addonCandidates?: number | null
}

/** A tile of the dialog "Install from addon" (`AddonCandidateView` on the host). */
export interface AddonCandidate {
  /** Workshop id. */
  id: string
  title: string | null
  /** 512 px preview of its base texture. */
  url: string | null
  w: number
  h: number
  hl2W: number
  /** Width of what the game shows now. */
  curW: number
  /** Match with the HL2 original (rezerva.py correlation), null = not rated. */
  corr: number | null
  /** `LEPSI`, `JINY OBSAH`, `ROZMAZANA`, `NEPRINOS`, `NOVA`, `CHYBA` (data) and its localized label. */
  verdict: string | null
  verdictLabel: string | null
  fromReserve: boolean
  /** Every texture its VMT uses exists (in the addon or the game); otherwise no install. */
  complete: boolean
  missing: string[]
  deployed: boolean
  /** custom_src folder that holds it (`hd_ws_<id>`, older installs). */
  folder: string | null
}

/** Key of a workshop candidate in `RunningInstall.image`. */
export function candidateKey(id: string): string {
  return `ws:${id}`
}

/** The only ratio with source images and the region editor for now. */
export const REGION_RATIO = '2:1'

/** Events come in bursts (save → detail → deploy steps): wait this long after the last one before refreshing. */
export const REFRESH_DELAY_MS = 300

/** Host → UI: open the region editor for a source `{ name }` (right click → More tools). Keep in sync with `HostMessage.cs`. */
export const MSG_IMAGE_EDIT_REGION = 'image.editRegion'

export interface OperationResult {
  status: string
  summary: string
  preview: string | null
}

export interface SavedImage {
  name: string
  path: string
  width: number
  height: number
  /** Saved as a source `<stem>_zdroj_NN.png` (2:1 layer, image not 2:1) → open the region editor. */
  source?: boolean
}

export interface RunningInstall {
  folder: string
  material: string
  image: string
  processOnly: boolean
}

export interface TaskFilters {
  state: string | null
  map: string | null
  search: string
}

/** Folders with only the layers matching the filters (folders without a match are dropped). */
export function filterFolders(folders: TaskFolder[], f: TaskFilters): TaskFolder[] {
  const q = f.search.trim().toLowerCase()
  return folders
    .map((folder) => ({
      ...folder,
      layers: folder.layers.filter(
        (l) =>
          (!f.state || l.state.kind === f.state) &&
          (!f.map || l.map === f.map) &&
          (!q || l.material.toLowerCase().includes(q) || folder.folder.toLowerCase().includes(q)),
      ),
    }))
    .filter((folder) => folder.layers.length > 0)
}

/**
 * Text for the image generator: the PROMPT sub-block without its heading line (`PROMPT (…)`), negative line kept.
 * Line breaks are normalized to `\n`.
 */
export function promptForClipboard(prompt: string, note?: string | null): string {
  const lines = prompt.replace(/\r\n?/g, '\n').split('\n')
  if (lines[0]?.startsWith('PROMPT')) lines.shift()
  const text = lines.join('\n').trim()
  // the generator note goes first (e.g. 2:1 → 1:1 with two variants), once
  return note && !text.includes(note) ? `${note}\n\n${text}` : text
}

export const useTasksStore = defineStore('tasks', () => {
  const folders = ref<TaskFolder[]>([])
  const loading = ref(false)
  const error = ref<unknown>(null)
  const filters = ref<TaskFilters>({ state: null, map: null, search: '' })
  const selected = ref<{ folder: string; material: string } | null>(null)
  const detail = ref<LayerDetail | null>(null)
  /** The one install running from this window: which layer, which image, which button. */
  const running = ref<RunningInstall | null>(null)

  const filtered = computed(() => filterFolders(folders.value, filters.value))
  const maps = computed(() =>
    [...new Set(folders.value.flatMap((f) => f.layers.map((l) => l.map)).filter((m): m is string => !!m))].sort(),
  )
  const kinds = computed(() =>
    [...new Set(folders.value.flatMap((f) => f.layers.map((l) => l.state.kind)))].map((kind) => ({ kind })),
  )

  async function load(): Promise<void> {
    loading.value = true
    try {
      folders.value = await call<TaskFolder[]>('tasks.list')
      error.value = null
    } catch (e) {
      error.value = e
    } finally {
      loading.value = false
    }
  }

  async function select(folder: string, material: string): Promise<void> {
    selected.value = { folder, material }
    await loadDetail()
  }

  async function loadDetail(): Promise<void> {
    const s = selected.value
    if (!s) return
    try {
      const d = await call<LayerDetail>('task.detail', { folder: s.folder, material: s.material })
      // a newer selection may have won meanwhile
      if (selected.value === s) detail.value = d
    } catch (e) {
      if (selected.value === s) {
        detail.value = null
        error.value = e
      }
    }
  }

  /** Installs one image of the selected layer (processing + deploy); answers when everything ends. */
  async function install(image: string, processOnly: boolean): Promise<OperationResult> {
    const s = selected.value
    if (!s) throw new Error('no layer selected')
    running.value = { folder: s.folder, material: s.material, image, processOnly }
    try {
      return await call<OperationResult>('install.run', { material: s.material, folder: s.folder, image, processOnly })
    } finally {
      running.value = null
      await Promise.all([load(), loadDetail()])
    }
  }

  /**
   * Installs a Poly Haven asset (with its last parameters) or an addon of the selected layer again; images use
   * `install`. Answers when the deploy ends.
   */
  async function reinstall(item: InstalledSurface): Promise<OperationResult> {
    const s = selected.value
    if (!s) throw new Error('no layer selected')
    if (item.kind === 'image') return install(item.name, false)
    running.value = { folder: s.folder, material: s.material, image: installedKey(item), processOnly: false }
    try {
      return item.kind === 'polyhaven'
        ? await call<OperationResult>('polyhaven.apply', {
            folder: s.folder,
            material: s.material,
            asset: item.name,
            rotate: !!item.rotate,
            env: item.env === 'venku' ? 'venku' : 'uvnitr',
            ...(typeof item.tint === 'number' ? { tint: item.tint } : {}),
          })
        : await call<OperationResult>('installed.reinstallAddon', { folder: s.folder, material: s.material, addon: item.name })
    } finally {
      running.value = null
      await Promise.all([load(), loadDetail()])
    }
  }

  /** Installs a workshop addon's version of the selected layer (into `custom_src\hd_ws_<id>`) and deploys it. */
  async function installAddon(id: string): Promise<OperationResult> {
    const s = selected.value
    if (!s) throw new Error('no layer selected')
    running.value = { folder: s.folder, material: s.material, image: candidateKey(id), processOnly: false }
    try {
      return await call<OperationResult>('addons.install', { folder: s.folder, material: s.material, id })
    } finally {
      running.value = null
      await Promise.all([load(), loadDetail()])
    }
  }

  /** Saves a PNG (base64) for the selected layer; `region` = a crop from the region editor (never a new source). */
  async function saveImage(data: string, region = false): Promise<SavedImage> {
    const s = selected.value
    if (!s) throw new Error('no layer selected')
    const r = await call<SavedImage>('image.save', { folder: s.folder, material: s.material, data, ...(region ? { region } : {}) })
    await loadDetail()
    return r
  }

  /** Moves a generated image of the selected layer to `removed\` (nothing is deleted); returns the backup path. */
  async function removeImage(image: string): Promise<string> {
    const s = selected.value
    if (!s) throw new Error('no layer selected')
    try {
      const r = await call<{ removed: string; backup: string }>('image.remove', { folder: s.folder, material: s.material, image })
      return r.backup
    } finally {
      await loadDetail()
    }
  }

  // every action (new tasks, saved/removed images, processing, deploys) is an event -> refresh the task list, the
  // layer detail and the install bar (debounced: one burst of events = one refresh)
  const host = useHostStore()
  let timer: ReturnType<typeof setTimeout> | undefined
  const stopListening = onEvent(ANY_EVENT, () => {
    clearTimeout(timer)
    timer = setTimeout(() => void Promise.all([load(), loadDetail(), host.refreshOverview().catch(() => undefined)]), REFRESH_DELAY_MS)
  })
  // the store lives in pinia's effect scope: stop listening when it is disposed (tests, HMR)
  if (getCurrentScope()) {
    onScopeDispose(() => {
      stopListening()
      clearTimeout(timer)
    })
  }

  return { folders, loading, error, filters, selected, detail, running, filtered, maps, kinds, load, select, loadDetail, install, reinstall, installAddon, saveImage, removeImage }
})
