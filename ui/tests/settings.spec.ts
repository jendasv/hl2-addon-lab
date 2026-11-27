import { afterEach, describe, expect, it } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import SettingsPage from '../src/components/SettingsPage.vue'
import { createAppI18n } from '../src/i18n'
import { dispatch } from '../src/host/bridge'
import { MSG_RPC_RESULT, setTestHook } from '../src/host/rpc'
import { useFlashStore } from '../src/stores/flash'

const info = {
  settings: {
    paths: { addonlabRoot: 'C:\\addonlab', customSrc: 'C:\\addonlab\\custom_src', game: 'G', workshop: 'W', tasks: 'T', python: 'P' },
    ai: { upscalerModel: 'ultrasharp-v1', upscayl: 'U', gpu: true, agent: { provider: 'claude', executable: 'claude', model: 'opus', extraArgs: [] } },
  },
  missingPaths: ['paths.game'],
  secrets: { openai: false },
  models: [{ id: 'ultrasharp-v1', name: 'UltraSharp', upscayl: true, sizeMb: 64, license: 'CC BY-NC-SA 4.0', state: 'Ready' }],
  file: 'C:\\addonlab\\out\\app_settings.json',
}

afterEach(() => setTestHook(null))

describe('settings page', () => {
  it('loads, marks missing paths, saves only after a change and never echoes the key', async () => {
    const sent: { method: string; params?: Record<string, unknown> }[] = []
    setTestHook((r) => {
      sent.push(r)
      queueMicrotask(() => dispatch({ type: MSG_RPC_RESULT, payload: { id: r.id, ok: true, result: info } }))
    })
    const pinia = createPinia()
    setActivePinia(pinia)
    const w = mount(SettingsPage, { global: { plugins: [pinia, createAppI18n()] } })
    await flushPromises()

    expect(sent[0]!.method).toBe('settings.get')
    expect(w.text()).toContain('Does not exist.')
    expect(w.get('[data-test="settings-save"]').attributes('disabled')).toBeDefined()

    await w.get('[data-test="agent-model"] input').setValue('sonnet')
    await w.get('[data-test="openai-key"] input').setValue('sk-1')
    expect(w.get('[data-test="settings-save"]').attributes('disabled')).toBeUndefined()
    await w.get('[data-test="settings-save"]').trigger('click')
    await flushPromises()

    const save = sent.find((s) => s.method === 'settings.save')!
    expect((save.params!.settings as typeof info.settings).ai.agent.model).toBe('sonnet')
    expect(save.params!.secrets).toEqual({ openai: 'sk-1' })
    expect((w.get('[data-test="openai-key"] input').element as HTMLInputElement).value).toBe('')
    // results go to the global flash message
    expect(useFlashStore().current?.text).toContain('Saved. Restart the app to apply.')
  })
})
