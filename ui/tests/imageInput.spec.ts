import { describe, expect, it } from 'vitest'
import { dataUrlFromTransfer, imageFromTransfer, isPng, mayHoldImage, toBase64 } from '../src/host/imageInput'

function transfer(o: { files?: { type: string }[]; data?: Record<string, string>; types?: string[] }): DataTransfer {
  return {
    files: o.files ?? [],
    items: [],
    types: o.types ?? [],
    getData: (k: string) => o.data?.[k] ?? '',
  } as unknown as DataTransfer
}

describe('image input', () => {
  it('recognises the PNG signature', () => {
    expect(isPng(new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 0]))).toBe(true)
    expect(isPng(new Uint8Array([0xff, 0xd8, 0xff, 0xe0, 0, 0, 0, 0, 0]))).toBe(false)
  })

  it('base64 matches btoa also for large buffers', () => {
    const bytes = new Uint8Array(100_000).map((_, i) => i % 256)
    let bin = ''
    bytes.forEach((b) => (bin += String.fromCharCode(b)))
    const expected = btoa(bin)
    expect(toBase64(bytes)).toBe(expected)
  })

  it('takes the first image file and ignores other files', () => {
    const img = { type: 'image/webp' }
    expect(imageFromTransfer(transfer({ files: [{ type: 'text/plain' }, img] }))).toBe(img)
    expect(imageFromTransfer(transfer({ files: [{ type: 'text/plain' }] }))).toBeNull()
    expect(imageFromTransfer(null)).toBeNull()
  })

  it('accepts data URLs from uri-list or html, not remote links', () => {
    expect(dataUrlFromTransfer(transfer({ data: { 'text/uri-list': 'data:image/png;base64,AAA' } }))).toBe('data:image/png;base64,AAA')
    expect(dataUrlFromTransfer(transfer({ data: { 'text/html': '<img alt="" src="data:image/jpeg;base64,BBB">' } }))).toBe(
      'data:image/jpeg;base64,BBB',
    )
    expect(dataUrlFromTransfer(transfer({ data: { 'text/uri-list': 'https://chatgpt.com/x.png' } }))).toBeNull()
  })

  it('highlights drops of files and links only', () => {
    expect(mayHoldImage(transfer({ types: ['Files'] }))).toBe(true)
    expect(mayHoldImage(transfer({ types: ['text/plain'] }))).toBe(false)
  })
})
