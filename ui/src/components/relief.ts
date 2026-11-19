/** Mirrors `AddonLab.Host.Ui.ReliefMapView`. */
export interface ReliefMap {
  map: string
  /** Faces of the material in the map (original + relief variant). */
  faces: number
  /** The map already has bump lightmaps for the material – relief is not needed (and not offered). */
  native: boolean
  /** In surfaces\relief.json (the map uses the relief variant after the next deploy). */
  selected: boolean
  /** The map the game loads already has the variant with bump lightmaps. */
  built: boolean
  /** The map of the F7 sample. */
  sample: boolean
}

/** Mirrors `AddonLab.Host.Ui.GlossMaskView`. */
export interface GlossMask {
  /** Share (0–1) of the surface with a visible gloss mask. */
  cover: number
  mean: number
  /** The mask is (almost) empty: the gloss slider does nothing. */
  dead: boolean
  smoothLow: number
  smoothHigh: number
  suggestedLow: number
  suggestedHigh: number
}

/** Mirrors `AddonLab.Host.Ui.ReliefInfoView`. */
export interface ReliefInfo {
  material: string
  supported: boolean
  reason: string | null
  asset: string | null
  env: 'uvnitr' | 'venku'
  tint: number
  glossLow: number
  glossHigh: number
  glossExplicit: boolean
  mask: GlossMask | null
  variant: string | null
  sampleMap: string | null
  maps: ReliefMap[]
  secondsPerMap: number
}

/**
 * Initially checked maps: the ones already in relief.json; for a material without relief yet the sample map
 * (user 19 Nov: by default the map where the sample was taken, others optional).
 */
export function defaultSelection(info: ReliefInfo): string[] {
  const chosen = info.maps.filter((m) => m.selected).map((m) => m.map)
  if (chosen.length) return chosen
  const sample = info.maps.find((m) => m.sample && !m.native)
  return sample ? [sample.map] : []
}

/** Checked maps that need vrad (not built yet) and the estimated seconds. */
export function estimate(info: ReliefInfo, selected: readonly string[]): { maps: number; seconds: number } {
  const n = info.maps.filter((m) => selected.includes(m.map) && !m.built && !m.native).length
  return { maps: n, seconds: n * info.secondsPerMap }
}

/** Maps whose relief state the apply changes (added or removed). */
export function changedMaps(info: ReliefInfo, selected: readonly string[]): string[] {
  return info.maps.filter((m) => !m.native && m.selected !== selected.includes(m.map)).map((m) => m.map)
}

/** Minutes for the estimate text (at least 1 when anything needs vrad). */
export function minutes(seconds: number): number {
  return seconds <= 0 ? 0 : Math.max(1, Math.round(seconds / 60))
}
