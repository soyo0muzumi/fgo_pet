import { randomUUID } from 'node:crypto'
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs'
import { createServer } from 'node:http'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { Context } from '@deepseek-ai/cordis'
import { expect, test, vi } from 'vitest'
import { WebSocketServer } from 'ws'
import { apply, Config } from '../src/index.js'

test('patrol deduplicates cited topics and Stage feedback enforces proactive backoff', async () => {
  const sandbox = mkdtempSync(join(tmpdir(), 'mash-stage-test-'))
  const data = join(sandbox, 'data')
  vi.stubEnv('FGO_PET_STAGE_ROOT', sandbox)
  const audit = vi.spyOn(console, 'info').mockImplementation(() => {})
  const roleId = 'official.mash'
  const stageProfile = {roleId, schemaVersion: '1.0', revision: 1, proactivePreferences: {mode: 'active'}}
  let proposals = 0
  let seq = 0
  let proactiveId: string | undefined
  const packet = (type: string, payload: unknown) => JSON.stringify({type, payload, id: randomUUID(),
    protocolVersion: '1.0', seq: ++seq, timestampUtc: new Date().toISOString()})
  const server = createServer(async (request, response) => {
    const body = []
    for await (const chunk of request) body.push(chunk)
    const payload = JSON.parse(Buffer.concat(body).toString() || '{}')
    let data: unknown = null
    if (request.url === '/v1/adapter/hello') data = {
      selectedProtocolVersion: '1.0', grantedTier: 'L3', activeSnapshot: {
        persona: {roleId, actions: [{id: 'nod'}, {id: 'write_journal'}]},
        relationshipProfile: stageProfile, mainChannelId: 'main:official.mash', activeLetterId: 'letter',
      },
    }
    if (request.url === '/v1/stage/propose-proactive') {
      proposals++
      proactiveId = payload.proactiveId
      data = {outcome: 'queued_cue'}
    }
    response.end(JSON.stringify({ok: true, data, error: null}))
  })
  const sockets = new WebSocketServer({server, path: '/v1/events'})
  const opened = new Promise<import('ws').WebSocket>(resolve => sockets.once('connection', resolve))
  await new Promise<void>(resolve => server.listen(0, '127.0.0.1', resolve))
  const port = (server.address() as import('node:net').AddressInfo).port
  mkdirSync(join(sandbox, 'runtime'))
  writeFileSync(join(sandbox, 'runtime', 'stage-endpoint.json'), JSON.stringify({protocolVersion: '1.0',
    baseUrl: `http://127.0.0.1:${port}`, wsUrl: `ws://127.0.0.1:${port}/v1/events`,
    token: randomUUID().replaceAll('-', '')}))
  const client = new Context()
  const search = vi.fn(async () => ({sources: [{url: 'https://example.com/a#section', title: 'Synthetic topic'}]}))
  client.provide('web', {search})
  const plugin = await client.plugin({name: 'mash-stage-integration', apply},
    Config({proactive: {mode: 'active'}, patrol: {cron: '* * * * *', topics: ['one', 'two']}, storage: {dataDir: data}}))
  const journal = join(data, roleId, 'journal.json')
  const policy = join(data, roleId, 'proactive.json')
  try {
    const socket = await opened
    await vi.waitFor(() => expect(search).toHaveBeenCalledTimes(2))
    await vi.waitFor(() => expect(Object.keys(JSON.parse(readFileSync(journal, 'utf8')).entries)).toHaveLength(1))
    const pulse = () => socket.send(packet('ambient.pulse', {roleId, trigger: 'idle_resumed', dnd: {active: false}}))
    pulse()
    await vi.waitFor(() => expect(proposals).toBe(1))
    socket.send(packet('ambient.proactive_ack', {proactiveId, outcome: 'ignored'}))
    await vi.waitFor(() => expect(JSON.parse(readFileSync(policy, 'utf8')).negative).toBe(1))
    pulse()
    await new Promise(resolve => setTimeout(resolve, 100))
    expect(proposals).toBe(1)
  } finally {
    await plugin.dispose()
    for (const socket of sockets.clients) socket.terminate()
    sockets.close()
    server.closeAllConnections()
    await new Promise<void>(resolve => server.close(() => resolve()))
    audit.mockRestore()
    vi.unstubAllEnvs()
    rmSync(sandbox, {recursive: true})
  }
}, 10000)
