import { describe, expect, it } from 'vitest'
import { findDivider, halfPreset, maxFrame, moveFrame, resizeFromCorner } from '../src/components/regionFrame'

/** Row profile of the Gemini image from 17 Nov (1024 rows): dark shadow 505–506, white line 510–513. */
function geminiRows(): number[] {
  const rows = Array.from({ length: 1024 }, () => 150)
  Object.assign(rows, { 504: 125, 505: 72, 506: 96, 507: 137, 510: 238, 511: 251, 512: 250, 513: 249, 514: 176 })
  return rows
}

describe('region frame', () => {
  it('largest 2:1 frame is centred and always 2:1', () => {
    expect(maxFrame(1024, 1024)).toEqual({ x: 0, y: 256, w: 1024, h: 512 })
    expect(maxFrame(1024, 400)).toEqual({ x: 112, y: 0, w: 800, h: 400 })
  })

  it('moving keeps the frame inside the image', () => {
    const f = { x: 100, y: 100, w: 400, h: 200 }
    expect(moveFrame(f, 50, -30, 1024, 1024)).toEqual({ x: 150, y: 70, w: 400, h: 200 })
    expect(moveFrame(f, -500, 5000, 1024, 1024)).toEqual({ x: 0, y: 824, w: 400, h: 200 })
  })

  it('a corner resizes with 2:1 kept and the opposite corner fixed', () => {
    const f = { x: 100, y: 100, w: 400, h: 200 }
    // se: pointer moved more in x → width follows, height = width / 2
    expect(resizeFromCorner(f, 'se', 100, 0, 1024, 1024)).toEqual({ x: 100, y: 100, w: 500, h: 250 })
    // ... more in y → height follows
    expect(resizeFromCorner(f, 'se', 10, 50, 1024, 1024)).toEqual({ x: 100, y: 100, w: 500, h: 250 })
    // nw: opposite (se) corner stays at 500,300
    const nw = resizeFromCorner(f, 'nw', -40, -60, 1024, 1024)
    expect(nw.x + nw.w).toBe(500)
    expect(nw.y + nw.h).toBe(300)
    expect(nw.w).toBe(2 * nw.h)
    // cannot grow past the image or shrink under the minimum width
    expect(resizeFromCorner(f, 'se', 5000, 5000, 1024, 1024)).toEqual({ x: 100, y: 100, w: 924, h: 462 })
    expect(resizeFromCorner(f, 'ne', -1000, 0, 1024, 1024).w).toBe(256)
  })

  it('finds the line between the two variants and cuts the halves without it', () => {
    expect(findDivider(geminiRows())).toEqual({ from: 505, to: 513 })
    // the same crop as the manual one deployed on 17 Nov (concretewall013f_02: 9,0 1006x503)
    expect(halfPreset('top', 1024, 1024, geminiRows())).toEqual({ x: 9, y: 0, w: 1006, h: 503 })
    const bottom = halfPreset('bottom', 1024, 1024, geminiRows())
    expect(bottom.y).toBe(516)
    expect(bottom.y + bottom.h).toBe(1024)
    expect(bottom.w).toBe(2 * bottom.h)
  })

  it('without a line splits in the middle with a 1 % margin', () => {
    const flat = Array.from({ length: 1024 }, () => 150)
    expect(findDivider(flat)).toBeNull()
    expect(halfPreset('top', 1024, 1024, flat)).toEqual({ x: 11, y: 0, w: 1002, h: 501 })
    expect(halfPreset('bottom', 1024, 1024)).toEqual({ x: 11, y: 523, w: 1002, h: 501 })
  })
})
