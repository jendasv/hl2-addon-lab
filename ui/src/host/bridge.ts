/**
 * Bridge to the .NET host (WPF + WebView2) via `window.chrome.webview.postMessage`.
 * Message contract mirrors `AddonLab.Host/Contract`: `{ type: string, payload?: unknown }`.
 * Outside WebView2 (vite dev server, tests) the bridge runs in browser mode and messages are dropped.
 */
export interface HostMessage {
  type: string
  payload?: unknown
}

type Handler = (payload: unknown) => void

interface WebView {
  postMessage(message: unknown): void
  addEventListener(type: 'message', listener: (e: MessageEvent) => void): void
}

function webview(): WebView | undefined {
  return (window as unknown as { chrome?: { webview?: WebView } }).chrome?.webview
}

const handlers = new Map<string, Set<Handler>>()
let listening = false

function ensureListening(): void {
  const wv = webview()
  if (listening || !wv) return
  listening = true
  wv.addEventListener('message', (e) => dispatch(e.data as HostMessage))
}

/** Delivers a message to subscribers (also used by tests to simulate the host). */
export function dispatch(message: HostMessage): void {
  handlers.get(message.type)?.forEach((h) => h(message.payload))
}

export function isHosted(): boolean {
  return webview() !== undefined
}

export function send(type: string, payload?: unknown): void {
  webview()?.postMessage({ type, payload } satisfies HostMessage)
}

export function on(type: string, handler: Handler): () => void {
  ensureListening()
  let set = handlers.get(type)
  if (!set) {
    set = new Set()
    handlers.set(type, set)
  }
  set.add(handler)
  return () => set.delete(handler)
}
