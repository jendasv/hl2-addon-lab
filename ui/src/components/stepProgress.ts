/** Event of a pipeline step that started (`AddonLab.Core.Deploy.DeployStepStarted`). */
export const STEP_STARTED = 'DeployStepStarted'

/** i18n key (under `step.`) of a pipeline step: script + its first argument. */
export function stepKey(script: string, args: readonly string[] = []): string {
  switch (script) {
    case 'check_all.py':
      return args[0] === 'po' ? 'check_po' : 'check_pred'
    case 'surf.py':
      return 'surf'
    case 'mask_audit.py':
      return 'mask_audit'
    case 'make_fixes.py':
      return 'make_fixes'
    case 'scale_fix_update.py':
      return 'scale_fix'
    case 'vpk_build.py':
      return 'vpk'
    case 'bsp_rename.py':
      return 'bsp_rename'
    case 'bsp_wvt_scale.py':
      return 'bsp_wvt'
    case 'bsp_bump.py':
      return 'bsp_bump'
    default:
      return 'other'
  }
}

/** Map(s) of a `--map=` argument (bsp_rename / bsp_bump), comma separated list joined by ", "; '' when none. */
export function stepMap(args: readonly string[] = []): string {
  const a = args.find((x) => x.startsWith('--map='))
  return a ? a.slice(6).split(',').filter(Boolean).join(', ') : ''
}

/** Elapsed time `m:ss` (or `h:mm:ss`) from milliseconds; negative → 0:00. */
export function elapsed(ms: number): string {
  const total = Math.max(0, Math.floor(ms / 1000))
  const h = Math.floor(total / 3600)
  const m = Math.floor((total % 3600) / 60)
  const s = String(total % 60).padStart(2, '0')
  return h > 0 ? `${h}:${String(m).padStart(2, '0')}:${s}` : `${m}:${s}`
}
