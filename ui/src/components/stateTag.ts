/** Short UI label key of a state kind (`state.<kind>` in the locales); unknown kinds fall back to `state.Unknown`. */
export const STATE_KINDS = [
  'Unknown',
  'WaitingForImage',
  'ProcessingError',
  'SourceReady',
  'WaitingForConfirmation',
  'WaitingForGameExit',
  'Deployed',
  'DeployError',
]

export function stateKey(kind: string): string {
  return `state.${STATE_KINDS.includes(kind) ? kind : 'Unknown'}`
}

/** Naive UI tag colour of a task state (`TaskStateKind`). */
export function stateTagType(kind: string): 'default' | 'info' | 'success' | 'warning' | 'error' {
  switch (kind) {
    case 'Deployed':
      return 'success'
    case 'ProcessingError':
    case 'DeployError':
      return 'error'
    case 'SourceReady':
    case 'WaitingForConfirmation':
    case 'WaitingForGameExit':
      return 'warning'
    case 'WaitingForImage':
      return 'info'
    default:
      return 'default'
  }
}
