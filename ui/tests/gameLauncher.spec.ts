import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick } from 'vue'
import GameLauncher from '../src/components/GameLauncher.vue'
import { createAppI18n } from '../src/i18n'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'
import { useHostStore } from '../src/stores/host'

const games = [
  { id: 'hl2', folder: 'HL2MMod_HL2', path: 'S\\HL2MMod_HL2', available: true, addons: true },
  { id: 'ep1', folder: 'HL2MMod_EP1', path: 'S\\HL2MMod_EP1', available: true, addons: false },
  { id: 'ep2', folder: 'HL2MMod_EP2', path: 'S\\HL2MMod_EP2', available: false, addons: false },
]

afterEach(() => {
  setTestHook(null)
  localStorage.clear()
})

function mountLauncher(sent: { method: string; params?: Record<string, unknown> }[]) {
  setTestHook((r) => {
    sent.push(r)
    const result = r.method === 'game.options' ? games : { launched: r.params?.id }
    queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
  })
  const pinia = createPinia()
  setActivePinia(pinia)
  return mount(GameLauncher, { global: { plugins: [pinia, createAppI18n()] } })
}

describe('game launcher', () => {
  it('shows the remembered choice next to the button and launches it', async () => {
    localStorage.setItem('addonlab.game.selected', 'ep1')
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    const w = mountLauncher(sent)
    await flushPromises()
    expect(w.get('[data-test="game-selected"]').text()).toBe('HL2: MMod – Episode One')

    await w.get('[data-test="game-launch"]').trigger('click')
    await flushPromises()
    expect(sent.at(-1)).toMatchObject({ method: 'game.launch', params: { id: 'ep1' } })
    expect(w.text()).toContain('Starting through Steam…')

    const host = useHostStore()
    host.status = { gameRunning: true, lock: null, watcher: 'None', watcherHere: false, busy: null }
    await nextTick()
    expect(w.text()).toContain('The game is running.')
    host.status = { ...host.status, gameRunning: false }
    await nextTick()
    expect(w.text()).not.toContain('The game is running.')
    expect(w.text()).not.toContain('Starting through Steam…')
  })

  it('defaults to the first available game, marks the addon game and is disabled while the game runs', async () => {
    const w = mountLauncher([])
    await flushPromises()
    expect(w.get('[data-test="game-selected"]').text()).toBe('HL2: MMod – Half-Life 2 (with our addons)')
    useHostStore().status = { gameRunning: true, lock: null, watcher: 'None', watcherHere: false, busy: null }
    await nextTick()
    expect(w.get('[data-test="game-launch"]').attributes('disabled')).toBeDefined()
  })
})
