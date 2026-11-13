import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'
import { createAppI18n } from '../src/i18n'
import { BAR_HEIGHT, MSG_CONSOLE_EXIT, MSG_CONSOLE_OUTPUT } from '../src/components/agentConsole'

// xterm needs a canvas; the panel's wiring is what is tested here
const written: string[] = []
let typed: ((data: string) => void) | null = null
vi.mock('@xterm/xterm', () => ({
  Terminal: class {
    cols = 100
    rows = 20
    options: Record<string, unknown> = {}
    loadAddon() {}
    open() {}
    focus() {}
    clear() {}
    dispose() {}
    write(s: string) {
      written.push(s)
    }
    writeln(s: string) {
      written.push(s + '\n')
    }
    onData(cb: (d: string) => void) {
      typed = cb
    }
    onResize() {}
  },
}))
vi.mock('@xterm/addon-fit', () => ({ FitAddon: class { fit() {} } }))
vi.mock('@xterm/xterm/css/xterm.css', () => ({}))
globalThis.ResizeObserver ??= class {
  observe() {}
  disconnect() {}
} as unknown as typeof ResizeObserver

afterEach(() => setTestHook(null))

describe('agent console panel', () => {
  it('starts the agent on first expand, forwards typing, shows output and the exit', async () => {
    const { default: Panel } = await import('../src/components/AgentConsolePanel.vue')
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    setTestHook((r) => {
      sent.push(r)
      queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result: { started: true } } }))
    })
    const pinia = createPinia()
    setActivePinia(pinia)
    const w = mount(Panel, { props: { dark: false, height: 0, 'onUpdate:height': () => {} }, global: { plugins: [pinia, createAppI18n()] } })
    expect(w.emitted('update:height')![0]).toEqual([BAR_HEIGHT])
    expect(sent).toHaveLength(0)

    await w.get('[data-test="console-toggle"]').trigger('click')
    await flushPromises()
    expect(sent[0]).toMatchObject({ method: 'console.start', params: { cols: 100, rows: 20 } })
    expect((w.emitted('update:height')!.at(-1) as number[])[0]).toBeGreaterThan(BAR_HEIGHT)

    typed!('ls\r')
    expect(sent.at(-1)).toMatchObject({ method: 'console.input', params: { data: 'ls\r' } })
    dispatch({ type: MSG_CONSOLE_OUTPUT, payload: { data: 'hello' } })
    expect(written).toContain('hello')

    dispatch({ type: MSG_CONSOLE_EXIT, payload: { code: 0 } })
    expect(written.at(-1)).toContain('code 0')
    const before = sent.length
    typed!('x')
    expect(sent).toHaveLength(before) // no input after the exit
    typed!('\r')
    await flushPromises()
    expect(sent.at(-1)!.method).toBe('console.start') // Enter restarts
  })
})
