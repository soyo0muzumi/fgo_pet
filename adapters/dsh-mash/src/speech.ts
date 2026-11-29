import { randomUUID } from 'node:crypto'
import { mkdir, rm, writeFile } from 'node:fs/promises'
import { dirname, join } from 'node:path'
import { safePath, type Peer } from './wire.js'

export interface MashVoiceService {
  synthesizeWav(text: string, signal: AbortSignal): Promise<Uint8Array>
}

export class Speech {
  private pending = new Map<string, AbortController>()
  interrupt(id?: string) {
    if (id) this.pending.get(id)?.abort()
    else for (const request of this.pending.values()) request.abort()
  }
  async perform(peer: Peer, roleId: string, root: string, service: MashVoiceService, text: string) {
    const speechId = randomUUID()
    const controller = new AbortController()
    this.pending.set(speechId, controller)
    const signal = AbortSignal.any([controller.signal, peer.lifetime, AbortSignal.timeout(20000)])
    const filePath = safePath(join(root, 'runtime', 'tts-cache', speechId + '.wav'))
    let delivered = false
    try {
      const bytes = Buffer.from(await service.synthesizeWav(text, signal))
      signal.throwIfAborted()
      if (bytes.length < 44 || bytes.length > 32 * 1024 * 1024 ||
          bytes.toString('ascii', 0, 4) !== 'RIFF' || bytes.toString('ascii', 8, 12) !== 'WAVE') return
      await mkdir(dirname(filePath), {recursive: true})
      await writeFile(filePath, bytes, {flag: 'wx', signal})
      await peer.command('stage.perform', {roleId, correlationId: speechId,
        speech: {speechId, format: 'wav', filePath, transcript: text, interruptible: true}}, signal)
      delivered = true
    } finally {
      this.pending.delete(speechId)
      if (!delivered) await rm(filePath, {force: true})
    }
  }
}
