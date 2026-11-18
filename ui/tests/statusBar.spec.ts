import { describe, expect, it } from 'vitest'
import { mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick } from 'vue'
import StatusBar from '../src/components/StatusBar.vue'
import InstallBar from '../src/components/InstallBar.vue'
import { createAppI18n } from '../src/i18n'
import { useHostStore, type StatusInfo } from '../src/stores/host'

function setup() {
  const pinia = createPinia()
  setActivePinia(pinia)
  return { pinia, host: useHostStore(), plugins: [pinia, createAppI18n()] }
}

const base: StatusInfo = { gameRunning: false, lock: null, watcher: 'None', watcherHere: false, busy: null }

describe('status bar', () => {
  it('shows game, lock and lets the watcher be switched only when it is not running elsewhere', async () => {
    const { host, plugins } = setup()
    host.status = { ...base, gameRunning: true, lock: { holder: 'cli', since: '10:00', material: 'a/b', alive: true } }
    const w = mount(StatusBar, { global: { plugins } })
    expect(w.find('[data-test="status-game"]').exists()).toBe(false) // shown by GameLauncher
    expect(w.get('[data-test="status-lock"]').text()).toBe('Deploying (cli)')
    expect(w.get('[data-test="watch-switch"]').classes()).not.toContain('n-switch--disabled')

    host.status = { ...base, watcher: 'LegacyRunning' }
    await nextTick()
    expect(w.get('[data-test="watch-switch"]').classes()).toContain('n-switch--disabled')
    expect(w.text()).toContain('runs in povrch.py (legacy)')

    host.status = { ...base, watcher: 'Running', watcherHere: true }
    await nextTick()
    expect(w.get('[data-test="watch-switch"]').classes()).toContain('n-switch--active')
  })

  it('install bar appears only with ready images or pending deploys', async () => {
    const { host, plugins } = setup()
    const w = mount(InstallBar, { global: { plugins } })
    expect(w.find('[data-test="install-bar"]').exists()).toBe(false)
    host.overview = { ready: [{ material: 'wood/x', image: 'x_02.png', folder: 'wood_x' }], pending: ['nature/y'] }
    await nextTick()
    expect(w.text()).toContain('x_02.png → wood/x')
    expect(w.text()).toContain('Waiting for deploy (1): nature/y')
  })
})
