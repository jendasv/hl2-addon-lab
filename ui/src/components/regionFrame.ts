/**
 * Region editor geometry (pure, unit-tested): a 2:1 frame inside a source image, moved by dragging and resized only by
 * its corners with the ratio kept. All values are integer image pixels; `w = 2 * h` always holds.
 */

export interface Frame {
  x: number
  y: number
  w: number
  h: number
}

export type Corner = 'nw' | 'ne' | 'sw' | 'se'

/** Smallest frame width the corners can shrink to (smaller only when the image itself is smaller). */
export const MIN_WIDTH = 256

/** Largest 2:1 frame that fits into `width` × `height`, centred. */
export function maxFrame(width: number, height: number): Frame {
  const h = Math.max(1, Math.min(height, Math.floor(width / 2)))
  return { x: Math.floor((width - 2 * h) / 2), y: Math.floor((height - h) / 2), w: 2 * h, h }
}

/** The frame moved by `dx`, `dy`, kept inside the image. */
export function moveFrame(f: Frame, dx: number, dy: number, width: number, height: number): Frame {
  return {
    ...f,
    x: Math.min(Math.max(0, Math.round(f.x + dx)), Math.max(0, width - f.w)),
    y: Math.min(Math.max(0, Math.round(f.y + dy)), Math.max(0, height - f.h)),
  }
}

/**
 * The frame resized by dragging `corner` by `dx`, `dy` (from the frame at drag start): the opposite corner stays,
 * the size follows the pointer on the axis that moved more (relative to 2:1) and is kept inside the image.
 */
export function resizeFromCorner(start: Frame, corner: Corner, dx: number, dy: number, width: number, height: number): Frame {
  const east = corner === 'ne' || corner === 'se'
  const south = corner === 'sw' || corner === 'se'
  const ax = east ? start.x : start.x + start.w
  const ay = south ? start.y : start.y + start.h
  const wantW = start.w + (east ? dx : -dx)
  const wantH = start.h + (south ? dy : -dy)
  const maxH = Math.floor(Math.min((east ? width - ax : ax) / 2, south ? height - ay : ay))
  const minH = Math.min(Math.ceil(MIN_WIDTH / 2), maxH)
  const want = Math.abs(dx) >= 2 * Math.abs(dy) ? wantW / 2 : wantH
  const h = Math.max(minH, Math.min(maxH, Math.round(want)))
  return { x: east ? ax : ax - 2 * h, y: south ? ay : ay - h, w: 2 * h, h }
}

/**
 * Rows of the line between the two variants of a 1:1 image (row brightness `rows`, 0–255): rows in the middle band
 * (45–55 % height) that differ from the band median by more than `threshold`. Null = no line found.
 */
export function findDivider(rows: number[], threshold = 40): { from: number; to: number } | null {
  const n = rows.length
  if (n < 20) return null
  const band = rows.slice(Math.floor(n * 0.4), Math.ceil(n * 0.6)).sort((a, b) => a - b)
  const median = band[Math.floor(band.length / 2)]!
  let from = -1
  let to = -1
  for (let y = Math.floor(n * 0.45); y <= Math.ceil(n * 0.55) && y < n; y++) {
    if (Math.abs(rows[y]! - median) > threshold) {
      if (from < 0) from = y
      to = y
    }
  }
  return from < 0 ? null : { from, to }
}

/**
 * Largest 2:1 frame in the top or bottom variant, without the dividing line (found in `rows`, else the middle with a
 * 1 % margin), centred horizontally.
 */
export function halfPreset(which: 'top' | 'bottom', width: number, height: number, rows?: number[]): Frame {
  const line = rows ? findDivider(rows) : null
  const margin = line ? 2 : Math.ceil(height * 0.01)
  const mid = Math.floor(height / 2)
  const y0 = which === 'top' ? 0 : line ? line.to + 1 + margin : mid + margin
  const y1 = which === 'top' ? (line ? line.from : mid) - margin : height
  const f = maxFrame(width, Math.max(1, y1 - y0))
  return { ...f, y: y0 + f.y }
}
