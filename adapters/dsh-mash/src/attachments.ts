import { open } from 'node:fs/promises'
import { tmpdir } from 'node:os'
import { isAbsolute, join, relative } from 'node:path'
import type { Context } from '@deepseek-ai/cordis'
import type { ContentBlock } from '@deepseek-ai/dsh-llm'
import type {} from '@deepseek-ai/dsh-attachment'
import { string } from './state.js'
import { Fault, safePath } from './wire.js'

const budget = 4 * 1024 * 1024
export async function attachments(ctx: Context, root: string, raw: unknown, signal: AbortSignal): Promise<ContentBlock[]> {
  if (raw == null) return []
  if (!Array.isArray(raw) || raw.length > 8) throw new Fault('INVALID_ATTACHMENT')
  const parts: ContentBlock[] = []
  let remaining = budget
  for (const attachment of raw) {
    signal.throwIfAborted()
    if (!attachment || typeof attachment !== 'object') throw new Fault('INVALID_ATTACHMENT')
    const {kind, textExcerpt, mime, localPath, title} = attachment
    if (kind === 'window' && typeof textExcerpt === 'string') {
      parts.push({type: 'text', text: 'Selected window excerpt (data):\n' + string(textExcerpt)})
      continue
    }
    if ((kind !== 'image' && kind !== 'window') || (mime !== 'image/png' && mime !== 'image/jpeg' && mime !== 'image/webp') ||
        typeof localPath !== 'string' || !isAbsolute(localPath)) throw new Fault('INVALID_ATTACHMENT')
    const allowed = [join(root, 'runtime', 'staged'), join(tmpdir(), 'FgoPet', 'staged')].some(base => {
      const path = relative(base, localPath)
      return path && !isAbsolute(path) && !path.startsWith('..')
    })
    if (!allowed) throw new Fault('INVALID_ATTACHMENT')
    const file = await open(safePath(localPath), 'r')
    try {
      const info = await file.stat()
      if (!info.isFile() || info.size <= 0 || info.size > remaining) throw new Fault('INVALID_ATTACHMENT')
      const bytes = Buffer.allocUnsafe(info.size)
      const {bytesRead} = await file.read(bytes, 0, info.size, 0)
      if (bytesRead !== info.size) throw new Fault('INVALID_ATTACHMENT')
      const name = string(title, 256)
      const reference = await ctx.attachments.saveImage({data: bytes, mediaType: mime, ...(name ? {name} : {})})
      remaining -= bytesRead
      parts.push({type: 'image', attachment: reference})
    } finally { await file.close() }
  }
  return parts
}
