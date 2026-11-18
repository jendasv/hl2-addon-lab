import { afterEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { dispatch } from '../src/host/bridge'
import { ANY_EVENT, clearEventListeners, emitEvent, onEvent } from '../src/host/events'
import { MSG_EVENT, setTestHook } from '../src/host/rpc'
import { useHostStore } from '../src/stores/host'
import { REFRESH_DELAY_MS, useTasksStore } from '../src/stores/tasks'

afterEach(() => {
  setTestHook(null)
  clearEventListeners()
  vi.useRealTimers()
})

const ev = (code: string, data?: Record<string, unknown>) => ({ code, text: code, time: '10:00:00', data })

describe('app events', () => {
  it('delivers by code and to "*", stops after unsubscribe, a failing listener does not stop the others', () => {
    const seen: string[] = []
    const off = onEvent('SurfaceImageRemoved', (e) => seen.push(`removed ${String(e.data?.image)}`))
    onEvent('SurfaceImageRemoved', () => {
      throw new Error('boom')
    })
    onEvent(ANY_EVENT, (e) => seen.push(`any ${e.code}`))
    const err = vi.spyOn(console, 'error').mockImplementation(() => undefined)

    emitEvent(ev('SurfaceImageRemoved', { image: 'a_01.png' }))
    off()
    emitEvent(ev('SurfaceImageRemoved', { image: 'a_02.png' }))
    emitEvent(ev('Deployed'))

    expect(seen).toEqual(['removed a_01.png', 'any SurfaceImageRemoved', 'any SurfaceImageRemoved', 'any Deployed'])
    expect(err).toHaveBeenCalledTimes(2)
    err.mockRestore()
  })

  it('host event message → log + listeners; the tasks store refreshes list, detail and the install bar once per burst', async () => {
    vi.useFakeTimers()
    setActivePinia(createPinia())
    const host = useHostStore()
    const tasks = useTasksStore()
    tasks.selected = { folder: 'concrete_floor', material: 'concrete/floor' }
    const methods: string[] = []
    setTestHook((r) => methods.push(r.method))

    dispatch({ type: MSG_EVENT, payload: ev('SurfaceImageRemoved', { material: 'concrete/floor', image: 'floor_01.png' }) })
    dispatch({ type: MSG_EVENT, payload: ev('SurfaceImageSaved') })
    expect(host.events.map((e) => e.code)).toEqual(['SurfaceImageRemoved', 'SurfaceImageSaved'])
    expect(host.events[0]!.data).toEqual({ material: 'concrete/floor', image: 'floor_01.png' })
    expect(methods).toEqual([])

    await vi.advanceTimersByTimeAsync(REFRESH_DELAY_MS)
    expect([...methods].sort()).toEqual(['install.list', 'task.detail', 'tasks.list'])
  })
})
