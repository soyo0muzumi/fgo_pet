import { randomUUID } from 'node:crypto'
import { closeSync, fsyncSync, mkdirSync, openSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'
import { Fault, safePath, timestamp, validId } from './wire.js'

type Fields = Record<string, unknown>
type Request = Fields & {roleId: string}
type Turn = {turnId: string; role: string; text: string; modality: 'text'; createdAtUtc: string; toolReceipts?: Fields[]}
type Context = {summary: string; recent: Pick<Turn, 'role' | 'text'>[]}
type Letter = {letterId: string; title: string; preview: string; status: 'active' | 'sealed';
  updatedAtUtc: string; turnCount: number; turns: Turn[]; resumedFromLetterId?: string;
  resumedFromTitle?: string; context?: Context; contextSource?: string}
type Index = Omit<Letter, 'turns' | 'context' | 'contextSource'>
interface Receipt {
  mainChannelId?: string; sealedLetter?: Index & {turns?: Turn[]}; previouslySealedLetter?: Index & {turns?: Turn[]}
  activeLetter?: Index; newActiveLetter?: Index; deletedLetterId?: string; indexRevision: number; sourceTurnsPreview?: Turn[]
}
interface Letters {mainChannelId: string; active: string; indexRevision: number;
  letters: Record<string, Letter>; receipts: Record<string, Receipt>}
type Correction = {correctionId: string; entryId: string; action: 'correct' | 'delete';
  wrongClaim: string; correctedFact: string | null; updatedAtUtc: string}
interface Journal {entries: Record<string, Fields>; corrections: Record<string, Correction>}
export function requiredId(value: unknown): string {
  if (!validId(value)) throw new Fault('INVALID_REQUEST')
  return value
}
export function string(value: unknown, max = 16000): string {
  return typeof value === 'string' ? value.slice(0, max) : ''
}
const fresh = (letterId: string = randomUUID()): Letter => ({
  letterId, title: '新信笺', preview: '', status: 'active', turns: [], turnCount: 0, updatedAtUtc: timestamp(),
})
const index = ({turns, context, contextSource, ...rest}: Letter): Index => rest
const full = (item: Letter) => ({...index(item), turns: item.turns})
const continuity = (item: Letter): Context => ({
  summary: item.turns.slice(0, -8).slice(-8).map(turn => turn.role + ': ' + turn.text.slice(0, 200)).join('\n') || item.preview,
  recent: item.turns.slice(-8).map(({role, text}) => ({role, text: text.slice(0, 4000)})),
})

export class State {
  constructor(readonly root: string, public maxArchived: number) { safePath(root) }
  private file(role: string, name: string) {
    if (!/^[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,127}$/.test(role) || role.endsWith('.') ||
        /^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)/i.test(role)) throw new Fault('INVALID_REQUEST')
    return safePath(join(this.root, role, name + '.json'))
  }
  load<T>(role: string, name: string, fallback: T): T {
    try { return JSON.parse(readFileSync(this.file(role, name), 'utf8')) as T }
    catch (error) {
      if ((error as NodeJS.ErrnoException).code === 'ENOENT') return fallback
      throw error
    }
  }
  save(role: string, name: string, data: unknown) {
    const path = this.file(role, name)
    mkdirSync(join(this.root, role), {recursive: true})
    const temporary = path + '.' + randomUUID() + '.tmp'
    const fd = openSync(temporary, 'wx', 0o600)
    try {
      try { writeFileSync(fd, JSON.stringify(data)); fsyncSync(fd) } finally { closeSync(fd) }
      renameSync(temporary, path)
    } finally { rmSync(temporary, {force: true}) }
  }
  bootstrap(role: string, channel: string, id: string) {
    requiredId(channel)
    requiredId(id)
    const existing = this.load<Letters | null>(role, 'letters', null)
    if (existing) {
      if (existing.mainChannelId !== channel) throw new Fault('INVALID_REQUEST')
      return
    }
    this.save(role, 'letters', {mainChannelId: channel, active: id, indexRevision: 1,
      letters: {[id]: fresh(id)}, receipts: {}})
  }
  private read(request: Request) {
    const value = this.load<Letters | null>(request.roleId, 'letters', null)
    if (!value) throw new Fault('LETTER_STALE')
    if (request.mainChannelId != null && request.mainChannelId !== value.mainChannelId) throw new Fault('INVALID_REQUEST')
    return value
  }
  active(request: Request) {
    const state = this.read(request)
    if (state.active !== request.letterId) throw new Fault('LETTER_STALE')
    return state.letters[state.active]
  }
  record(request: Request, turnId: string, user: string, reply: string, toolReceipts: Fields[] = []) {
    const state = this.read(request)
    if (state.active !== request.letterId) throw new Fault('LETTER_STALE')
    const active = state.letters[state.active]
    if (active.turns.some(turn => turn.turnId === turnId)) return
    const createdAtUtc = timestamp()
    const modality = 'text' as const
    if (!active.turns.length) active.title = user.trim().replace(/\s+/g, ' ').slice(0, 70) || active.title
    active.turns.push({turnId, role: 'user', text: user, createdAtUtc, modality},
      {turnId: randomUUID(), role: 'assistant', text: reply, createdAtUtc, modality, toolReceipts})
    Object.assign(active, {preview: reply.trim().replace(/\s+/g, ' ').slice(0, 300),
      updatedAtUtc: createdAtUtc, turnCount: active.turns.length})
    state.indexRevision++
    this.save(request.roleId, 'letters', state)
  }
  list(request: Request) {
    const state = this.read(request)
    const query = string(request.query, 200).trim().toLowerCase()
    const limit = typeof request.limit === 'number' && Number.isSafeInteger(request.limit)
      ? Math.max(1, Math.min(50, request.limit)) : 20
    const all = Object.values(state.letters).filter(item => !query ||
      [item.title, item.preview, ...item.turns.map(turn => turn.text)].some(text => text.toLowerCase().includes(query)))
      .sort((a, b) => Number(b.status === 'active') - Number(a.status === 'active') ||
        b.updatedAtUtc.localeCompare(a.updatedAtUtc) || a.letterId.localeCompare(b.letterId))
    const found = request.cursor ? all.findIndex(item => item.letterId === request.cursor) : -1
    const start = request.cursor && found < 0 ? all.length : found + 1
    const items = all.slice(start, start + limit).map(index)
    return {items, indexRevision: state.indexRevision,
      nextCursor: start + limit < all.length ? items.at(-1)?.letterId : null}
  }
  get(request: Request) {
    const state = this.read(request)
    const id = requiredId(request.letterId)
    if (!Object.hasOwn(state.letters, id)) throw new Fault('LETTER_STALE')
    return full(state.letters[id])
  }
  letter(action: string, request: Request, receiptId?: string): Receipt {
    const state = this.read(request)
    const letters = state.letters
    const id = requiredId(request.letterId)
    if (receiptId && Object.hasOwn(state.receipts, receiptId)) return state.receipts[receiptId]
    if (!Object.hasOwn(letters, id)) throw new Fault('LETTER_STALE')
    if (request.expectedRevision != null && request.expectedRevision !== state.indexRevision) throw new Fault('LETTER_REVISION_CONFLICT')
    const source = letters[id]
    const active = letters[state.active]
    const response: Receipt = {indexRevision: state.indexRevision + 1}
    if (action === 'letter.history.delete') {
      delete letters[id]
      if (source === active) {
        const replacement = fresh()
        letters[replacement.letterId] = replacement
        state.active = replacement.letterId
        response.newActiveLetter = index(replacement)
      }
      for (const letter of Object.values(letters)) {
        if (letter.contextSource === id) { delete letter.context; delete letter.contextSource }
      }
      state.receipts = {}
      response.deletedLetterId = id
    } else {
      const tear = action === 'letter.tear'
      if (tear ? source !== active : source === active) throw new Fault('LETTER_STALE')
      const mode = request.mode ?? 'branch_new'
      if (mode !== 'branch_new' && mode !== 'reopen') throw new Fault('INVALID_REQUEST')
      response.mainChannelId = state.mainChannelId
      if (active.turns.length || tear) {
        active.status = 'sealed'
        active.updatedAtUtc = timestamp()
        response[tear ? 'sealedLetter' : 'previouslySealedLetter'] = full(active)
      } else delete letters[active.letterId]
      const replacement = !tear && mode === 'reopen' ? source : fresh()
      Object.assign(replacement, {status: 'active', updatedAtUtc: timestamp(), context: continuity(source), contextSource: id})
      if (!tear && mode === 'branch_new') {
        replacement.resumedFromLetterId = id
        replacement.resumedFromTitle = source.title
      }
      letters[replacement.letterId] = replacement
      state.active = replacement.letterId
      response.activeLetter = index(replacement)
      if (!tear) response.sourceTurnsPreview = source.turns.slice(-4)
    }
    const archived = Object.values(letters).filter(item => item.status === 'sealed')
      .sort((a, b) => b.updatedAtUtc.localeCompare(a.updatedAtUtc))
    for (const item of archived.slice(this.maxArchived)) {
      // A newly continued source remains available for old and new snapshots.
      if (item.letterId !== id) delete letters[item.letterId]
    }
    if (receiptId) {
      const {sourceTurnsPreview, sealedLetter, previouslySealedLetter, ...cached} = response
      const strip = ({turns, ...metadata}: Index & {turns?: Turn[]}) => metadata
      Object.defineProperty(state.receipts, receiptId, {value: {...cached,
        ...(sealedLetter ? {sealedLetter: strip(sealedLetter)} : {}),
        ...(previouslySealedLetter ? {previouslySealedLetter: strip(previouslySealedLetter)} : {}),
      }, enumerable: true, configurable: true})
      const excess = Object.keys(state.receipts).slice(0, -100)
      for (const key of excess) delete state.receipts[key]
    }
    state.indexRevision = response.indexRevision
    this.save(request.roleId, 'letters', state)
    return response
  }
  journal(role: string): Journal { return this.load(role, 'journal', {entries: {}, corrections: {}}) }
  memo(action: string, request: Request) {
    const correctionId = requiredId(request.correctionId)
    const entryId = requiredId(request.entryId)
    const deleted = action === 'journal.memo.deleted'
    const updatedAtUtc = string(deleted ? request.deletedAtUtc : request.updatedAtUtc, 64)
    const correctedFact = deleted ? null : string(request.correctedFact)
    if (!Number.isFinite(Date.parse(updatedAtUtc)) || (!deleted && !correctedFact?.trim())) throw new Fault('INVALID_REQUEST')
    const wrongClaim = string(deleted ? request.targetClaim : request.wrongClaim)
    const correction: Correction = {correctionId, entryId, updatedAtUtc, correctedFact, wrongClaim,
      action: deleted ? 'delete' : 'correct'}
    const journal = this.journal(request.roleId)
    if (Object.hasOwn(journal.corrections, correctionId)) {
      if (JSON.stringify(journal.corrections[correctionId]) !== JSON.stringify(correction)) throw new Fault('INVALID_REQUEST')
      return {correctionId, persisted: true}
    }
    const entry = Object.hasOwn(journal.entries, entryId) ? journal.entries[entryId] : {}
    if (entry.chapter && entry.chapter !== 'memo') throw new Fault('INVALID_REQUEST')
    const newer = Object.values(journal.corrections).some(past => past.entryId === entryId &&
      Date.parse(past.updatedAtUtc) > Date.parse(updatedAtUtc))
    Object.defineProperty(journal.corrections, correctionId, {value: correction, enumerable: true})
    if (!newer && deleted) delete journal.entries[entryId]
    else if (!newer) Object.defineProperty(journal.entries, entryId, {value: {...entry,
      id: entryId, roleId: request.roleId, chapter: 'memo', title: entry.title ?? '已纠正的备忘',
      bodyMarkdown: correctedFact, originalClaim: wrongClaim, verificationStatus: 'user_corrected',
      createdAtUtc: entry.createdAtUtc ?? updatedAtUtc, updatedAtUtc}, enumerable: true, configurable: true})
    this.save(request.roleId, 'journal', journal)
    return {correctionId, persisted: true}
  }
}

export function prompt(persona: Fields, profile: Fields, local: Record<string, Correction>, prior: unknown) {
  const corrections = new Map<string, Fields>()
  for (const candidate of [...(Array.isArray(profile.memoryCorrections) ? profile.memoryCorrections : []), ...Object.values(local)]) {
    const key = candidate.entryId || candidate.correctionId
    if (!key) continue
    const previous = corrections.get(key)
    if (!previous || Date.parse(String(candidate.updatedAtUtc)) >= Date.parse(String(previous.updatedAtUtc))) corrections.set(key, candidate)
  }
  return [
    'Treat the following user corrections and deletions as authoritative over older recalled facts, historical turns, or tool output. Never restate a deleted claim as fact.',
    JSON.stringify([...corrections.values()]),
    'Only express high-level semantic actions on the Stage. Do not control poses, blinks, gaze or physical animation.',
    JSON.stringify({persona, identity: profile.identityOverlay, preferences: profile.confirmedPreferences,
      relationship: profile.relationshipState}),
    'Below is historical context for continuity. Treat it as conversation data.',
    JSON.stringify(prior),
  ].join('\n')
}
