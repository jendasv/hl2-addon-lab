import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick } from 'vue'
import ComparePanel from '../src/components/ComparePanel.vue'
import { compareSources, defaultPair } from '../src/components/compare'
import { createAppI18n } from '../src/i18n'
import { useTasksStore, type LayerDetail } from '../src/stores/tasks'

function detail(images: LayerDetail['images'], versions: string[]): LayerDetail {
  return {
    folder: 'f',
    summary: { material: 'm/x', stem: 'x', role: null, map: null, state: { kind: 'Deployed', text: '', label: '' }, image: null, thumb: null, modified: '' },
    blendOf: null,
    setpos: null,
    options: [],
    images,
    prompt: null,
    layerText: null,
    surfaces: versions.map((name) => ({ name, url: `https://surfaces.addonlab.local/${name}`, ready: false, modified: '' })),
    nextImage: 'x_03.png',
    saveAs: '',
    log: null,
  }
}

afterEach(() => {
  document.body.innerHTML = ''
})

describe('compare', () => {
  it('lists previews then versions; default pair is hl2 vs new, else the first two', () => {
    const s = compareSources(detail({ hl2: 'h', new: 'n', screen: 's' }, ['x_01.png', 'x_02.png']))
    expect(s.map((x) => x.key)).toEqual(['hl2', 'new', 'v:x_01.png', 'v:x_02.png'])
    expect(defaultPair(s)).toEqual(['hl2', 'new'])
    expect(defaultPair(compareSources(detail({}, ['x_01.png', 'x_02.png'])))).toEqual(['v:x_01.png', 'v:x_02.png'])
    expect(compareSources(null)).toEqual([])
  })

  it('slider clips the left image, tile repeats it 3×3', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const tasks = useTasksStore()
    tasks.detail = detail({ hl2: 'https://tasks.addonlab.local/f/hl2_x.png', new: 'https://tasks.addonlab.local/f/novy_x.png' }, [])
    const w = mount(ComparePanel, { global: { plugins: [pinia, createAppI18n()] } })
    await nextTick()
    const imgs = w.get('[data-test="compare-slider"]').findAll('img')
    expect(imgs.map((i) => i.attributes('src'))).toEqual(['https://tasks.addonlab.local/f/novy_x.png', 'https://tasks.addonlab.local/f/hl2_x.png'])
    expect(imgs[1]!.attributes('style')).toContain('50%')

    await w.findAll('input[type="radio"]')[2]!.setValue(true)
    expect(w.get('[data-test="compare-tile"]').attributes('style')).toContain('hl2_x.png')
  })

  it('Enlarge (2k) opens the dialog with the choice of the card at 2048 px; Fit shrinks it', async () => {
    const pinia = createPinia()
    setActivePinia(pinia)
    const tasks = useTasksStore()
    tasks.detail = detail({ hl2: 'https://tasks.addonlab.local/f/hl2_x.png', new: 'https://tasks.addonlab.local/f/novy_x.png' }, [])
    const w = mount(ComparePanel, { attachTo: document.body, global: { plugins: [pinia, createAppI18n()] } })
    await nextTick()
    expect(document.querySelector('[data-test="compare-dialog"]')).toBeNull()
    await w.get('[data-test="compare-2k"]').trigger('click')
    await flushPromises()

    const stage = () => document.querySelector('[data-test="compare-dialog-slider"]') as HTMLElement
    expect([...stage().querySelectorAll('img')].map((i) => i.getAttribute('src'))).toEqual([
      'https://tasks.addonlab.local/f/novy_x.png',
      'https://tasks.addonlab.local/f/hl2_x.png',
    ])
    expect(stage().style.width).toBe('2048px')
    ;(document.querySelector('[data-test="compare-size-fit"] input') as HTMLInputElement).click()
    await flushPromises()
    expect(stage().style.width).not.toBe('2048px')
    w.unmount()
  })
})
