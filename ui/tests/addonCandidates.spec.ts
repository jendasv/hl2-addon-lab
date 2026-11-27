import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { defineComponent, h, ref } from 'vue'
import AddonCandidatesDialog from '../src/components/AddonCandidatesDialog.vue'
import { createAppI18n } from '../src/i18n'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'
import { useTasksStore, type AddonCandidate, type LayerDetail } from '../src/stores/tasks'

afterEach(() => {
  setTestHook(null)
  document.body.innerHTML = ''
})

const candidate = (id: string, more: Partial<AddonCandidate> = {}): AddonCandidate => ({
  id, title: `addon_${id}`, url: `kand_${id}.png`, w: 2048, h: 2048, hl2W: 512, curW: 512, corr: 0.93, verdict: 'LEPSI', verdictLabel: 'better',
  fromReserve: false, complete: true, missing: [], deployed: false, folder: null, ...more,
})

const detail = {
  folder: 'wood_woodfloor007a',
  summary: { material: 'wood/woodfloor007a', stem: 'woodfloor007a', role: 'povrch', map: null, state: { kind: 'Deployed', text: '', label: '' }, image: null, thumb: null, modified: '' },
  blendOf: null, setpos: null, options: [], images: { hl2: 'hl2.png', new: 'novy.png' }, prompt: null, layerText: null, surfaces: [],
  nextImage: 'woodfloor007a_01.png', saveAs: '', log: null,
  installed: [{ kind: 'addon', name: 'hd_ab_rezerva_lepsi', url: null, state: 'deployed', date: null }],
} as LayerDetail

function mountDialog(items: AddonCandidate[], sent: { method: string; params?: Record<string, unknown> }[]) {
  setTestHook((r) => {
    sent.push(r)
    const result =
      r.method === 'addons.candidates' ? items
        : r.method === 'addons.preview2k' ? { url: `kand_${String(r.params?.id)}_2k.png`, current: 'nasazeno_2k.png' }
          : r.method === 'addons.install' ? { status: 'Deployed', summary: 'lisi se 0', preview: null }
            : r.method === 'tasks.list' ? []
              : r.method === 'task.detail' ? detail
                : null
    queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
  })
  const pinia = createPinia()
  setActivePinia(pinia)
  const tasks = useTasksStore()
  tasks.selected = { folder: detail.folder, material: detail.summary.material }
  tasks.detail = detail
  const Host = defineComponent(() => {
    const show = ref(false)
    return () => [h('button', { id: 'open', onClick: () => (show.value = true) }), h(AddonCandidatesDialog, { show: show.value, 'onUpdate:show': (v: boolean) => (show.value = v) })]
  })
  return mount(Host, { attachTo: document.body, global: { plugins: [pinia, createAppI18n()] } })
}

const tiles = () => [...document.querySelectorAll('[data-test="addon-candidate"]')] as HTMLElement[]

describe('install from addon dialog', () => {
  it('loads the candidates as tiles: size, match, verdict, Deployed instead of Install, incomplete disabled', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    const w = mountDialog([
      candidate('111', { deployed: true, folder: 'hd_ab_rezerva_lepsi' }),
      candidate('222', { verdict: 'JINY OBSAH', verdictLabel: 'different content', corr: 0.31, fromReserve: true }),
      candidate('333', { complete: false, missing: ['materials/wood/x_normal.vtf'] }),
    ], sent)
    await w.get('#open').trigger('click')
    await flushPromises()

    expect(sent[0]).toMatchObject({ method: 'addons.candidates', params: { folder: 'wood_woodfloor007a', material: 'wood/woodfloor007a' } })
    expect(tiles()).toHaveLength(3)
    expect(tiles()[0]!.querySelector('.name')!.textContent!.trim()).toBe('addon_111 (111)')
    expect(tiles()[0]!.querySelector('[data-test="candidate-size"]')!.textContent!.trim()).toBe('2048 × 2048')
    expect(tiles()[0]!.querySelector('[data-test="candidate-corr"]')!.textContent!.trim()).toBe('match 0.93')
    expect(tiles()[0]!.querySelector('[data-test="candidate-deployed"]')).not.toBeNull()
    expect(tiles()[0]!.querySelector('[data-test="candidate-install"]')).toBeNull()
    expect(tiles()[1]!.querySelector('[data-test="candidate-verdict"]')!.textContent).toContain('different content · reserve')
    expect((tiles()[1]!.querySelector('[data-test="candidate-install"]') as HTMLButtonElement).disabled).toBe(false)
    expect(tiles()[2]!.querySelector('[data-test="candidate-incomplete"]')).not.toBeNull()
    expect((tiles()[2]!.querySelector('[data-test="candidate-install"]') as HTMLButtonElement).disabled).toBe(true)
    w.unmount()
  })

  it('compares a candidate at 2048 px with the texture deployed now (2k from the host) and the HL2 original', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    const w = mountDialog([candidate('222')], sent)
    await w.get('#open').trigger('click')
    await flushPromises()
    ;(tiles()[0]!.querySelector('[data-test="candidate-compare"]') as HTMLElement).click()
    await flushPromises()

    expect(sent.find((r) => r.method === 'addons.preview2k')).toMatchObject({ params: { id: '222' } })
    const dialog = document.querySelector('[data-test="compare-dialog"]')!
    expect(dialog.textContent).toContain('Compare – addon 222 – 2048 px')
    const imgs = [...dialog.querySelectorAll('[data-test="compare-dialog-slider"] img')].map((i) => i.getAttribute('src'))
    // left = the candidate (top layer), right = the deployed look (something else than the original is in the game)
    expect(imgs).toEqual(['nasazeno_2k.png', 'kand_222_2k.png'])
    // the select offers the candidate, the HL2 original and the texture deployed now
    expect(dialog.textContent).toContain('Addon 222')
    w.unmount()
  })

  it('installs through the host and reloads the candidates', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    const w = mountDialog([candidate('222')], sent)
    await w.get('#open').trigger('click')
    await flushPromises()

    const r = await useTasksStore().installAddon('222')
    await flushPromises()
    expect(r.status).toBe('Deployed')
    expect(sent.find((x) => x.method === 'addons.install')).toMatchObject({ params: { folder: 'wood_woodfloor007a', material: 'wood/woodfloor007a', id: '222' } })
    expect(sent.map((x) => x.method)).toContain('task.detail')
    w.unmount()
  })

  it('shows an empty state when no addon has the material', async () => {
    const w = mountDialog([], [])
    await w.get('#open').trigger('click')
    await flushPromises()
    expect(document.querySelector('[data-test="addons-none"]')).not.toBeNull()
    w.unmount()
  })
})
