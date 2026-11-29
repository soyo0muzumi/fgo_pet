import { createHash } from 'node:crypto'
import { lstatSync, readFileSync } from 'node:fs'
import { dirname, isAbsolute, join } from 'node:path'
import WebSocket from 'ws'

const limit = 1024 * 1024
export const version = '1.0'
export const timestamp = () => new Date().toISOString()

export class Fault extends Error {
  constructor(readonly code: string, readonly retryable = false, readonly data: unknown = null) { super(code) }
}
export function audit(stage: string, result: string, id?: string, error?: unknown) {
  const code = error instanceof Fault && /^[A-Z][A-Z0-9_]{0,63}$/.test(error.code) ? error.code : 'OPERATION_FAILED'
  console.info(JSON.stringify({timestampUtc: timestamp(), stage, result,
    ...(id ? {request: createHash('sha256').update(id).digest('hex').slice(0, 16)} : {}),
    ...(error ? {code} : {})}))
}
export function safePath(path: string) {
  if (!isAbsolute(path) || path.split(/[\\/]/).includes('..')) throw new Fault('INVALID_LOCAL_PATH')
  for (let current = path; ; current = dirname(current)) {
    try {
      if (lstatSync(current).isSymbolicLink()) throw new Fault('INVALID_LOCAL_PATH')
    } catch (error) {
      if ((error as NodeJS.ErrnoException).code !== 'ENOENT') throw error
    }
    if (current === dirname(current)) return path
  }
}

export function stageRoot() {
  const root = process.env.FGO_PET_STAGE_ROOT ||
    (process.env.LOCALAPPDATA ? join(process.env.LOCALAPPDATA, 'FgoPet') : '')
  return safePath(root)
}

interface Endpoint { protocolVersion: string; baseUrl: string; wsUrl: string; token: string }
export interface Frame { id: string; type: string; protocolVersion: string; payload: Record<string, unknown> }
export const validId = (id: unknown): id is string => typeof id === 'string' && /^[a-zA-Z0-9_.:\-]{1,128}$/.test(id)

export function discovery(path: string): Endpoint {
  safePath(path)
  if (lstatSync(path).size > 16384) throw new Fault('INVALID_LOCAL_ENDPOINT')
  const value: Endpoint = JSON.parse(readFileSync(path, 'utf8').replace(/^\uFEFF/, ''))
  const match = /^http:\/\/127\.0\.0\.1:([1-9][0-9]{0,4})$/.exec(value.baseUrl)
  if (value.protocolVersion !== version || !match || Number(match[1]) > 65535 ||
      value.wsUrl !== `ws://127.0.0.1:${match[1]}/v1/events` ||
      typeof value.token !== 'string' || !/^[A-Za-z0-9_=-]{32,256}$/.test(value.token)) {
    throw new Fault('INVALID_LOCAL_ENDPOINT')
  }
  return value
}

export class Peer {
  private sequence = 0
  constructor(readonly endpoint: Endpoint, readonly lifetime: AbortSignal) {}
  headers() { return {Authorization: 'Bearer ' + this.endpoint.token} }
  async request<T = unknown>(method: string, path: string, payload?: unknown, signal?: AbortSignal): Promise<T> {
    if (!path.startsWith('/v1/')) throw new Fault('INVALID_REQUEST')
    const body = payload === undefined ? undefined : JSON.stringify(payload)
    if (body && Buffer.byteLength(body) > limit) throw new Fault('PAYLOAD_TOO_LARGE')
    const response = await fetch(this.endpoint.baseUrl + path, {
      method, body, headers: {...this.headers(), 'Content-Type': 'application/json'}, redirect: 'error',
      signal: AbortSignal.any([this.lifetime, AbortSignal.timeout(10000), ...(signal ? [signal] : [])]),
    })
    if (!response.body) throw new Fault('STAGE_RPC_FAILED')
    const chunks: Buffer[] = []
    let size = 0
    for await (const chunk of response.body as unknown as AsyncIterable<Uint8Array>) {
      size += chunk.byteLength
      if (size > limit) throw new Fault('PAYLOAD_TOO_LARGE')
      chunks.push(Buffer.from(chunk))
    }
    const receipt = JSON.parse(Buffer.concat(chunks).toString('utf8'))
    if (receipt.ok !== true) throw new Fault(receipt.error?.code ?? 'STAGE_RPC_FAILED', receipt.error?.retryable === true, receipt.data)
    return receipt.data as T
  }
  command<T = unknown>(type: string, payload: unknown, signal?: AbortSignal) {
    const routes: Record<string, string> = {'stage.perform': '/v1/stage/perform', 'stage.propose_proactive': '/v1/stage/propose-proactive'}
    return this.request<T>('POST', routes[type] ?? '/v1/commands/' + type, payload, signal)
  }
  socket() {
    return new WebSocket(this.endpoint.wsUrl, {
      headers: this.headers(), followRedirects: false, maxPayload: limit, handshakeTimeout: 10000,
    })
  }
  reply(socket: WebSocket, frame: Frame, data: unknown, error?: unknown) {
    const code = error instanceof Fault ? error.code : 'ADAPTER_FAILED'
    const envelope = (payload: unknown) => JSON.stringify({id: frame.id, type: frame.type,
      protocolVersion: version, timestampUtc: timestamp(), seq: ++this.sequence, payload})
    let body = envelope({ok: !error, data: data ?? null,
      error: error ? {code, message: code, retryable: error instanceof Fault && error.retryable} : null})
    if (Buffer.byteLength(body) > limit) body = envelope({ok: false, data: null,
      error: {code: 'PAYLOAD_TOO_LARGE', message: 'PAYLOAD_TOO_LARGE', retryable: false}})
    if (socket.readyState === WebSocket.OPEN) socket.send(body)
  }
}

export function parseFrame(raw: string): Frame {
  const frame: Frame = JSON.parse(raw)
  if (frame.protocolVersion !== version || !validId(frame.id) || !validId(frame.type) ||
      !frame.payload || typeof frame.payload !== 'object' || Array.isArray(frame.payload)) throw new Fault('INVALID_REQUEST')
  return frame
}
