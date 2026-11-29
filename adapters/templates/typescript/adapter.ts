import { randomUUID } from 'node:crypto'
import { lstatSync, readFileSync } from 'node:fs'
import { dirname, isAbsolute, join } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'
import WebSocket from 'ws'

const tier = process.argv[2]
if (tier !== 'L1' && tier !== 'L2') throw new Error('Usage: node adapter.ts L1|L2')
const version = '1.0'
const maxPayload = 1024 * 1024

function discover() {
  const root = process.env.FGO_PET_STAGE_ROOT || (process.env.LOCALAPPDATA ? join(process.env.LOCALAPPDATA, 'FgoPet') : '')
  const file = join(root, 'runtime', 'stage-endpoint.json')
  if (!isAbsolute(root) || root.split(/[\\/]/).includes('..')) throw new Error('INVALID_LOCAL_PATH')
  for (let path = file; ; path = dirname(path)) {
    if (lstatSync(path).isSymbolicLink()) throw new Error('INVALID_LOCAL_PATH')
    if (path === dirname(path)) break
  }
  if (lstatSync(file).size > 16384) throw new Error('INVALID_LOCAL_ENDPOINT')
  const data = JSON.parse(readFileSync(file, 'utf8').replace(/^\uFEFF/, ''))
  const match = /^http:\/\/127\.0\.0\.1:([1-9][0-9]{0,4})$/.exec(data.baseUrl)
  if (!match || Number(match[1]) > 65535 || data.protocolVersion !== version ||
      data.wsUrl !== `ws://127.0.0.1:${match[1]}/v1/events` ||
      typeof data.token !== 'string' || !/^[A-Za-z0-9_=-]{32,256}$/.test(data.token)) throw new Error('INVALID_LOCAL_ENDPOINT')
  return data
}

async function run() {
  const endpoint = discover()
  const headers = {Authorization: 'Bearer ' + endpoint.token}
  const connection = new AbortController()
  const post = async (route: string, data: object, signal = connection.signal) => {
    const response = await fetch(endpoint.baseUrl + route, {
      method: 'POST', body: JSON.stringify(data), headers: {...headers, 'Content-Type': 'application/json'},
      redirect: 'error', signal: AbortSignal.any([connection.signal, signal, AbortSignal.timeout(10000)]),
    })
    if (!response.ok || !response.body) throw new Error('STAGE_COMMAND_FAILED')
    const reader = response.body.getReader()
    const chunks: Uint8Array[] = []
    let size = 0
    for (;;) {
      const next = await reader.read()
      if (next.done) break
      size += next.value.byteLength
      if (size > maxPayload) { await reader.cancel(); throw new Error('PAYLOAD_TOO_LARGE') }
      chunks.push(next.value)
    }
    const receipt = JSON.parse(Buffer.concat(chunks).toString('utf8'))
    if (!receipt.ok) throw new Error('STAGE_COMMAND_FAILED')
    return receipt.data
  }
  const hello = await post('/v1/adapter/hello', {
    adapterId: 'typescript-stage-template', adapterName: 'TypeScript Stage template', adapterVersion: '0.1.0',
    harnessKind: 'template', supportedProtocolVersions: [version], adapterTier: tier,
    capabilities: {stageControl: true, streamingChat: tier === 'L2', attachments: tier === 'L2', approvalBridge: tier === 'L2'},
  })
  if (hello.selectedProtocolVersion !== version || hello.grantedTier !== tier) throw new Error('NEGOTIATION_FAILED')
  const socket = new WebSocket(endpoint.wsUrl, {headers, maxPayload, followRedirects: false, handshakeTimeout: 10000})
  let active: {letterId: string; runId: string; controller: AbortController} | undefined
  let alive = true
  socket.on('pong', () => { alive = true })
  const heartbeat = setInterval(() => {
    if (!alive) socket.terminate()
    else if (socket.readyState === WebSocket.OPEN) { alive = false; socket.ping() }
  }, 15000)
  const echo = async (input: {roleId: string; letterId: string; clientMessageId: string; mainChannelId: string; text: string; attachments?: unknown}) => {
    const controller = new AbortController()
    const turn = {roleId: input.roleId, letterId: input.letterId, runId: randomUUID(), messageId: input.clientMessageId}
    active = {...turn, controller}
    const attachmentNotes = (Array.isArray(input.attachments) ? input.attachments.slice(0, 8) : [])
      .flatMap(item => [
        typeof item?.title === 'string' ? item.title.slice(0, 128) : '',
        typeof item?.textExcerpt === 'string' ? item.textExcerpt.slice(0, 512) : '',
      ]).filter(Boolean)
    const finalText = 'Echo: ' + [input.text.slice(0, 16000), ...attachmentNotes].join('\n')
    try {
      await post('/v1/commands/turn.started', {...turn, mainChannelId: input.mainChannelId})
      for (let offset = 0; offset < finalText.length; offset += 32) {
        await post('/v1/commands/turn.delta', {...turn, channel: 'text', delta: finalText.slice(offset, offset + 32)}, controller.signal)
      }
      await post('/v1/commands/turn.completed', {...turn, finalText, modality: 'text'}, controller.signal)
    } catch {
      if (controller.signal.aborted && !connection.signal.aborted) {
        await post('/v1/commands/turn.failed', {...turn, errorCode: 'TURN_CANCELLED', userMessage: 'Stopped.', retryable: false}).catch(() => {})
      }
    } finally { active = undefined }
  }
  socket.on('error', () => socket.terminate())
  socket.on('message', (value, binary) => {
    if (binary) return
    try {
      const {protocolVersion, type, payload} = JSON.parse(value.toString())
      if (protocolVersion !== version || !payload || typeof payload !== 'object') return
      if (type === 'ambient.pulse' && payload.trigger === 'focus_done') {
        void post('/v1/stage/perform', {roleId: payload.roleId, correlationId: randomUUID(), actionId: 'nod'}).catch(() => {})
      }
      if (type === 'letter.send' && tier === 'L2' && !active && typeof payload.text === 'string') void echo(payload).catch(() => {})
      if (type === 'letter.stop' && active && payload.letterId === active.letterId &&
          (!payload.runId || payload.runId === active.runId)) active.controller.abort()
      // A notification adapter can use ambient.proactive_ack here.
    } catch { /* Ignore invalid JSON without echoing Stage data. */ }
  })
  await new Promise<void>(resolve => socket.once('close', () => resolve()))
  connection.abort()
  clearInterval(heartbeat)
}
for (;;) {
  await run().catch(() => {})
  await delay(1000)
}
