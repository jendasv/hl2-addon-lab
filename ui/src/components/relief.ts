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
  /** Preset for a fine shine: only the smoothest ~20 % of the surface. */
  subtleLow: number
  subtleHigh: number
  subtleTint: number
  /** Share of the surface per smoothness step of 0.01 (101 bins, 0–1). */
  histogram: number[]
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
  /** Relief strength (recipe normal_strength; 1 = the asset's normal map). */
  normalStrength: number
  /** The VMT reflects the map's own cubemap (false = fixed cube, recipe env_local=0). */
  envLocal: boolean
  /** The HL2 original has $envmap – only then the map's own cubemap is possible. */
  originalEnvmap: boolean
  /** Joints matte: gloss mask × AO (recipe gloss_ao_low/high). */
  glossAo: boolean
  /** Measured from the deployed VMT and textures; null = not deployed yet. */
  deployed: DeployedGloss | null
  state: GlossState | null
  /** The material has an F7 task (its state is written on apply). */
  hasTask: boolean
}

/** Mirrors `AddonLab.Host.Ui.DeployedGlossView`: mask mean × tint = strength. */
export interface DeployedGloss {
  maskMean: number
  tint: number
  strength: number
  envmap: string | null
}

/** Mirrors `AddonLab.Core.Relief.GlossState`. */
export type GlossState = 'Ok' | 'Weak' | 'Strong' | 'EmptyMask' | 'LocalCubemap' | 'Matte' | 'Metal'

/** Mirrors `AddonLab.Host.Ui.MaterialGlossView` (relief.list). */
export interface MaterialGloss {
  material: string
  asset: string
  profile: string | null
  deployed: DeployedGloss
  state: GlossState
  aoMask: boolean
  /** Task folder of the material, null = no F7 task. */
  folder: string | null
  /** Square metres in all maps the game loads (with renamed copies of the same texture). */
  area: number
  /** Number of maps that use it. */
  maps: number
}


export function stateType(s: GlossState): 'success' | 'warning' | 'error' | 'info' | 'default' {
  return s === 'Ok' ? 'success' : s === 'EmptyMask' ? 'error' : s === 'Matte' || s === 'Metal' ? 'default' : 'warning'
}

/** Where reflections come from: fixed map inside / outside, or the map's own cubemap. */
export type ReflectSource = 'uvnitr' | 'venku' | 'mapa'

export function reflectOf(i: ReliefInfo): ReflectSource {
  return i.originalEnvmap && i.envLocal ? 'mapa' : i.env
}

/** Approved reference (20 Nov, woodfloor005a/008a d2_coast_07): mean reflection ~0.03 with the fixed cubemap. */
export const REFERENCE_STRENGTH = 0.03

/** Gloss that gives the reference reflection for the mask of a range; null without the smoothness histogram. */
export function referenceTint(histogram: readonly number[], low: number, high: number, max = 0.6): number | null {
  if (!histogram.length) return null
  const { mean } = maskCover(histogram, low, high)
  if (mean <= 0) return max
  return Math.round(Math.min(max, Math.max(0.05, REFERENCE_STRENGTH / mean)) * 100) / 100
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

/**
 * Gloss mask of a range from the smoothness histogram (same formula as surf.py: clamp((s - low) / (high - low))):
 * share of the surface with a visible mask (> 2 %) and the mean mask; × gloss = mean reflection strength.
 */
export function maskCover(histogram: readonly number[], low: number, high: number): { cover: number; mean: number } {
  const span = Math.max(high - low, 1e-6)
  const last = Math.max(histogram.length - 1, 1)
  let cover = 0
  let mean = 0
  histogram.forEach((share, i) => {
    const m = Math.min(1, Math.max(0, (i / last - low) / span))
    mean += m * share
    if (m > 0.02) cover += share
  })
  return { cover, mean }
}

/** Minutes for the estimate text (at least 1 when anything needs vrad). */
export function minutes(seconds: number): number {
  return seconds <= 0 ? 0 : Math.max(1, Math.round(seconds / 60))
}
