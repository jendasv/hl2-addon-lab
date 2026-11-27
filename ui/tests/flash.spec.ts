import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { nextTick } from 'vue'
import FlashMessage from '../src/components/FlashMessage.vue'
import EventsDrawer from '../src/components/EventsDrawer.vue'
import { createAppI18n } from '../src/i18n'
import { FLASH_EVENT, FLASH_MS, kindOfStatus, useFlashStore } from '../src/stores/flash'
import { useHostStore } from '../src/stores/host'

beforeEach(() => {
  vi.useFakeTimers()
  setActivePinia(createPinia())
})

afterEach(() => {
  vi.useRealTimers()
  document.body.innerHTML = ''
})

describe('flash message', () => {
  it('maps host statuses to success / warning / error', () => {
    expect(kindOfStatus('Deployed')).toBe('success')
    expect(kindOfStatus('Processed')).toBe('success')
    expect(kindOfStatus('WaitingForGame')).toBe('warning')
    expect(kindOfStatus('Locked')).toBe('warning')
    expect(kindOfStatus('DeployFailed')).toBe('error')
    expect(kindOfStatus('Mismatch')).toBe('error')
  })

  it('shows a message for 3 s, a newer one replaces it, and every message goes to the event log', () => {
    const flash = useFlashStore()
    const host = useHostStore()
    flash.success('Nasazeno: lisi se 0')
    expect(flash.current).toMatchObject({ kind: 'success', text: 'Nasazeno: lisi se 0' })
    expect(host.events.at(-1)).toMatchObject({ code: FLASH_EVENT, text: 'Nasazeno: lisi se 0', level: 'success' })

    vi.advanceTimersByTime(FLASH_MS - 500)
    flash.status('WaitingForGame', 'Čeká na zavření hry')
    expect(flash.current).toMatchObject({ kind: 'warning' })
    vi.advanceTimersByTime(FLASH_MS - 1)
    expect(flash.current).not.toBeNull()
    vi.advanceTimersByTime(1)
    expect(flash.current).toBeNull()
    expect(host.events.map((e) => e.level)).toEqual(['success', 'warning'])
  })

  it('plays a chime for every message (Web Audio, no file)', () => {
    const tones: number[] = []
    const node = () => ({ connect: () => undefined, gain: { value: 0, setValueAtTime: () => undefined, exponentialRampToValueAtTime: () => undefined } })
    class FakeAudio {
      state = 'running'
      currentTime = 0
      destination = {}
      createGain = node
      createOscillator = () => ({ ...node(), type: '', frequency: { set value(v: number) { tones.push(v) } }, start: () => undefined, stop: () => undefined })
    }
    vi.stubGlobal('AudioContext', FakeAudio)
    useFlashStore().success('ok')
    // two notes, each with its octave
    expect(tones).toEqual([880, 1760, 1318.5, 2637])
    vi.unstubAllGlobals()
  })

  it('renders one coloured box above everything with the whole text in the tooltip', async () => {
    const w = mount(FlashMessage, { props: { top: 60 }, attachTo: document.body })
    const flash = useFlashStore()
    const long = 'Chyba: ' + 'x'.repeat(500)
    flash.error(long)
    await nextTick()
    const box = document.querySelector('[data-test="flash"]') as HTMLElement
    expect(box.classList).toContain('al-flash--error')
    expect(box.getAttribute('title')).toBe(long)
    expect(box.style.top).toBe('60px')
    box.click()
    expect(flash.current).toBeNull()
    w.unmount()
  })

  it('colours the flash entries in the events drawer by their level', async () => {
    const flash = useFlashStore()
    flash.warning('Hra běží')
    flash.error('Selhalo')
    const w = mount(EventsDrawer, { props: { show: true }, attachTo: document.body, global: { plugins: [createAppI18n()] } })
    await nextTick()
    const rows = [...document.querySelectorAll('.event')]
    expect(rows.map((r) => r.className)).toEqual(['event bad', 'event warn'])
    w.unmount()
  })
})
