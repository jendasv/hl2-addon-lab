import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick } from 'vue'
import LayerDetail from '../src/components/LayerDetail.vue'
import { createAppI18n } from '../src/i18n'
import { useTasksStore, type LayerDetail as Detail } from '../src/stores/tasks'

const detail: Detail = {
  folder: 'wood_woodfloor007a',
  summary: {
    material: 'wood/woodfloor007a',
    stem: 'woodfloor007a',
    role: 'povrch',
    map: 'd1_town_01',
    state: { kind: 'SourceReady', text: 'zdroj hotov, ceka na nasazeni', label: 'source ready, waiting for deploy' },
    image: 'woodfloor007a_02.png',
    thumb: null,
    modified: '',
  },
  blendOf: null,
  setpos: null,
  options: [],
  images: {},
  prompt: null,
  reserve: null,
  layerText: null,
  surfaces: ['woodfloor007a_01.png', 'woodfloor007a_02.png'].map((name) => ({ name, url: name, ready: false, modified: '' })),
  nextImage: 'woodfloor007a_03.png',
  saveAs: 'C:\\addonlab\\surfaces\\woodfloor007a_03.png',
  log: null,
}

afterEach(() => setTestHook(null))

describe('layer detail', () => {
  it('marks only the clicked image as running and the task image as current', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const tasks = useTasksStore()
    tasks.selected = { folder: detail.folder, material: detail.summary.material }
    tasks.detail = detail
    const w = mount(LayerDetail, { global: { plugins: [pinia, createAppI18n()] } })

    const cards = () => w.findAll('.surface')
    // _02 is processed and waiting (SourceReady): Install only deploys, _01 would be processed first
    expect(cards()[1]!.get('[data-test="install"]').text()).toBe('Deploy (already processed)')
    expect(cards()[0]!.get('[data-test="install"]').text()).toBe('Install')
    expect(cards()[1]!.find('[data-test="image-current"]').exists()).toBe(true)
    expect(cards()[0]!.find('[data-test="image-current"]').exists()).toBe(false)

    tasks.running = { folder: detail.folder, material: detail.summary.material, image: 'woodfloor007a_02.png', processOnly: true }
    await nextTick()
    expect(cards().map((c) => c.find('[data-test="image-running"]').exists())).toEqual([false, true])
    // only the clicked button spins, everything else is disabled
    expect(cards()[1]!.find('[data-test="process-only"]').classes()).toContain('n-button--loading')
    expect(cards()[1]!.find('[data-test="install"]').classes()).not.toContain('n-button--loading')
    expect(cards()[0]!.find('[data-test="process-only"]').classes()).not.toContain('n-button--loading')
    expect(cards()[0]!.find('[data-test="install"]').attributes('disabled')).toBeDefined()
  })

  it('removes an image through the host (moved to removed) and reloads the detail', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const tasks = useTasksStore()
    tasks.selected = { folder: detail.folder, material: detail.summary.material }
    tasks.detail = detail
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    setTestHook((r) => {
      sent.push(r)
      const result = r.method === 'image.remove' ? { removed: r.params?.image, backup: 'C:/addonlab/removed/x.png' } : detail
      queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
    })
    const w = mount(LayerDetail, { global: { plugins: [pinia, createAppI18n()] } })
    expect(w.findAll('[data-test="remove-image"]')).toHaveLength(2)

    const backup = await tasks.removeImage('woodfloor007a_01.png')
    await flushPromises()
    expect(backup).toBe('C:/addonlab/removed/x.png')
    expect(sent.find((r) => r.method === 'image.remove')).toMatchObject({ method: 'image.remove', params: { folder: detail.folder, material: detail.summary.material, image: 'woodfloor007a_01.png' } })
    expect(sent.at(-1)!.method).toBe('task.detail')
  })
})
