import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import PromptRefine from '../src/components/PromptRefine.vue'
import { createAppI18n } from '../src/i18n'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'
import { useTasksStore } from '../src/stores/tasks'

afterEach(() => setTestHook(null))

function mountWith(applied: string | null) {
  setTestHook((r) => {
    const result = r.method === 'prompt.proposal' ? { block: 'PROMPT (navrh)\r\n\r\nskala', note: 'n', applied } : null
    queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
  })
  const pinia = createPinia()
  setActivePinia(pinia)
  useTasksStore().selected = { folder: 'f', material: 'nature/cliffface001a' }
  return mount(PromptRefine, { global: { plugins: [pinia, createAppI18n()] } })
}

describe('prompt refine', () => {
  it('shows a proposal waiting to be applied', async () => {
    const w = mountWith(null)
    await flushPromises()
    expect(w.find('[data-test="apply-proposal"]').exists()).toBe(true)
    expect(w.text()).toContain('skala')
  })

  it('hides an applied proposal – only the Refine button stays', async () => {
    const w = mountWith('2026-11-13 08:29')
    await flushPromises()
    expect(w.find('[data-test="refine"]').exists()).toBe(true)
    expect(w.find('[data-test="apply-proposal"]').exists()).toBe(false)
    expect(w.text()).not.toContain('skala')
  })
})
