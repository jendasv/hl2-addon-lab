/**
 * Short notification chime of the flash message (user 26 Nov: "like the Steam app"), synthesized with Web Audio – no
 * sound file. Soft sine bells with a quick fade: success = two rising notes, warning = one middle note twice,
 * error = two falling lower notes. Silently does nothing where Web Audio is missing (tests) or blocked.
 */
import type { FlashKind } from '../stores/flash'

/** Notes of each kind: frequency in Hz and start in seconds. */
const CHIMES: Record<FlashKind, { f: number; at: number }[]> = {
  success: [{ f: 880, at: 0 }, { f: 1318.5, at: 0.09 }],
  warning: [{ f: 987.8, at: 0 }, { f: 987.8, at: 0.14 }],
  error: [{ f: 659.3, at: 0 }, { f: 440, at: 0.12 }],
}

/** Overall loudness (0–1). */
export const CHIME_VOLUME = 0.18

let ctx: AudioContext | null = null

function context(): AudioContext | null {
  if (ctx) return ctx
  const Ctor = (globalThis as { AudioContext?: typeof AudioContext }).AudioContext
  if (!Ctor) return null
  try {
    ctx = new Ctor()
  } catch {
    return null
  }
  return ctx
}

/** Plays the chime of `kind`; never throws. */
export function playChime(kind: FlashKind): void {
  const ac = context()
  if (!ac) return
  try {
    if (ac.state === 'suspended') void ac.resume().catch(() => undefined)
    const now = ac.currentTime + 0.01
    const master = ac.createGain()
    master.gain.value = CHIME_VOLUME
    master.connect(ac.destination)
    for (const n of CHIMES[kind]) {
      // a bell: the note + a quiet octave above, fast attack, ~0.5 s exponential decay
      for (const [mult, level] of [[1, 1], [2, 0.25]] as const) {
        const osc = ac.createOscillator()
        const g = ac.createGain()
        osc.type = 'sine'
        osc.frequency.value = n.f * mult
        const t0 = now + n.at
        g.gain.setValueAtTime(0.0001, t0)
        g.gain.exponentialRampToValueAtTime(level, t0 + 0.012)
        g.gain.exponentialRampToValueAtTime(0.0001, t0 + 0.55)
        osc.connect(g)
        g.connect(master)
        osc.start(t0)
        osc.stop(t0 + 0.6)
      }
    }
  } catch {
    // no sound is fine
  }
}
