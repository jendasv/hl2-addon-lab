import type { LayerDetail } from '../stores/tasks'

/** One image the comparison can show: task previews (hl2 / game / new) and the generated `<stem>_NN.png` versions. */
export interface CompareSource {
  key: string
  url: string
  /** Locale key + params of the label (`detail.image.*` or `compare.version`). */
  labelKey: string
  labelParams?: Record<string, string>
}

const PREVIEWS = ['hl2', 'game', 'new'] as const

export function compareSources(d: LayerDetail | null): CompareSource[] {
  if (!d) return []
  const previews = PREVIEWS.filter((k) => d.images[k]).map((k) => ({ key: k, url: d.images[k]!, labelKey: `detail.image.${k}` }))
  const versions = d.surfaces.map((s) => ({ key: `v:${s.name}`, url: s.url, labelKey: 'compare.version', labelParams: { name: s.name } }))
  return [...previews, ...versions]
}

/** Default pair: original HL2 vs. the new texture, falling back to whatever exists. */
export function defaultPair(sources: CompareSource[]): [string | null, string | null] {
  const keys = sources.map((s) => s.key)
  const left = keys.includes('hl2') ? 'hl2' : (keys[0] ?? null)
  const right = keys.includes('new') ? 'new' : (keys.find((k) => k !== left) ?? null)
  return [left, right]
}
