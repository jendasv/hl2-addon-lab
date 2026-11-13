import { defineStore } from 'pinia'
import { ref } from 'vue'
import { on } from '../host/bridge'
import { MSG_EVENT, MSG_STATUS } from '../host/rpc'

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
  /** `Running` (this app), `Free`, `App` (another instance), `Legacy` (povrch.py watch). */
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

  function clearEvents(): void {
    events.value = []
  }

  return { status, events, clearEvents }
})
