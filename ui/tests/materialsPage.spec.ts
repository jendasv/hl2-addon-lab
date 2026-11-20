import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import MaterialsPage from '../src/components/MaterialsPage.vue'
import type { MaterialGloss } from '../src/components/relief'
import { createAppI18n } from '../src/i18n'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'

afterEach(() => {
  setTestHook(null)
  document.body.innerHTML = ''
})

const row = (material: string, state: MaterialGloss['state'], strength: number, area: number, folder: string | null = null): MaterialGloss => ({
  material, asset: 'a', profile: 'wood_floor', state, aoMask: false, folder, area, maps: 3,
  deployed: { maskMean: 0.3, tint: strength / 0.3, strength, envmap: 'pbr_surfaces/cube_uvnitr' },
})

describe('Poly Haven materials page', () => {
  it('lists the measured materials, largest area first, filters and opens the window without a task', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    const rows = [row('wood/woodfloor005a', 'Ok', 0.034, 14298, 'wood_woodfloor005a'), row('concrete/concretefloor006a', 'Strong', 0.057, 13002),
      row('plaster/plasterwall021a', 'EmptyMask', 0, 24064)]
    setTestHook((r) => {
      sent.push(r)
      const result = r.method === 'relief.list' ? rows : null
      queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
    })
    const pinia = createPinia()
    setActivePinia(pinia)
    const w = mount(MaterialsPage, { attachTo: document.body, global: { plugins: [pinia, createAppI18n()] } })
    await flushPromises()
    const names = () => [...document.querySelectorAll('[data-test="mats-row"]')].map((e) => e.textContent ?? '')
    expect(names()).toHaveLength(3)
    expect(names()[0]).toContain('plaster/plasterwall021a')
    expect(names()[1]).toContain('wood/woodfloor005a')
    expect(names()[2]).toContain('concrete/concretefloor006a')

    ;(document.querySelector('[data-test="mats-only-off"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(names()).toHaveLength(2)

    ;(document.querySelector('[data-test="mats-row"]') as HTMLElement).click()
    await flushPromises()
    expect(sent.find((r) => r.method === 'relief.info')!.params).toEqual({ material: 'plaster/plasterwall021a' })
    w.unmount()
  })
})
