import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick } from 'vue'
import LayerDetail from '../src/components/LayerDetail.vue'
import { createAppI18n } from '../src/i18n'
import { MSG_IMAGE_EDIT_REGION, useTasksStore, type LayerDetail as Detail } from '../src/stores/tasks'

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

  it('installed surfaces: images, Poly Haven and an addon with their state, reinstall only for the archive', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const tasks = useTasksStore()
    const d: Detail = {
      ...detail,
      summary: { ...detail.summary, state: { kind: 'Deployed', text: 'NASAZENO', label: 'deployed' } },
      installed: [
        { kind: 'polyhaven', name: 'planks', url: 'novy.png', state: 'deployed', date: '2026-11-13 21:27', rotate: true, env: 'uvnitr', tint: 0.03 },
        { kind: 'image', name: 'woodfloor007a_02.png', url: 'b.png', state: 'archive', date: null },
        { kind: 'addon', name: 'hd_ab_rezerva_lepsi', url: null, state: 'archive', date: null, available: true },
        { kind: 'polyhaven', name: 'old_wood', url: 'thumb.png', state: 'archive', date: null, rotate: false, env: 'venku', tint: null },
        { kind: 'image', name: 'woodfloor007a_01.png', url: 'a.png', state: 'notDeployed', date: null },
      ],
    }
    tasks.selected = { folder: d.folder, material: d.summary.material }
    tasks.detail = d
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    setTestHook((r) => {
      sent.push(r)
      const result = r.method === 'task.detail' ? d : r.method === 'tasks.list' ? [] : { status: 'Deployed', summary: 'lisi se 0', preview: null }
      queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
    })
    const w = mount(LayerDetail, { global: { plugins: [pinia, createAppI18n()] } })

    expect(w.get('[data-test="installed-card"]').text()).toContain('Installed surfaces')
    // the old reserve text is gone; the card offers "Install from addon" (count from the host when known)
    expect(w.get('[data-test="open-addons"]').text()).toBe('Install from addon')
    expect(w.text()).not.toContain('Candidates from the addon reserve')
    tasks.detail = { ...d, addonCandidates: 3 }
    await nextTick()
    expect(w.get('[data-test="open-addons"]').text()).toBe('Install from addon (3)')
    tasks.detail = d
    await nextTick()
    const cards = w.findAll('.surface')
    expect(cards.map((c) => c.get('.name').text())).toEqual(['planks', 'woodfloor007a_02.png', 'hd_ab_rezerva_lepsi', 'old_wood', 'woodfloor007a_01.png'])
    expect(cards.map((c) => c.find('[data-test="installed-state"]').text())).toEqual(['Deployed', 'Archive', 'Archive', 'Archive', 'Not deployed'])
    expect(cards[0]!.get('[data-test="installed-kind"]').text()).toBe('Poly Haven')
    expect(cards[2]!.get('[data-test="installed-kind"]').text()).toBe('Addon')
    // images keep install / process only and the delete cross; Poly Haven and addons have no cross
    expect(cards[1]!.find('[data-test="install"]').exists()).toBe(true)
    expect(cards[0]!.find('[data-test="remove-image"]').exists()).toBe(false)
    expect(cards[0]!.find('[data-test="reinstall"]').exists()).toBe(false)
    expect(cards[0]!.find('[data-test="installed-ph-open"]').exists()).toBe(true)
    expect(cards[2]!.find('[data-test="reinstall"]').exists()).toBe(true)
    expect(cards[3]!.find('[data-test="reinstall"]').exists()).toBe(true)
    expect(w.find('[data-test="hl2-original"]').exists()).toBe(false)

    await tasks.reinstall(d.installed![3]!)
    await tasks.reinstall(d.installed![2]!)
    await flushPromises()
    expect(sent.find((r) => r.method === 'polyhaven.apply')).toMatchObject({
      params: { folder: d.folder, material: d.summary.material, asset: 'old_wood', rotate: false, env: 'venku' },
    })
    expect(sent.find((r) => r.method === 'polyhaven.apply')!.params).not.toHaveProperty('tint')
    expect(sent.find((r) => r.method === 'installed.reinstallAddon')).toMatchObject({
      params: { folder: d.folder, material: d.summary.material, addon: 'hd_ab_rezerva_lepsi' },
    })
  })

  it('2:1 layer: note first in the prompt, the pasted source has only the region editor, crops install as before', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const tasks = useTasksStore()
    const wall: Detail = {
      ...detail,
      prompt: 'PROMPT\r\n\r\nbrick wall\r\n',
      ratio: '2:1',
      generatorNote: 'Obrázek ve formátu 1:1.',
      sources: [{ name: 'woodfloor007a_zdroj_01.png', url: 'src.png', ready: false, modified: '' }],
    }
    tasks.selected = { folder: wall.folder, material: wall.summary.material }
    tasks.detail = wall
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    setTestHook((r) => {
      sent.push(r)
      const result = r.method === 'image.rows' ? { width: 1024, height: 1024, rows: Array.from({ length: 1024 }, () => 150) } : wall
      queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
    })
    const w = mount(LayerDetail, { attachTo: document.body, global: { plugins: [pinia, createAppI18n()] } })

    expect(w.get('pre.text').text()).toBe('Obrázek ve formátu 1:1.\n\nbrick wall')
    expect(w.find('[data-test="generator-note"]').exists()).toBe(true)
    expect(w.find('[data-test="scale-note"]').exists()).toBe(true)
    expect(w.find('[data-test="region-paste-hint"]').exists()).toBe(true)
    const source = w.get('[data-test="source-image"]')
    expect(source.find('[data-test="edit-region"]').exists()).toBe(true)
    expect(source.find('[data-test="install"]').exists()).toBe(false)
    expect(source.find('[data-test="process-only"]').exists()).toBe(false)
    expect(w.findAll('[data-test="install"]')).toHaveLength(2)

    // right click → More tools on the host opens the editor too
    dispatch({ type: MSG_IMAGE_EDIT_REGION, payload: { name: 'woodfloor007a_zdroj_01.png' } })
    await flushPromises()
    expect(sent.find((r) => r.method === 'image.rows')).toMatchObject({ params: { image: 'woodfloor007a_zdroj_01.png' } })
    expect(document.querySelector('[data-test="region-editor"]')).not.toBeNull()
    w.unmount()
    document.body.innerHTML = ''
  })
})
