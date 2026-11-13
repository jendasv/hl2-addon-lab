/**
 * Getting a generated image into the app: Ctrl+V, drag & drop, "paste from clipboard" button.
 * The host accepts PNG only (`image.save`); PNG is passed byte-exact, other formats are converted via canvas.
 */

/** Thrown when the pasted / dropped content holds no usable image (`code` = locale key `paste.error.<code>`). */
export class ImageInputError extends Error {
  readonly code: string
  constructor(code: string) {
    super(code)
    this.code = code
  }
}

export function isImageType(type: string): boolean {
  return type.startsWith('image/')
}

/** First image file of a paste / drop (`DataTransfer`), or null. */
export function imageFromTransfer(dt: DataTransfer | null): Blob | null {
  if (!dt) return null
  for (const f of Array.from(dt.files)) if (isImageType(f.type)) return f
  for (const item of Array.from(dt.items ?? [])) {
    if (item.kind === 'file' && isImageType(item.type)) {
      const f = item.getAsFile()
      if (f) return f
    }
  }
  return null
}

/** `data:image/...` URL dragged from a page (remote URLs cannot be read because of CORS). */
export function dataUrlFromTransfer(dt: DataTransfer | null): string | null {
  if (!dt) return null
  const uri = dt.getData('text/uri-list') || dt.getData('text/plain')
  if (uri.startsWith('data:image/')) return uri.trim()
  const html = dt.getData('text/html')
  const m = /<img[^>]+src="(data:image\/[^"]+)"/i.exec(html)
  return m ? m[1]! : null
}

/** Whether a drag carries something that may be an image (to show the drop highlight). */
export function mayHoldImage(dt: DataTransfer | null): boolean {
  if (!dt) return false
  return Array.from(dt.types).some((t) => t === 'Files' || t === 'text/uri-list' || t === 'text/html')
}

/** Reads the clipboard via the async Clipboard API (needs the permission the host grants to its own UI). */
export async function imageFromClipboard(): Promise<Blob> {
  if (!navigator.clipboard?.read) throw new ImageInputError('unsupported')
  let items: ClipboardItems
  try {
    items = await navigator.clipboard.read()
  } catch {
    throw new ImageInputError('denied')
  }
  for (const item of items) {
    const type = item.types.find(isImageType)
    if (type) return item.getType(type)
  }
  throw new ImageInputError('noImage')
}

const PNG_SIGNATURE = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]

export function isPng(bytes: Uint8Array): boolean {
  return bytes.length > 8 && PNG_SIGNATURE.every((b, i) => bytes[i] === b)
}

export function toBase64(bytes: Uint8Array): string {
  let s = ''
  const chunk = 0x8000
  for (let i = 0; i < bytes.length; i += chunk) s += String.fromCharCode(...bytes.subarray(i, i + chunk))
  return btoa(s)
}

async function convertToPng(blob: Blob): Promise<Uint8Array> {
  let bitmap: ImageBitmap
  try {
    bitmap = await createImageBitmap(blob)
  } catch {
    throw new ImageInputError('notImage')
  }
  const canvas = document.createElement('canvas')
  canvas.width = bitmap.width
  canvas.height = bitmap.height
  canvas.getContext('2d')!.drawImage(bitmap, 0, 0)
  bitmap.close()
  const png = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, 'image/png'))
  if (!png) throw new ImageInputError('notImage')
  return new Uint8Array(await png.arrayBuffer())
}

/** PNG bytes as base64 for `image.save`. */
export async function pngBase64(blob: Blob): Promise<string> {
  const bytes = new Uint8Array(await blob.arrayBuffer())
  return toBase64(isPng(bytes) ? bytes : await convertToPng(blob))
}

export async function blobFromDataUrl(url: string): Promise<Blob> {
  return (await fetch(url)).blob()
}
