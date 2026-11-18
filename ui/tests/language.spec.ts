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
    mountApp()
    expect(document.title).toBe('AddonLab Surfaces – New map surfaces for HL2: MMod')
    expect(document.documentElement.lang).toBe('en')
  })

  it('switches to Czech without reload', async () => {
    mountApp()
    useSettingsStore().setLanguage('cs')
    await nextTick()
    expect(document.title).toBe('AddonLab Povrchy – Nové povrchy map pro HL2: MMod')
    expect(document.documentElement.lang).toBe('cs')
  })

  it('ignores an unsupported language', async () => {
    mountApp()
    useSettingsStore().setLanguage('xx')
    await nextTick()
    expect(useSettingsStore().language).toBe('en')
    expect(document.title).toBe('AddonLab Surfaces – New map surfaces for HL2: MMod')
  })

  it('applies the language announced by the host', async () => {
    mountApp()
    dispatch({ type: MSG_SETTINGS_LANGUAGE, payload: { language: 'cs' } })
    await nextTick()
    expect(document.title).toBe('AddonLab Povrchy – Nové povrchy map pro HL2: MMod')
  })
})
