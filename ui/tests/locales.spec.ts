import { describe, expect, it } from 'vitest'
import { DEFAULT_LOCALE, SUPPORTED_LOCALES, messages } from '../src/i18n'

/** Flattens nested messages to dotted keys: { a: { b: 'x' } } -> ['a.b']. */
function keys(obj: unknown, prefix = ''): string[] {
  if (typeof obj !== 'object' || obj === null) return [prefix]
  return Object.entries(obj).flatMap(([k, v]) => keys(v, prefix ? `${prefix}.${k}` : k))
}

describe('locales', () => {
  it('default locale is English and listed first', () => {
    expect(DEFAULT_LOCALE).toBe('en')
    expect(SUPPORTED_LOCALES[0]).toBe('en')
  })

  it('Czech is available', () => {
    expect(SUPPORTED_LOCALES).toContain('cs')
  })

  const reference = keys(messages[DEFAULT_LOCALE]).sort()

  it.each(SUPPORTED_LOCALES.filter((c) => c !== DEFAULT_LOCALE))('%s has the same keys as en', (code) => {
    expect(keys(messages[code]).sort()).toEqual(reference)
  })

  it.each(SUPPORTED_LOCALES)('%s has no empty texts', (code) => {
    const flat = keys(messages[code]).map((k) =>
      k.split('.').reduce<unknown>((o, p) => (o as Record<string, unknown>)[p], messages[code]),
    )
    expect(flat.filter((v) => typeof v !== 'string' || v.trim() === '')).toEqual([])
  })
})
