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
  assets: PhAsset[]
}

/**
 * Size in px of one Poly Haven repetition in a preview box that shows 3×3 game tiles (`box` px = 3 × tileM metres),
 * so both previews have the same scale as in the game.
 */
export function phTileSize(box: number, tileM: number, sizeM: number): number {
  if (tileM <= 0 || sizeM <= 0) return box
  return (box * sizeM) / (3 * tileM)
}
