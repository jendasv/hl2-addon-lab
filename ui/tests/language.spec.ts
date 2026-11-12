import { beforeEach, describe, expect, it, vi } from 'vitest'
import { mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick } from 'vue'
import App from '../src/App.vue'
import { createAppI18n } from '../src/i18n'
import { dispatch } from '../src/host/bridge'
import { MSG_SETTINGS_LANGUAGE, useSettingsStore } from '../src/stores/settings'

function mountApp() {
  const pinia = createPinia()
  setActivePinia(pinia)
  return mount(App, { global: { plugins: [pinia, createAppI18n()] } })
}

describe('language switching', () => {
  beforeEach(() => {
    vi.restoreAllMocks()
  })

  it('opens in English', () => {
    const wrapper = mountApp()
    expect(wrapper.get('[data-test="app-title"]').text()).toBe('AddonLab Surfaces')
    expect(document.documentElement.lang).toBe('en')
  })

  it('switches to Czech without reload', async () => {
    const wrapper = mountApp()
    useSettingsStore().setLanguage('cs')
    await nextTick()
    expect(wrapper.get('[data-test="app-title"]').text()).toBe('AddonLab Povrchy')
    expect(document.documentElement.lang).toBe('cs')
  })

  it('ignores an unsupported language', async () => {
    const wrapper = mountApp()
    useSettingsStore().setLanguage('xx')
    await nextTick()
    expect(useSettingsStore().language).toBe('en')
    expect(wrapper.get('[data-test="app-title"]').text()).toBe('AddonLab Surfaces')
  })

  it('applies the language announced by the host', async () => {
    const wrapper = mountApp()
    dispatch({ type: MSG_SETTINGS_LANGUAGE, payload: { language: 'cs' } })
    await nextTick()
    expect(wrapper.get('[data-test="app-title"]').text()).toBe('AddonLab Povrchy')
  })
})
