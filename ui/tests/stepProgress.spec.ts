import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { mount } from '@vue/test-utils'
import { nextTick } from 'vue'
import { clearEventListeners, emitEvent } from '../src/host/events'
import { createAppI18n } from '../src/i18n'
import StepProgress from '../src/components/StepProgress.vue'
import { STEP_STARTED, elapsed, stepKey } from '../src/components/stepProgress'

const started = (script: string, args: string[] = []) =>
  emitEvent({ code: STEP_STARTED, text: '', time: '', data: { script, args } })

describe('stepProgress helpers', () => {
  it('maps pipeline scripts to step labels', () => {
    expect(stepKey('check_all.py', ['pred'])).toBe('check_pred')
    expect(stepKey('check_all.py', ['po'])).toBe('check_po')
    expect(stepKey('surf.py', ['build', 'x'])).toBe('surf')
    expect(stepKey('vpk_build.py', ['nasad', '--ok'])).toBe('vpk')
    expect(stepKey('nove.py')).toBe('other')
  })

  it('formats the elapsed time', () => {
    expect(elapsed(0)).toBe('0:00')
    expect(elapsed(65_400)).toBe('1:05')
    expect(elapsed(3_725_000)).toBe('1:02:05')
    expect(elapsed(-5)).toBe('0:00')
  })
})

describe('StepProgress', () => {
  beforeEach(() => vi.useFakeTimers())
  afterEach(() => {
    vi.useRealTimers()
    clearEventListeners()
  })

  it('shows the running step with its own timer and hides when the operation ends', async () => {
    const w = mount(StepProgress, { props: { active: true }, global: { plugins: [createAppI18n('cs')] } })
    expect(w.find('[data-test="step-progress"]').exists()).toBe(false)

    started('check_all.py', ['pred'])
    await nextTick()
    expect(w.get('[data-test="step-progress"]').text()).toBe('Krok: kontrola před změnou (snímek) – 0:00')

    vi.advanceTimersByTime(12_000)
    await nextTick()
    expect(w.get('[data-test="step-progress"]').text()).toContain('0:12')

    started('vpk_build.py', ['nasad', '--ok'])
    await nextTick()
    expect(w.get('[data-test="step-progress"]').text()).toBe('Krok: sestavení VPK a kontrola hry – 0:00')

    await w.setProps({ active: false })
    expect(w.find('[data-test="step-progress"]').exists()).toBe(false)
  })

  it('ignores steps while no operation of this dialog runs', async () => {
    const w = mount(StepProgress, { props: { active: false }, global: { plugins: [createAppI18n('cs')] } })
    started('surf.py', ['build'])
    await w.setProps({ active: true })
    expect(w.find('[data-test="step-progress"]').exists()).toBe(false)
  })
})
