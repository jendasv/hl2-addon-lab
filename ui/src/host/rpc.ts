/**
 * Request / response over the bridge (contract `AddonLab.Host/Contract/Rpc.cs`):
 * UI → host `{ type: 'rpc', payload: { id, method, params } }`, host → UI `{ type: 'rpc.result', payload: { id, ok, result, error } }`.
 * Long operations (install, deploy) answer when done; progress comes as `event` messages meanwhile.
 */
import { isHosted, on, send } from './bridge'

export const MSG_RPC = 'rpc'
export const MSG_RPC_RESULT = 'rpc.result'
export const MSG_EVENT = 'event'
export const MSG_STATUS = 'status'

export interface RpcErrorInfo {
  code: string
  message: string
}

/** Rejection of `call`: `code` is translated by the UI (`rpc.error.<code>`), `message` is the technical detail. */
export class RpcError extends Error {
  readonly code: string
  constructor(info: RpcErrorInfo) {
    super(info.message)
    this.code = info.code
  }
}

interface RpcResultPayload {
  id: number
  ok: boolean
  result?: unknown
  error?: RpcErrorInfo | null
}

interface Pending {
  resolve: (value: unknown) => void
  reject: (reason: RpcError) => void
}

const pending = new Map<number, Pending>()
let nextId = 1
let listening = false

function listen(): void {
  if (listening) return
  listening = true
  on(MSG_RPC_RESULT, (payload) => {
    const r = payload as RpcResultPayload
    const p = pending.get(r.id)
    if (!p) return
    pending.delete(r.id)
    if (r.ok) p.resolve(r.result)
    else p.reject(new RpcError(r.error ?? { code: 'failed', message: '' }))
  })
}

/** Calls a host method. Outside WebView2 it rejects with `notHosted`. */
export function call<T>(method: string, params?: Record<string, unknown>): Promise<T> {
  listen()
  if (!isHosted() && !testHook) return Promise.reject(new RpcError({ code: 'notHosted', message: method }))
  const id = nextId++
  return new Promise<T>((resolve, reject) => {
    pending.set(id, { resolve: resolve as (v: unknown) => void, reject })
    if (testHook) testHook({ id, method, params })
    else send(MSG_RPC, { id, method, params })
  })
}

/** Tests: intercept outgoing requests instead of the WebView2 bridge. */
let testHook: ((request: { id: number; method: string; params?: Record<string, unknown> }) => void) | null = null
export function setTestHook(hook: typeof testHook): void {
  testHook = hook
}
