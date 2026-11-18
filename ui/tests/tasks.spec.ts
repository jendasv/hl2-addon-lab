import { describe, expect, it } from 'vitest'
import { filterFolders, promptForClipboard, type LayerSummary, type TaskFolder } from '../src/stores/tasks'
import { stateKey, stateTagType } from '../src/components/stateTag'

function layer(material: string, kind: string, map: string | null): LayerSummary {
  return { material, stem: null, role: null, map, state: { kind, text: '', label: kind }, image: null, thumb: null, modified: '' }
}

const folders: TaskFolder[] = [
  { folder: 'nature_cliff', layers: [layer('nature/cliff', 'WaitingForImage', 'd2_coast_11')] },
  {
    folder: 'nature_blend',
    layers: [layer('nature/grass', 'Deployed', 'd2_coast_11'), layer('nature/dirt', 'WaitingForImage', 'd1_town_01')],
  },
]

describe('task filters', () => {
  it('keeps only matching layers and drops empty folders', () => {
    const r = filterFolders(folders, { state: 'Deployed', map: null, search: '' })
    expect(r.map((f) => f.folder)).toEqual(['nature_blend'])
    expect(r[0]!.layers.map((l) => l.material)).toEqual(['nature/grass'])
  })

  it('combines map and case-insensitive search over material and folder', () => {
    expect(filterFolders(folders, { state: null, map: 'd1_town_01', search: '' })[0]!.layers).toHaveLength(1)
    expect(filterFolders(folders, { state: null, map: null, search: 'CLIFF' }).map((f) => f.folder)).toEqual(['nature_cliff'])
    expect(filterFolders(folders, { state: null, map: null, search: 'blend' })[0]!.layers).toHaveLength(2)
    expect(filterFolders(folders, { state: null, map: null, search: 'none' })).toEqual([])
  })
})

describe('prompt for clipboard', () => {
  it('drops the PROMPT heading, keeps the negative line, normalizes CRLF', () => {
    expect(promptForClipboard('PROMPT (vlož do generátoru)\r\n\r\nrock cliff\r\n\r\nNegativně: text\r\n')).toBe(
      'rock cliff\n\nNegativně: text',
    )
    expect(promptForClipboard('just text')).toBe('just text')
  })

  it('puts the generator note first, once', () => {
    expect(promptForClipboard('PROMPT (x)\r\n\r\nwall\r\n', 'Note 1:1.')).toBe('Note 1:1.\n\nwall')
    expect(promptForClipboard('Note 1:1.\n\nwall', 'Note 1:1.')).toBe('Note 1:1.\n\nwall')
    expect(promptForClipboard('wall', null)).toBe('wall')
  })
})

describe('state tag', () => {
  it('colours errors red and deployed green', () => {
    expect(stateTagType('DeployError')).toBe('error')
    expect(stateTagType('Deployed')).toBe('success')
    expect(stateTagType('Whatever')).toBe('default')
    expect(stateKey('Deployed')).toBe('state.Deployed')
    expect(stateKey('Nope')).toBe('state.Unknown')
  })
})
