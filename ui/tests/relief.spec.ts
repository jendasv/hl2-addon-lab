import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { defineComponent, h, ref } from 'vue'
import DeployedMaterialDialog from '../src/components/DeployedMaterialDialog.vue'
import { changedMaps, defaultSelection, estimate, maskCover, minutes, referenceTint, type ReliefInfo, type ReliefMap } from '../src/components/relief'
import { stepKey, stepMap } from '../src/components/stepProgress'
import { createAppI18n } from '../src/i18n'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'
import { useTasksStore } from '../src/stores/tasks'

afterEach(() => {
  setTestHook(null)
  document.body.innerHTML = ''
})

const map = (name: string, o: Partial<ReliefMap> = {}): ReliefMap => ({
  map: name, faces: 10, native: false, selected: false, built: false, sample: false, ...o,
})

/** Half of the surface at smoothness 0.20, half at 0.26. */
const hist = Array.from({ length: 101 }, (_, i) => (i === 20 || i === 26 ? 0.5 : 0))

const info = (maps: ReliefMap[], o: Partial<ReliefInfo> = {}): ReliefInfo => ({
  material: 'brick/brickwall017a', supported: true, reason: null, asset: 'brick_wall_006', env: 'venku', tint: 0.15,
  glossLow: 0.3, glossHigh: 0.9, glossExplicit: false,
  mask: {
    cover: 0, mean: 0, dead: true, smoothLow: 0.18, smoothHigh: 0.24, suggestedLow: 0.15, suggestedHigh: 0.25,
    subtleLow: 0.22, subtleHigh: 0.28, subtleTint: 0.1, histogram: hist,
  },
  variant: 'brick/brickwall017p', sampleMap: 'd2_coast_07', maps, secondsPerMap: 180, normalStrength: 1, envLocal: true, ...o,
})

describe('relief logic', () => {
  it('preselects the sample map for a material without relief, else the configured maps', () => {
    expect(defaultSelection(info([map('d1_town_01'), map('d2_coast_07', { sample: true })]))).toEqual(['d2_coast_07'])
    expect(defaultSelection(info([map('d1_town_01', { selected: true }), map('d2_coast_07', { sample: true })]))).toEqual(['d1_town_01'])
    expect(defaultSelection(info([map('d2_coast_07', { sample: true, native: true })]))).toEqual([])
  })

  it('estimates vrad only for checked maps that are not built yet', () => {
    const i = info([map('a', { built: true, selected: true }), map('b'), map('c'), map('d', { native: true })])
    expect(estimate(i, ['a', 'b', 'c', 'd'])).toEqual({ maps: 2, seconds: 360 })
    expect(minutes(360)).toBe(6)
    expect(minutes(0)).toBe(0)
    expect(changedMaps(i, ['b'])).toEqual(['a', 'b'])
  })

  it('computes the live mask cover of a range from the smoothness histogram', () => {
    expect(maskCover(hist, 0.1, 0.35).cover).toBeCloseTo(1)
    const c = maskCover(hist, 0.22, 0.28)
    expect(c.cover).toBeCloseTo(0.5)
    expect(c.mean).toBeCloseTo(0.5 * (4 / 6))
    expect(maskCover(hist, 0.3, 0.9).cover).toBe(0)
  })

  it('reference gloss gives a mean reflection of 0.03 for the mask of the range', () => {
    // mask 0.22–0.28 on this histogram: mean 1/3 → 0.03 / 0.333 = 0.09
    expect(referenceTint(hist, 0.22, 0.28)).toBe(0.09)
    expect(referenceTint(hist, 0.3, 0.9)).toBe(0.6)
    expect(referenceTint([], 0.2, 0.3)).toBeNull()
  })

  it('names the relief pipeline steps with their maps', () => {
    expect(stepKey('bsp_bump.py', ['--map=d2_coast_07'])).toBe('bsp_bump')
    expect(stepKey('bsp_rename.py', ['--map=a,b'])).toBe('bsp_rename')
    expect(stepMap(['--map=a,b'])).toBe('a, b')
    expect(stepMap([])).toBe('')
  })
})

function mountDialog(i: ReliefInfo, sent: { method: string; params?: Record<string, unknown> }[]) {
  setTestHook((r) => {
    sent.push(r)
    const result = r.method === 'relief.info' ? i : r.method === 'relief.apply' ? { status: 'Deployed', summary: 'lisi se 0', preview: null } : r.method === 'tasks.list' ? [] : null
    queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
  })
  const pinia = createPinia()
  setActivePinia(pinia)
  useTasksStore().selected = { folder: 'brick_brickwall017a', material: 'brick/brickwall017a' }
  const Host = defineComponent(() => {
    const show = ref(false)
    return () => [h('button', { id: 'open', onClick: () => (show.value = true) }), h(DeployedMaterialDialog, { show: show.value, 'onUpdate:show': (v: boolean) => (show.value = v) })]
  })
  return mount(Host, { attachTo: document.body, global: { plugins: [pinia, createAppI18n()] } })
}

describe('deployed material dialog', () => {
  it('lists the maps, checks the sample map, warns about an empty gloss mask and applies the selection', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    const w = mountDialog(info([map('d1_town_01'), map('d2_coast_07', { sample: true }), map('d3_c17_01', { native: true })]), sent)
    await w.get('#open').trigger('click')
    await flushPromises()
    expect(sent[0]).toMatchObject({ method: 'relief.info', params: { material: 'brick/brickwall017a' } })
    expect(document.querySelectorAll('[data-test="dm-map"]')).toHaveLength(3)
    expect(document.querySelector('[data-test="dm-mask-dead"]')).not.toBeNull()
    expect(document.querySelector('[data-test="dm-estimate"]')!.textContent).toMatch(/1/)

    ;(document.querySelector('[data-map="d1_town_01"]') as HTMLElement).click()
    await flushPromises()
    ;(document.querySelector('[data-test="dm-apply"]') as HTMLButtonElement).click()
    await flushPromises()
    const apply = sent.find((r) => r.method === 'relief.apply')!
    expect(apply.params).toMatchObject({ material: 'brick/brickwall017a', tint: 0.15, env: 'venku', normalStrength: 1 })
    expect([...(apply.params!.maps as string[])].sort()).toEqual(['d1_town_01', 'd2_coast_07'])
    expect(apply.params).not.toHaveProperty('glossLow')
    expect(apply.params).not.toHaveProperty('envLocal')
    expect(document.body.textContent).toContain('lisi se 0')
    w.unmount()
  })

  it('sends the suggested gloss mask range once the user takes it', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    const w = mountDialog(info([map('d2_coast_07', { sample: true })]), sent)
    await w.get('#open').trigger('click')
    await flushPromises()
    ;(document.querySelector('[data-test="dm-mask-suggested"]') as HTMLButtonElement).click()
    await flushPromises()
    ;(document.querySelector('[data-test="dm-apply"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(sent.find((r) => r.method === 'relief.apply')!.params).toMatchObject({ glossLow: 0.15, glossHigh: 0.25, maps: ['d2_coast_07'] })
    w.unmount()
  })

  it('By reference sets the gloss for 0.03 and the fixed reflection map', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    const w = mountDialog(info([map('d2_coast_07', { sample: true })], { glossLow: 0.22, glossHigh: 0.28 }), sent)
    await w.get('#open').trigger('click')
    await flushPromises()
    ;(document.querySelector('[data-test="dm-reference"]') as HTMLButtonElement).click()
    await flushPromises()
    ;(document.querySelector('[data-test="dm-apply"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(sent.find((r) => r.method === 'relief.apply')!.params).toMatchObject({ tint: 0.09, envLocal: false })
    w.unmount()
  })

  it('fine shine preset sets the narrow range and low gloss, the live line follows it', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    const w = mountDialog(info([map('d2_coast_07', { sample: true })]), sent)
    await w.get('#open').trigger('click')
    await flushPromises()
    expect(document.querySelector('[data-test="dm-live"]')!.textContent).toMatch(/ 0 %/)
    expect(document.querySelector('[data-test="dm-help"]')).not.toBeNull()
    ;(document.querySelector('[data-test="dm-subtle"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(document.querySelector('[data-test="dm-live"]')!.textContent).toMatch(/50/)
    ;(document.querySelector('[data-test="dm-apply"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(sent.find((r) => r.method === 'relief.apply')!.params).toMatchObject({ tint: 0.1, glossLow: 0.22, glossHigh: 0.28 })
    w.unmount()
  })

  it('Stop sends relief.cancel while the apply runs and shows the undone result', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    let finishApply: (() => void) | null = null
    const i = info([map('d2_coast_07', { sample: true })])
    setTestHook((r) => {
      sent.push(r)
      const reply = (result: unknown) => queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
      if (r.method === 'relief.apply') finishApply = () => reply({ status: 'Cancelled', summary: 'vraceno do stavu pred Pouzit', preview: null })
      else if (r.method === 'relief.cancel') reply({ state: 'cancelling' })
      else reply(r.method === 'relief.info' ? i : r.method === 'tasks.list' ? [] : null)
    })
    const pinia = createPinia()
    setActivePinia(pinia)
    useTasksStore().selected = { folder: 'brick_brickwall017a', material: 'brick/brickwall017a' }
    const Host = defineComponent(() => {
      const show = ref(false)
      return () => [h('button', { id: 'open', onClick: () => (show.value = true) }), h(DeployedMaterialDialog, { show: show.value, 'onUpdate:show': (v: boolean) => (show.value = v) })]
    })
    const w = mount(Host, { attachTo: document.body, global: { plugins: [pinia, createAppI18n()] } })
    await w.get('#open').trigger('click')
    await flushPromises()
    expect(document.querySelector('[data-test="dm-cancel"]')).toBeNull()
    ;(document.querySelector('[data-test="dm-apply"]') as HTMLButtonElement).click()
    await flushPromises()
    ;(document.querySelector('[data-test="dm-cancel"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(sent.some((r) => r.method === 'relief.cancel')).toBe(true)
    expect(document.querySelector('[data-test="dm-cancel-state"]')).not.toBeNull()
    finishApply!()
    await flushPromises()
    expect(document.querySelector('[data-test="dm-cancel"]')).toBeNull()
    expect(document.body.textContent).toContain('vraceno do stavu pred Pouzit')
    w.unmount()
  })
})
