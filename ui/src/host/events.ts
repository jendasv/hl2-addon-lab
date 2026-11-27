/**
 * App-wide event listeners. Every action of the core and of the UI's RPC methods is published by the host as an
 * `event` message (`AddonLab.Host.Contract.EventMessage`); the host store forwards each one here. A new reaction to an
 * action = one `onEvent(code, handler)` – no polling, no extra RPC.
 *
 * Codes = names of the C# event records (`SurfaceImageSaved`, `SurfaceImageRemoved`, `Deployed`, `TaskCreated`, …);
 * `'*'` listens to all of them.
 */

/** Mirrors `AddonLab.Host.Contract.EventMessage`. */
export interface HostEvent {
  code: string
  text: string
  time: string
  /** Parameters of the event record (camelCase), e.g. `{ material, image, source }`. */
  data?: Record<string, unknown> | null
  /** Result shown by the UI's flash message (`stores/flash.ts`): only in the event log, not sent to listeners. */
  level?: 'success' | 'warning' | 'error'
}

export type EventHandler = (event: HostEvent) => void

export const ANY_EVENT = '*'

const listeners = new Map<string, Set<EventHandler>>()

/** Listens to events with `code` (or `'*'` for all); returns the function that stops listening. */
export function onEvent(code: string, handler: EventHandler): () => void {
  let set = listeners.get(code)
  if (!set) {
    set = new Set()
    listeners.set(code, set)
  }
  set.add(handler)
  return () => {
    listeners.get(code)?.delete(handler)
  }
}

/** Delivers an event to its listeners and to `'*'`; a failing listener does not stop the others. */
export function emitEvent(event: HostEvent): void {
  for (const set of [listeners.get(event.code), event.code === ANY_EVENT ? undefined : listeners.get(ANY_EVENT)]) {
    for (const handler of [...(set ?? [])]) {
      try {
        handler(event)
      } catch (e) {
        console.error(`event listener for ${event.code} failed`, e)
      }
    }
  }
}

/** Removes all listeners (tests). */
export function clearEventListeners(): void {
  listeners.clear()
}
