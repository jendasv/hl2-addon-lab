import { afterEach, describe, expect, it } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { dispatch } from '../src/host/bridge'
import { MSG_EVENT, MSG_RPC_RESULT, MSG_STATUS, RpcError, call, setTestHook } from '../src/host/rpc'
import { MAX_EVENTS, useHostStore } from '../src/stores/host'

afterEach(() => setTestHook(null))

describe('rpc', () => {
  it('pairs answers by id and rejects with the error code', async () => {
    const sent: { id: number; method: string }[] = []
    setTestHook((r) => sent.push(r))
    const a = call<{ text: string }>('echo', { text: 'hi' })
    const b = call('nope')
    expect(sent.map((s) => s.method)).toEqual(['echo', 'nope'])

    // answers out of order
    dispatch({ type: MSG_RPC_RESULT, payload: { id: sent[1]!.id, ok: false, error: { code: 'unknownMethod', message: 'nope' } } })
    dispatch({ type: MSG_RPC_RESULT, payload: { id: sent[0]!.id, ok: true, result: { text: 'hi' } } })

    await expect(a).resolves.toEqual({ text: 'hi' })
    const err = await b.catch((e: unknown) => e)
    expect(err).toBeInstanceOf(RpcError)
    expect((err as RpcError).code).toBe('unknownMethod')
  })

  it('rejects with notHosted outside WebView2', async () => {
    const err = await call('tasks.list').catch((e: unknown) => e)
    expect((err as RpcError).code).toBe('notHosted')
  })
})

describe('host store', () => {
  it('keeps the pushed status and a capped event stream', () => {
    setActivePinia(createPinia())
    const host = useHostStore()
    dispatch({ type: MSG_STATUS, payload: { gameRunning: true, lock: null, watcher: 'Free', watcherHere: false, busy: null } })
    expect(host.status?.gameRunning).toBe(true)
    for (let i = 0; i < MAX_EVENTS + 5; i++) dispatch({ type: MSG_EVENT, payload: { code: 'X', text: String(i), time: '10:00:00' } })
    expect(host.events).toHaveLength(MAX_EVENTS)
    expect(host.events[0]!.text).toBe('5')
  })
})
