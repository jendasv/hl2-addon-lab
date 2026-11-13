import { defineStore } from 'pinia'
import { ref } from 'vue'
import { on } from '../host/bridge'
import { MSG_EVENT, MSG_STATUS, call } from '../host/rpc'

/** Mirrors `AddonLab.Host.Ui.StatusInfo`. */
export interface LockInfo {
  holder: string | null
  since: string | null
  material: string | null
  alive: boolean
}

export interface StatusInfo {
  gameRunning: boolean
  lock: LockInfo | null
  /** `Running` (this window), `None` (free), `AlreadyRunning` (another app / `al watch`), `LegacyRunning` (povrch.py). */
  watcher: string
  watcherHere: boolean
  busy: string | null
}

/** Mirrors `AddonLab.Host.Contract.EventMessage`. */
export interface HostEvent {
  code: string
  text: string
  time: string
}

export interface ReadyImage {
  material: string
  image: string
  folder: string
}

export interface InstallOverview {
  ready: ReadyImage[]
  pending: string[]
}

export const MAX_EVENTS = 500

/** Live state pushed by the host: status every 2 s and the event stream (newest last, capped). */
export const useHostStore = defineStore('host', () => {
  const status = ref<StatusInfo | null>(null)
  const events = ref<HostEvent[]>([])

  on(MSG_STATUS, (payload) => {
    status.value = payload as StatusInfo
  })
  on(MSG_EVENT, (payload) => {
    events.value.push(payload as HostEvent)
    if (events.value.length > MAX_EVENTS) events.value.splice(0, events.value.length - MAX_EVENTS)
  })

  const overview = ref<InstallOverview>({ ready: [], pending: [] })

  function clearEvents(): void {
    events.value = []
  }

  async function refreshStatus(): Promise<void> {
    status.value = await call<StatusInfo>('status.get')
  }

  async function refreshOverview(): Promise<void> {
    overview.value = await call<InstallOverview>('install.list')
  }

  /** Starts the F7 watcher in this window; returns why not (`AlreadyRunning`, `LegacyRunning`) or null. */
  async function startWatch(): Promise<string | null> {
    const r = await call<{ started: boolean; block: string | null }>('watch.start')
    return r.started ? null : r.block
  }

  async function stopWatch(): Promise<void> {
    await call('watch.stop')
  }

  return { status, events, overview, clearEvents, refreshStatus, refreshOverview, startWatch, stopWatch }
})
