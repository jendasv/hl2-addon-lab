import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { defineComponent, h, ref } from 'vue'
import RegionEditor from '../src/components/RegionEditor.vue'
import { createAppI18n } from '../src/i18n'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'
import { useTasksStore } from '../src/stores/tasks'
import { useFlashStore } from '../src/stores/flash'

afterEach(() => {
  setTestHook(null)
  document.body.innerHTML = ''
})

const source = { name: 'wall_zdroj_01.png', url: 'src.png', ready: false, modified: '' }

describe('region editor', () => {
  it('starts on the bottom half, presets move the frame, Confirm crops on the host and stays open', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    setTestHook((r) => {
      sent.push(r)
      const result =
        r.method === 'image.rows' ? { width: 1024, height: 1024, rows: Array.from({ length: 1024 }, () => 150) }
        : r.method === 'image.crop' ? { name: 'wall_03.png', path: 'C:/s/wall_03.png', width: 1002, height: 501 }
        : null
      queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result } }))
    })
    const pinia = createPinia()
    setActivePinia(pinia)
    useTasksStore().selected = { folder: 'concrete_wall', material: 'concrete/wall' }
    const show = ref(true)
    const Host = defineComponent(() => () => h(RegionEditor, { show: show.value, image: source, 'onUpdate:show': (v: boolean) => (show.value = v) }))
    mount(Host, { attachTo: document.body, global: { plugins: [pinia, createAppI18n()] } })
    await flushPromises()

    const info = () => document.querySelector('[data-test="region-info"]')!.textContent
    expect(info()).toContain('11,523 – 1002 × 501')
    ;(document.querySelector('[data-test="region-top"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(info()).toContain('11,0 – 1002 × 501')

    ;(document.querySelector('[data-test="region-confirm"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(sent.find((r) => r.method === 'image.crop')).toMatchObject({
      params: { folder: 'concrete_wall', material: 'concrete/wall', image: 'wall_zdroj_01.png', x: 11, y: 0, w: 1002, h: 501 },
    })
    // results go to the global flash message
    expect(useFlashStore().current?.text).toContain('wall_03.png')
    expect(show.value).toBe(true)

    ;(document.querySelector('[data-test="region-close"]') as HTMLButtonElement).click()
    await flushPromises()
    expect(show.value).toBe(false)
  })
})
