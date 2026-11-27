import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { defineComponent, h, ref } from 'vue'
import PolyHavenDialog from '../src/components/PolyHavenDialog.vue'
import { phTileSize, sortAssets, type PhSearch } from '../src/components/polyHaven'
import { createAppI18n } from '../src/i18n'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'
import { useTasksStore } from '../src/stores/tasks'
import { useFlashStore } from '../src/stores/flash'

afterEach(() => {
  setTestHook(null)
  document.body.innerHTML = ''
})

const asset = (id: string, sizeM: number) => ({ id, name: id, sizeM, thumb: `${id}.webp`, diffuse: `${id}.png`, page: '', tags: [] })

function mountDialog(search: PhSearch, sent: { method: string; params?: Record<string, unknown> }[]) {
  setTestHook((r) => {
    sent.push(r)
    const result = r.method === 'polyhaven.search' ? search : r.method === 'polyhaven.apply' ? { status: 'Deployed', summary: 'lisi se 0', preview: null } : r.method === 'tasks.list' ? [] : null
    queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
  })
  const pinia = createPinia()
  setActivePinia(pinia)
  useTasksStore().selected = { folder: 'wood_woodfloor007a', material: 'wood/woodfloor007a' }
  const Host = defineComponent(() => {
    const show = ref(false)
    return () => [h('button', { id: 'open', onClick: () => (show.value = true) }), h(PolyHavenDialog, { show: show.value, 'onUpdate:show': (v: boolean) => (show.value = v) })]
  })
  return mount(Host, { attachTo: document.body, global: { plugins: [pinia, createAppI18n()] } })
}

const base: PhSearch = {
  supported: true, family: 'wood', floor: true, profile: 'wood_floor', tileM: 3.25, tileEstimated: false,
  conflicts: ['hd_aa_vlastni_povrchy'], current: null, catalog: true, previous: null,
  gloss: { current: null, default: 0, profile: 0.2, original: false },
  assets: [asset('weathered_planks', 2), asset('old_planks_02', 2)],
}

describe('poly haven dialog', () => {
  it('scales the preview so both boxes show 3x3 game tiles', () => {
    expect(phTileSize(300, 3.25, 3.25)).toBe(100)
    expect(phTileSize(300, 3.25, 1.625)).toBe(50)
  })

  it('loads candidates for the layer, preselects the first and applies with the options', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    const w = mountDialog(base, sent)
    await w.get('#open').trigger('click')
    await flushPromises()
    expect(sent[0]).toMatchObject({ method: 'polyhaven.search', params: { folder: 'wood_woodfloor007a', material: 'wood/woodfloor007a' } })
    expect(document.querySelectorAll('[data-test="ph-candidate"]')).toHaveLength(2)
    expect(document.querySelector('[data-test="ph-conflicts"]')!.textContent).toContain('hd_aa_vlastni_povrchy')

    ;(document.querySelectorAll('[data-test="ph-candidate"]')[1] as HTMLElement).click()
    ;(document.querySelector('[data-test="ph-rotate"]') as HTMLElement).click()
    await flushPromises()
    ;(document.querySelector('[data-test="ph-apply"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(sent.find((r) => r.method === 'polyhaven.apply')).toMatchObject({
      params: { material: 'wood/woodfloor007a', asset: 'old_planks_02', rotate: true, env: 'uvnitr' },
    })
    // results go to the global flash message
    expect(useFlashStore().current?.text).toContain('lisi se 0')
    w.unmount()
  })

  it('offers Revert previous only after a Poly Haven apply', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    let w = mountDialog(base, sent)
    await w.get('#open').trigger('click')
    await flushPromises()
    expect(document.querySelector('[data-test="ph-revert"]')).toBeNull()
    w.unmount()
    document.body.innerHTML = ''

    w = mountDialog({ ...base, current: 'weathered_planks', previous: 'hd_aa_vlastni_povrchy' }, sent)
    await w.get('#open').trigger('click')
    await flushPromises()
    expect(document.querySelector('[data-test="ph-revert"]')).not.toBeNull()
    w.unmount()
  })

  it('starts the gloss matte for a matte original and offers a gloss-only change for the deployed material', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    let w = mountDialog(base, sent)
    await w.get('#open').trigger('click')
    await flushPromises()
    expect(document.querySelector('[data-test="ph-gloss-value"]')?.textContent?.trim()).toBe('matte')
    expect(document.querySelector('[data-test="ph-gloss-apply"]')).toBeNull()
    ;(document.querySelector('[data-test="ph-apply"]') as HTMLElement).click()
    await flushPromises()
    expect(sent.find((m) => m.method === 'polyhaven.apply')?.params?.tint).toBe(0)
    w.unmount()
    document.body.innerHTML = ''

    const deployed = { ...base, current: base.assets[0]!.id, gloss: { current: 0.2, default: 0, profile: 0.2, original: false } }
    w = mountDialog(deployed, sent)
    await w.get('#open').trigger('click')
    await flushPromises()
    expect(document.querySelector('[data-test="ph-gloss-value"]')?.textContent?.trim()).toBe('0.20')
    expect(document.querySelector('[data-test="ph-gloss-apply"]')).toBeNull()
    w.unmount()
  })

  it('does not allow Use for an unsupported layer', async () => {
    const w = mountDialog({ ...base, supported: false, conflicts: [] }, [])
    await w.get('#open').trigger('click')
    await flushPromises()
    expect(document.querySelector('[data-test="ph-unsupported"]')).not.toBeNull()
    expect((document.querySelector('[data-test="ph-apply"]') as HTMLButtonElement).disabled).toBe(true)
    w.unmount()
  })
})

describe('Poly Haven result order', () => {
  it('sorts by the largest real size first, or keeps the search order', () => {
    const list = [asset('small', 1), asset('big', 4), asset('mid', 2), asset('big2', 4)]
    expect(sortAssets(list, 'size').map((a) => a.id)).toEqual(['big', 'big2', 'mid', 'small'])
    expect(sortAssets(list, 'match').map((a) => a.id)).toEqual(['small', 'big', 'mid', 'big2'])
    expect(list[0]!.id).toBe('small')
  })
})
