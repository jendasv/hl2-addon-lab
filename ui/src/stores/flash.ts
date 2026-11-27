import { defineStore } from 'pinia'
import { ref } from 'vue'
import { useHostStore } from './host'
import { playChime } from '../host/sound'

/**
 * Global flash message (user 26 Nov): the result of an action (done / failed / a threat) shows for a moment in one box
 * under the header, above everything (dialogs too), and goes to the event log, so it can be read later.
 */
export type FlashKind = 'success' | 'warning' | 'error'

/** How long a message stays (then it slides away). */
export const FLASH_MS = 3000

/** Code of the event-log entry of a flash message. */
export const FLASH_EVENT = 'UiResult'

export interface Flash {
  id: number
  kind: FlashKind
  text: string
}

/** Statuses of `OperationResult` / `DeployOutcome` that are not a failure but need attention. */
const WARNING_STATUSES = new Set(['WaitingForGame', 'GameRunning', 'Locked', 'Cancelled'])
const SUCCESS_STATUSES = new Set(['Deployed', 'Processed', 'Applied', 'AlreadyApplied', 'Removed'])

/** Kind of a host status (`Deployed` → success, `WaitingForGame` → warning, anything else → error). */
export function kindOfStatus(status: string): FlashKind {
  return SUCCESS_STATUSES.has(status) ? 'success' : WARNING_STATUSES.has(status) ? 'warning' : 'error'
}

function clock(): string {
  const d = new Date()
  return [d.getHours(), d.getMinutes(), d.getSeconds()].map((n) => String(n).padStart(2, '0')).join(':')
}

export const useFlashStore = defineStore('flash', () => {
  const current = ref<Flash | null>(null)
  let next = 1
  let timer: ReturnType<typeof setTimeout> | undefined

  /** Shows the message for {@link FLASH_MS} (a newer one replaces it) and logs it into the events. */
  function show(kind: FlashKind, text: string): void {
    clearTimeout(timer)
    const f = { id: next++, kind, text }
    current.value = f
    playChime(kind)
    timer = setTimeout(() => {
      if (current.value?.id === f.id) current.value = null
    }, FLASH_MS)
    useHostStore().logLocal({ code: FLASH_EVENT, text, time: clock(), level: kind })
  }

  const success = (text: string): void => show('success', text)
  const warning = (text: string): void => show('warning', text)
  const error = (text: string): void => show('error', text)

  /** Result of an install / deploy (`status` of the host) with its text. */
  function status(status: string, text: string): void {
    show(kindOfStatus(status), text)
  }

  function dismiss(): void {
    clearTimeout(timer)
    current.value = null
  }

  return { current, show, success, warning, error, status, dismiss }
})
