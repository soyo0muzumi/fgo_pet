import { randomUUID } from 'node:crypto'
import { homedir } from 'node:os'
import { join } from 'node:path'
import { setTimeout as delay } from 'node:timers/promises'
import type { Context } from '@deepseek-ai/cordis'
import type { Agent, AgentHandle } from '@deepseek-ai/dsh-agent'
import type {} from '@deepseek-ai/dsh-compaction'
import type {} from '@deepseek-ai/dsh-agent-default-model'
import type {} from '@deepseek-ai/dsh-system-prompt'
import type {} from '@deepseek-ai/dsh-web'
import type {} from '@deepseek-ai/dsh-settings'
import type {} from '@deepseek-ai/dsh-user-approval'
import { MessageId } from '@deepseek-ai/dsh-llm/brand'
import type { ContentBlock } from '@deepseek-ai/dsh-llm'
import { SessionId, type TurnEndReason } from '@deepseek-ai/dsh-session/types'
import { attachments } from './attachments.js'
import { Approvals, toolReceipt, type RunIdentity } from './approvals.js'
import { Config, type MashPluginConfig } from './config.js'
import { Desk, topicId } from './desk.js'
import { Questions } from './questions.js'
import { Schedule } from './schedule.js'
import { Speech, type MashVoiceService } from './speech.js'
import { prompt, requiredId, State, string } from './state.js'
import { audit, discovery, Fault, parseFrame, Peer, stageRoot, timestamp, version, type Frame } from './wire.js'

export { Config }
export const name = 'dsh-mash'
export const inject = ['agents', 'systemPrompt', 'tools', 'approval', 'attachments', 'agentDefaultModel', 'userQuestions']
export type { MashVoiceService }

type Fields = Record<string, unknown>
type Snapshot = {
  persona: Fields; relationshipProfile?: Fields; mainChannelId: string; activeLetterId: string
}
type Run = {
  id: RunIdentity; peer: Peer; controller: AbortController; sequence: Promise<unknown>; text: string; finalText: string;
  calls: Map<string, {name: string; args: string}>; receipts: Fields[]; end?: TurnEndReason; agent?: Agent
}
type Channel = {role: string; letter: string; peer: Peer; handle: AgentHandle}
type Proactive = {day: string; spoken: number; negative: number; last: number; id?: string; expires?: number; topicRef?: string}
const rpcRequests = new Set(['letter.tear', 'letter.history.list', 'letter.history.get', 'letter.history.continue',
  'letter.history.delete', 'journal.memo.corrected', 'journal.memo.deleted'])
const modeOrder = ['off', 'gentle', 'active']
const localDay = (date: Date) => `${date.getFullYear()}-${date.getMonth() + 1}-${date.getDate()}`

export function apply(ctx: Context, config: MashPluginConfig) {
  const mash = new Mash(ctx, config)
  ctx.effect(() => {
    const connection = mash.run().catch(error => audit('adapter', 'failed', undefined, error))
    return async () => { mash.stop(); await connection }
  })
  ctx.inject(['settings'], child => child.effect(() => child.settings.configure({auto: false}, ctx.fiber)))
  // Loader dispatches this host event only to the affected plugin fiber.
  const onUpdate = ctx.on as (name: 'loader/volatile-update', callback: (paths: readonly (readonly string[])[]) => void) => () => void
  onUpdate.call(ctx, 'loader/volatile-update', paths => mash.refresh(paths))
}

class Mash {
  private readonly root = stageRoot()
  private readonly stopSignal = new AbortController()
  private readonly approvals = new Approvals()
  private readonly questions = new Questions()
  private readonly speech = new Speech()
  private readonly state: State
  private readonly desk: Desk
  private readonly schedule: Schedule
  private connection?: AbortController
  private peer?: Peer
  private persona: Fields = {}
  private profile: Fields = {}
  private role?: string
  private current?: Run
  private channel?: Channel
  private pulsePending = false
  private proposedSpeech?: {id: string; text: string}
  private scheduling?: AbortController
  private tasks = new Set<Promise<unknown>>()
  constructor(private ctx: Context, private config: MashPluginConfig) {
    const data = config.storage.dataDir || join(process.env.DSH_HOME || join(homedir(), '.dsh'), 'mash-data')
    this.state = new State(data, config.storage.maxArchivedLettersPerRole.get())
    this.role = this.state.load('_mash', 'active-role', {roleId: 'official.mash'}).roleId
    this.desk = new Desk(this.state, () => this.persona)
    this.schedule = new Schedule(this.state, config, () => this.role, (kind, role, day) => this.job(kind, role, day))
  }
  stop() { this.stopSignal.abort(); this.connection?.abort(); this.stopSchedule() }
  refresh(paths: readonly (readonly string[])[]) {
    this.state.maxArchived = this.config.storage.maxArchivedLettersPerRole.get()
    if (paths.some(([key]) => key === 'patrol')) {
      this.stopSchedule()
      this.startSchedule(false)
    }
    if (paths.some(([key]) => key === 'stageEndpointOverride' || key === 'voice')) this.connection?.abort()
    audit('adapter.config', 'updated')
  }
  private startSchedule(catchUp: boolean) {
    this.scheduling ??= new AbortController()
    this.schedule.start(catchUp)
  }
  private stopSchedule() {
    this.scheduling?.abort()
    this.scheduling = undefined
    this.schedule.stop()
  }
  private spawn(task: Promise<unknown>, stage: string) {
    this.tasks.add(task)
    void task.catch(error => audit(stage, 'failed', undefined, error)).finally(() => this.tasks.delete(task))
  }
  private voice() {
    const key = this.config.voice.preferPluginService.get()
    if (!key || this.config.voice.ttsMode.get() === 'off') return undefined
    const value = (this.ctx as unknown as Record<string, unknown>)[key] as MashVoiceService | undefined
    return value && typeof value.synthesizeWav === 'function' ? value : undefined
  }
  async run() {
    this.startSchedule(true)
    let retry = 250
    while (!this.stopSignal.signal.aborted) {
      try {
        await this.connect(() => { retry = 250 })
      } catch (error) {
        audit('stage.connection', 'retry', undefined, error)
      }
      await delay(retry, undefined, {signal: this.stopSignal.signal}).catch(() => {})
      retry = Math.min(4000, retry * 2)
    }
  }
  private async connect(connected: () => void) {
    const file = this.config.stageEndpointOverride.get() || join(this.root, 'runtime', 'stage-endpoint.json')
    const endpoint = discovery(file)
    const controller = this.connection = new AbortController()
    const peer = new Peer(endpoint, controller.signal)
    const hello = await peer.request<{activeSnapshot: Snapshot; selectedProtocolVersion: string; grantedTier: string}>(
      'POST', '/v1/adapter/hello', {
        adapterId: name, adapterName: 'DeepSeek Harness Companion', adapterVersion: '0.1.0', harnessKind: 'dsh',
        supportedProtocolVersions: [version], adapterTier: 'L3', settingsUrl: 'http://127.0.0.1:3080/settings',
        workbenchUrl: 'http://127.0.0.1:3080/', capabilities: {
          stageControl: true, streamingChat: true, attachments: true, tearCompaction: true,
          letterHistory: {search: true, continue: true}, relationshipProfileSync: true,
          memoCorrection: true, proactiveSchedule: true, approvalBridge: true,
          voice: {tts: !!this.voice(), stt: false, realtimeDuplex: false, bargeIn: false},
        },
      })
    if (hello.selectedProtocolVersion !== version || hello.grantedTier !== 'L3') throw new Fault('STAGE_NEGOTIATION_FAILED')
    const snapshot = hello.activeSnapshot
    this.activate(snapshot.persona, snapshot.mainChannelId, snapshot.activeLetterId)
    this.profile = snapshot.relationshipProfile ?? {}
    const socket = peer.socket()
    const closed = new Promise<void>(resolve => socket.once('close', () => resolve()))
    socket.on('error', () => socket.terminate())
    const terminate = () => socket.terminate()
    controller.signal.addEventListener('abort', terminate, {once: true})
    if (controller.signal.aborted) terminate()
    let receivedPong = true
    socket.on('pong', () => { receivedPong = true })
    const watcher = setInterval(() => {
      try {
        const next = discovery(file)
        if (next.token !== endpoint.token || next.wsUrl !== endpoint.wsUrl) terminate()
      } catch { terminate() }
    }, 500)
    const heartbeat = setInterval(() => {
      if (!receivedPong) terminate()
      else if (socket.readyState === socket.OPEN) { receivedPong = false; socket.ping() }
    }, 15000)
    socket.on('open', () => {
      this.peer = peer
      connected()
      audit('stage.handshake', 'accepted')
      this.spawn(this.desk.snapshot(peer, this.role!), 'journal.snapshot')
      this.startSchedule(true)
    })
    socket.on('message', (data, binary) => {
      if (binary) return
      let frame: Frame
      try { frame = parseFrame(data.toString()) }
      catch (error) { audit('stage.event', 'rejected', undefined, error); return }
      audit('stage.event', 'received', frame.id)
      this.spawn(this.receive(peer, frame).then(result => {
        if (rpcRequests.has(frame.type) || frame.type.startsWith('voice.')) {
          peer.reply(socket, frame, result)
          audit('stage.receipt', 'sent', frame.id)
        }
      }, error => {
        if (rpcRequests.has(frame.type) || frame.type.startsWith('voice.')) peer.reply(socket, frame, null, error)
        audit('stage.event', 'rejected', frame.id, error)
      }), 'stage.dispatch')
    })
    try { await closed }
    finally {
      clearInterval(watcher)
      clearInterval(heartbeat)
      controller.abort()
      this.peer = undefined
      this.approvals.denyAll()
      this.speech.interrupt()
      this.cancelTurn()
      this.proposedSpeech = undefined
      const channel = this.channel
      this.channel = undefined
      await Promise.allSettled([...this.tasks, ...(channel ? [channel.handle.dispose()] : [])])
      audit('stage.connection', 'closed')
    }
  }
  private activate(persona: Fields, channel: string, letter: string) {
    const role = requiredId(persona.roleId)
    this.state.bootstrap(role, channel, letter)
    if (role !== this.role) this.stopSchedule()
    this.role = role
    this.state.save('_mash', 'active-role', {roleId: role})
    this.persona = persona
  }
  private cancelTurn() {
    this.current?.controller.abort()
    this.current?.agent?.cancel({kind: 'user'})
    this.speech.interrupt()
    this.approvals.denyAll()
    this.questions.cancelAll()
  }
  private async receive(peer: Peer, frame: Frame): Promise<unknown> {
    const {type, payload, id} = frame
    const roleId = requiredId(payload.roleId ?? this.role)
    const request = {...payload, roleId}
    if (type === 'persona.sync') {
      if (roleId !== this.role) {
        this.cancelTurn()
        this.retire(false)
        this.activate(payload, 'main:' + roleId, 'ltr_initial:' + roleId)
        this.profile = {}
        this.spawn(this.desk.snapshot(peer, roleId), 'journal.snapshot')
        this.startSchedule(true)
      } else this.persona = payload
      return null
    }
    if (roleId !== this.role) throw new Fault('ROLE_SWITCH_BLOCKED')
    if (type === 'profile.sync') {
      if (payload.schemaVersion !== version || typeof payload.revision !== 'number') throw new Fault('INVALID_REQUEST')
      if (payload.revision >= Number(this.profile.revision ?? 0)) this.profile = payload
      return null
    }
    if (type === 'letter.history.list') return this.state.list(request)
    if (type === 'letter.history.get') return this.state.get(request)
    if (type === 'letter.tear' || type === 'letter.history.continue' || type === 'letter.history.delete') {
      if (this.current) throw new Fault('ROLE_SWITCH_BLOCKED')
      const receipt = this.state.letter(type, request, id)
      if (type !== 'letter.history.delete' || receipt.newActiveLetter) this.retire(type === 'letter.tear')
      return receipt
    }
    if (type === 'journal.memo.corrected' || type === 'journal.memo.deleted') {
      const receipt = this.state.memo(type, request)
      this.spawn(this.desk.snapshot(peer, roleId), 'journal.snapshot')
      return receipt
    }
    if (type === 'letter.send') { this.startTurn(peer, request); return null }
    if (type === 'letter.stop') {
      const run = this.current
      if (run && run.id.letterId === payload.letterId && (!payload.runId || payload.runId === run.id.runId)) this.cancelTurn()
    }
    if (type === 'interaction.decide_approval') return this.approvals.decide(payload)
    if (type === 'speech.interrupted') this.speech.interrupt(requiredId(payload.speechId))
    if (type === 'ambient.pulse') this.spawn(this.pulse(peer, roleId, payload), 'proactive.pulse')
    if (type === 'ambient.proactive_ack') this.feedback(roleId, payload)
    if (type === 'interaction.answer_ask') return this.questions.answer(payload)
    if (type.startsWith('voice.')) throw new Fault('CAPABILITY_NOT_SUPPORTED')
    return null
  }
  private retire(compact: boolean) {
    this.speech.interrupt()
    const channel = this.channel
    this.channel = undefined
    if (!channel) return
    this.spawn((async () => {
      try {
        const compaction = channel.handle.agent.ctx.get('compaction') ?? this.ctx.get('compaction')
        if (compact && compaction) {
          await channel.handle.agent.whenIdle()
          const signal = AbortSignal.any([channel.peer.lifetime, AbortSignal.timeout(12000)])
          const result = await compaction.compactNow(channel.handle.agent, signal)
          audit('harness.compaction', result ? 'committed' : 'no_range')
        } else if (compact) {
          audit('harness.compaction', 'using_letter_continuity')
        }
      } finally { await channel.handle.dispose() }
    })(), 'harness.retire')
  }
  private startTurn(peer: Peer, request: Fields & {roleId: string}) {
    if (this.current) throw new Fault('ROLE_SWITCH_BLOCKED')
    const letterId = requiredId(request.letterId)
    const messageId = requiredId(request.clientMessageId)
    const letter = this.state.active(request)
    if (letter.turns.some(turn => turn.turnId === messageId)) return
    const text = string(request.text).trim()
    if (!text || request.modality !== 'text' ||
        (request.attachments != null && !Array.isArray(request.attachments))) throw new Fault('CAPABILITY_NOT_SUPPORTED')
    this.speech.interrupt()
    const run: Run = {id: {roleId: request.roleId, letterId, messageId, runId: randomUUID()}, peer,
      controller: new AbortController(), sequence: Promise.resolve(), text: '', finalText: '', calls: new Map(), receipts: []}
    this.current = run
    this.spawn(this.turn(run, request, text), 'harness.turn')
  }
  private async turn(run: Run, request: Fields & {roleId: string}, text: string) {
    const {id, peer} = run
    const signal = AbortSignal.any([run.controller.signal, peer.lifetime, AbortSignal.timeout(180000)])
    const cancel = () => { run.agent?.cancel({kind: 'user'}); this.approvals.denyAll() }
    signal.addEventListener('abort', cancel, {once: true})
    const send = (type: string, fields: Fields = {}) => peer.command(type, {...id, ...fields})
    try {
      await send('turn.started', {mainChannelId: request.mainChannelId})
      signal.throwIfAborted()
      if (this.channel?.letter !== id.letterId || this.channel?.role !== id.roleId) {
        this.retire(false)
        const previous = this.state.active(request)
        const context = previous.context ?? {summary: previous.preview, recent: previous.turns.slice(-8)
          .map(({role, text: content}) => ({role, text: content.slice(0, 4000)}))}
        const handle = await this.ctx.agents.create({
          sessionId: SessionId('mash-' + randomUUID()), signal,
          agentOptions: this.ctx.agentDefaultModel.currentSelection(), meta: {cwd: this.state.root},
          setup: (scope, agent) => this.compose(scope, agent, peer, id.roleId, context),
        })
        this.channel = {letter: id.letterId, role: id.roleId, peer, handle}
        audit('harness.session', 'created', id.runId)
      }
      if (id.roleId !== this.role) throw new Fault('ROLE_SWITCH_BLOCKED')
      run.agent = this.channel.handle.agent
      signal.throwIfAborted()
      const content: ContentBlock[] = [{type: 'text', text}, ...await attachments(this.ctx, this.root, request.attachments, signal)]
      const topicKey = typeof request.topicRefId === 'string' ? request.topicRefId : ''
      const topic = Object.values(this.state.journal(id.roleId).entries).find(entry => entry.id === topicKey && entry.chapter === 'topics')
      if (topic) content.push({type: 'text', text: 'Selected saved topic for context:\n' + JSON.stringify(topic)})
      run.agent.followup({id: MessageId(id.messageId), role: 'user', source: {kind: 'user'}, content})
      await run.agent.whenIdle()
      await run.sequence
      signal.throwIfAborted()
      let finalText = run.finalText.trim()
      if (run.end?.kind !== 'completed' || !finalText) {
        const reason = run.end?.kind === 'error' && /^[A-Z0-9_]+$/.test(run.end.error.code) ? run.end.error.code : undefined

        audit('harness.turn', run.end?.kind ?? 'unobserved', id.runId, reason ? new Fault(reason) : undefined)
        throw new Fault('HARNESS_TURN_FAILED')
      }
      if (!run.text) await send('turn.delta', {channel: 'text', delta: finalText})
      this.state.record(request, id.messageId, text, finalText, run.receipts)
      // Release the turn before the Stage can immediately request a tear.
      this.current = undefined
      await send('turn.completed', {finalText, modality: 'text'})
      const voice = this.voice()
      if (voice && this.config.voice.ttsMode.get() === 'all_replies' && !this.current) {
        this.spawn(this.speech.perform(peer, id.roleId, this.root, voice, finalText), 'speech.reply')
      }
      audit('harness.turn', 'completed', id.runId)
    } catch (error) {
      if (!peer.lifetime.aborted) {
        const errorCode = signal.aborted ? 'TURN_CANCELLED' : error instanceof Fault ? error.code : 'HARNESS_TURN_FAILED'
        await send('turn.failed', {errorCode, userMessage: signal.aborted ? '已停笔' : 'DeepSeek Harness 未能完成这封信。',
          retryable: !signal.aborted}).catch(() => {})
      }

      audit('harness.turn', 'failed', id.runId, error)
    } finally {
      signal.removeEventListener('abort', cancel)
      if (this.current === run) this.current = undefined
    }
  }
  private compose(scope: Context, agent: Agent, peer: Peer, role: string, continuity: unknown) {
    scope.systemPrompt.section({name: 'mash-stage', order: -100, interpolate: false,
      text: () => prompt(this.persona, this.profile, this.state.journal(role).corrections, continuity)})
    // Stage letters have desk tools and web lookup. General workspace actions stay in the native workbench.
    scope.tools.restrict({allow: []})
    this.desk.register(scope, peer, role, async (args, signal) => {
      const run = this.current
      if (!run || run.agent !== agent) return false
      const answer = await this.approvals.ask(peer, run.id, '完成含未完成步骤的待办',
        '此待办含未完成步骤。确认后将按当前 ETag 完成。', JSON.stringify(args), signal)
      return answer === 'allowed-once'
    })
    scope.tools.register({
      name: 'ask_user_question', description: 'Ask the user a clarifying question in the Stage letter.',
      parameters: {type: 'object', properties: {question: {type: 'string'}}, required: ['question'], additionalProperties: false},
      output: {schema: {type: 'object'}, render: (_args, answer) => [{type: 'text', text: JSON.stringify(answer)}]},
      execute: (args, execution) => scope.userQuestions.ask({
        agent, signal: execution.signal, questions: [{id: 'question', question: string((args as Fields).question, 4000)}],
      }),
    })
    scope.on('user-questions/request', (request, next) => {
      if (request.agent !== agent) return next()
      const run = this.current
      if (!run || run.agent !== agent) throw new Fault('ASK_EXPIRED')
      return this.questions.ask(peer, run.id, request.questions, request.signal ?? run.controller.signal)
    }, true)
    scope.on('approval/request', async (request, next) => {
      if (request.agent !== agent) return next()
      const run = this.current
      const call = request.callId ? run?.calls.get(request.callId) : undefined
      if (!run || run.agent !== agent || !call || call.name !== request.toolName) return 'rejected'
      return this.approvals.ask(peer, run.id, request.toolName, request.reason ?? 'DeepSeek Harness 请求审批',
        call.args, request.signal ?? run.controller.signal)
    }, true)
    scope.on('agent/assistant-stream', ({agent: subject, frame}) => {
      const run = this.current
      if (subject !== agent || !run || run.agent !== agent || frame.type !== 'chunk' || frame.chunk.type !== 'text-delta') return
      const delta = frame.chunk.text
      run.text += delta
      this.enqueue(run, 'turn.delta', {channel: 'text', delta})
    })
    scope.on('session/event', (session, event) => {
      const run = this.current
      if (session.id !== agent.id || !run || run.agent !== agent) return
      if (event.type === 'tool/call') run.calls.set(event.data.callId, {name: event.data.name, args: event.data.arguments})
      if (event.type === 'tool/result') {
        const result = event.data.message
        const call = run.calls.get(result.toolCallId)
        const receipt = call && toolReceipt(call.name, result.toolCallId, result.isError === true)
        if (receipt) { run.receipts.push(receipt); this.enqueue(run, 'turn.tool', receipt) }
      }
      if (event.type === 'assistant/message') {
        const text = event.data.message.content.flatMap(block => block.type === 'text' ? [block.text] : []).join('')
        if (text) run.finalText = text
      }
      if (event.type === 'turn/end') run.end = event.data.reason
    })
  }
  private enqueue(run: Run, action: string, payload: Fields) {
    run.sequence = run.sequence.then(() => {
      if (!run.controller.signal.aborted) return run.peer.command(action, {...run.id, ...payload})
    }).catch(error => {
      if (!run.controller.signal.aborted) audit('stage.turn_event', 'failed', run.id.runId, error)
    })
  }
  private async job(kind: 'patrol' | 'diary', roleId: string, day: string) {
    const local = this.scheduling?.signal
    if (!local || local.aborted || roleId !== this.role || !this.config.patrol.enabled.get()) return false
    const signal = AbortSignal.any([local, this.stopSignal.signal, AbortSignal.timeout(120000)])
    const peer = this.peer
    if (kind === 'diary') {
      const kept = this.state.load<{letters: Record<string, {turns: {role: string; createdAtUtc: string}[]}>}>(roleId, 'letters', {letters: {}})
      const count = Object.values(kept.letters).flatMap(letter => letter.turns).filter(turn =>
        turn.role === 'user' && localDay(new Date(turn.createdAtUtc)) === localDay(new Date())).length
      const focus = await peer?.request<{todayMinutes?: number}>('GET', '/v1/focus/state', undefined, signal).catch(() => undefined)
      signal.throwIfAborted()
      this.desk.upsert(roleId, {id: 'diary_' + day, roleId, chapter: 'diary', title: day + ' 共同日记',
        bodyMarkdown: `今天写下了 ${count} 轮信笺${typeof focus?.todayMinutes === 'number' ? `，共同专注 ${focus.todayMinutes} 分钟` : ''}。`,
        createdAtUtc: timestamp(), updatedAtUtc: timestamp()})
    } else {
      if (!this.config.patrol.topics.get().length) return true
      if (!this.ctx.web) throw new Fault('WEB_PROVIDER_UNAVAILABLE')
      let written = 0
      const entries = this.state.journal(roleId).entries
      for (const configured of this.config.patrol.topics.get()) {
        const query = configured.trim().slice(0, 500)
        if (!query) continue
        const result = await this.ctx.web.search({query, maxResults: 3}, signal)
        signal.throwIfAborted()
        for (const source of result.sources) {
          let parsed: URL
          try { parsed = new URL(source.url) } catch { continue }
          if (!['https:', 'http:'].includes(parsed.protocol) || parsed.username || parsed.password) continue
          parsed.hash = ''
          const url = parsed.toString()
          const id = topicId(url)
          if (Object.hasOwn(entries, id)) continue
          const at = timestamp()
          const title = string(source.title || parsed.hostname, 200)
          this.desk.upsert(roleId, {id, roleId, chapter: 'topics', title, bodyMarkdown: string(source.snippet || title, 4000),
            source: {platform: 'web', title, url, capturedAtUtc: at}, createdAtUtc: at, updatedAtUtc: at})
          entries[id] = {}
          written++
        }
      }
      if (written && peer && this.hasAction('write_journal')) {
        await peer.command('stage.perform', {roleId, correlationId: randomUUID(), actionId: 'write_journal'}, signal).catch(() => {})
      }
    }
    if (peer && roleId === this.role) await this.desk.snapshot(peer, roleId).catch(() => {})
    return true
  }
  private hasAction(id: string) {
    return Array.isArray(this.persona.actions) && this.persona.actions.some(action => action?.id === id)
  }
  private proactive(role: string, now: number): Proactive {
    const day = localDay(new Date(now))
    const value = this.state.load<Proactive>(role, 'proactive', {day, spoken: 0, negative: 0, last: 0})
    return value.day === day ? value : {...value, day, spoken: 0}
  }
  private async pulse(peer: Peer, roleId: string, payload: Fields) {
    const trigger = payload.trigger
    if (trigger !== 'focus_done' && trigger !== 'idle_resumed' && trigger !== 'cue_clicked') return
    const dnd = payload.dnd as Fields | undefined
    const stageMode = (this.profile.proactivePreferences as Fields | undefined)?.mode
    const {mode, dailyBudget, minCooldownMinutes} = this.config.proactive
    const effective = Math.min(modeOrder.indexOf(mode.get()), stageMode == null ? 1 : modeOrder.indexOf(String(stageMode)))
    if (this.pulsePending || effective <= 0 || !dailyBudget.get() || trigger === 'cue_clicked') return
    const now = Date.now()
    const gate = this.proactive(roleId, now)
    if (gate.spoken >= dailyBudget.get() || (gate.expires ?? 0) > now ||
        now - gate.last < minCooldownMinutes.get() * 60_000 * 2 ** Math.min(4, gate.negative)) return
    this.pulsePending = true
    try {
      if (trigger === 'focus_done' && !dnd?.active && this.hasAction('nod')) {
        await peer.command('stage.perform', {roleId, correlationId: randomUUID(), actionId: 'nod'}).catch(() => {})
      }
      if (effective < 2 && trigger !== 'focus_done') return
      const latest = Object.values(this.state.journal(roleId).entries).filter(entry =>
        entry.chapter === 'topics' && entry.id !== gate.topicRef).sort((a, b) => String(b.createdAtUtc).localeCompare(String(a.createdAtUtc)))[0]
      const proactiveId = randomUUID()
      const text = latest ? '有一个你可能感兴趣的新话题，要看看吗？' : trigger === 'focus_done' ? '专注辛苦了，休息一下吧。' : '欢迎回来。'
      const topicRefId = latest?.id
      if (this.voice()) this.proposedSpeech = {id: proactiveId, text}
      this.state.save(roleId, 'proactive', {...gate, id: proactiveId, expires: now + 1800_000, topicRef: topicRefId})
      try {
        const result = await peer.command<{outcome: string}>('stage.propose_proactive', {roleId, proactiveId,
          ttlSeconds: 1800, urgency: 'normal', text, topicRefId,
          ...(this.hasAction('greet_proactive') ? {actionId: 'greet_proactive'} : {})})
        if (result?.outcome === 'spoken') this.feedback(roleId, {proactiveId, outcome: 'spoken'})
      } catch (error) {
        const latestGate = this.proactive(roleId, Date.now())
        if (latestGate.id === proactiveId) this.state.save(roleId, 'proactive', {...latestGate, id: undefined, expires: undefined})
        throw error
      }
    } finally { this.pulsePending = false }
  }
  private feedback(role: string, payload: Fields) {
    const now = Date.now()
    const gate = this.proactive(role, now)
    if (!gate.id || payload.proactiveId !== gate.id || payload.outcome === 'queued_cue') return
    if (payload.outcome !== 'spoken' && payload.outcome !== 'ignored' && payload.outcome !== 'expired') return
    const spoken = payload.outcome === 'spoken'
    const pending = this.proposedSpeech
    const text = pending && pending.id === gate.id ? pending.text : undefined
    if (text) this.proposedSpeech = undefined
    this.state.save(role, 'proactive', {...gate, spoken: gate.spoken + Number(spoken), negative: spoken ? 0 : gate.negative + 1,
      last: now, id: undefined, expires: undefined})
    const voice = this.voice()
    if (spoken && voice && this.peer && text) this.spawn(this.speech.perform(this.peer, role, this.root, voice, text), 'speech.proactive')
  }
}
