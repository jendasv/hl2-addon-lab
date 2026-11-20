import { afterEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick } from 'vue'
import AppMenu from '../src/components/AppMenu.vue'
import { createAppI18n } from '../src/i18n'
import { useHostStore } from '../src/stores/host'

afterEach(() => {
  vi.unstubAllGlobals()
  document.body.innerHTML = ''
})

function mountMenu(settingsOpen = false) {
  const posted: unknown[] = []
  // pretend to run inside WebView2 so the items are enabled and Quit reaches the host
  vi.stubGlobal('chrome', { webview: { postMessage: (m: unknown) => posted.push(m), addEventListener: () => {} } })
  const pinia = createPinia()
  setActivePinia(pinia)
  const w = mount(AppMenu, { props: { settingsOpen }, attachTo: document.body, global: { plugins: [pinia, createAppI18n()] } })
  return { w, posted }
}

const items = () => Array.from(document.querySelectorAll('.n-dropdown-option')) as HTMLElement[]

describe('app menu', () => {
  it('hamburger turns into a cross when open and offers Settings and Quit', async () => {
    const { w, posted } = mountMenu()
    const burger = () => w.get('.burger')
    expect(burger().classes()).not.toContain('open')

    await w.get('[data-test="app-menu"]').trigger('click')
    await flushPromises()
    expect(burger().classes()).toContain('open')
    expect(items().map((i) => i.textContent?.trim())).toEqual(['Poly Haven materials', 'Settings', 'Quit AddonLab'])

    items()[0]!.querySelector<HTMLElement>('.n-dropdown-option-body')!.click()
    await flushPromises()
    expect(w.emitted('materials')).toHaveLength(1)

    await w.get('[data-test="app-menu"]').trigger('click')
    await flushPromises()
    items()[1]!.querySelector<HTMLElement>('.n-dropdown-option-body')!.click()
    await flushPromises()
    expect(w.emitted('settings')).toHaveLength(1)
    expect(burger().classes()).not.toContain('open')

    await w.get('[data-test="app-menu"]').trigger('click')
    await flushPromises()
    items()[2]!.querySelector<HTMLElement>('.n-dropdown-option-body')!.click()
    await flushPromises()
    expect(posted).toContainEqual({ type: 'app.quit', payload: undefined })
  })

  it('Quit is disabled while an operation runs; Settings becomes Close settings', async () => {
    const { w } = mountMenu(true)
    useHostStore().status = { gameRunning: false, lock: null, watcher: 'None', watcherHere: false, busy: 'install' }
    await nextTick()
    await w.get('[data-test="app-menu"]').trigger('click')
    await flushPromises()
    expect(items()[1]!.textContent).toContain('Close settings')
    expect(items()[2]!.querySelector('.n-dropdown-option-body')!.classList).toContain('n-dropdown-option-body--disabled')
  })
})
