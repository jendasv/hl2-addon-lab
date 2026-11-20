/** Mirrors `AddonLab.Host.Ui.PhAssetView`. */
export interface PhAsset {
  id: string
  name: string
  /** Real size of one repetition in metres (max of the catalog dimensions). */
  sizeM: number
  thumb: string
  diffuse: string
  page: string
  tags: string[]
}

/** Mirrors `AddonLab.Host.Ui.PhSearchResult`. */
export interface PhSearch {
  supported: boolean
  family: string
  floor: boolean
  profile: string
  /** One repetition of the game texture in metres (near_area.json, else surf.py's 128 units). */
  tileM: number
  tileEstimated: boolean
  /** Addons whose VMT would win over pbr_surfaces – moved to removed\ on apply. */
  conflicts: string[]
  current: string | null
  catalog: boolean
  /** What a revert brings back (previous Poly Haven asset, previous winner addon or HL2); null = nothing to revert. */
  previous: string | null
  gloss: PhGloss
  assets: PhAsset[]
}

/** Order of the search results: largest real size first (user 20 Nov), or as the search ranked them. */
export type PhSort = 'size' | 'match'

/** Results in the chosen order; `size` = largest area of one repetition first (sizeM²), ties keep the search order. */
export function sortAssets(assets: readonly PhAsset[], sort: PhSort): PhAsset[] {
  return sort === 'match' ? [...assets] : [...assets].sort((a, b) => b.sizeM - a.sizeM)
}

/**
 * Size in px of one Poly Haven repetition in a preview box that shows 3×3 game tiles (`box` px = 3 × tileM metres),
 * so both previews have the same scale as in the game.
 */
export function phTileSize(box: number, tileM: number, sizeM: number): number {
  if (tileM <= 0 || sizeM <= 0) return box
  return (box * sizeM) / (3 * tileM)
}

/** Mirrors `AddonLab.Host.Ui.PhGlossView` – reflection strength ($envmaptint), 0 = matte. */
export interface PhGloss {
  /** Tint of the deployed recipe; null = the layer has no deployed Poly Haven material. */
  current: number | null
  /** What a new apply uses: 0 when the HL2 original has no reflections, else the profile tint. */
  default: number
  profile: number
  /** Whether the HL2 original has reflections; null = unknown. */
  original: boolean | null
}

/** Highest gloss offered by the slider (profiles use 0.1–0.45; HL2 originals up to ~0.85 with their own masks). */
export const GLOSS_MAX = 0.6

/** Slider start: the deployed gloss when there is one, else the default. */
export function initialGloss(g: PhGloss): number {
  return g.current ?? g.default
}
