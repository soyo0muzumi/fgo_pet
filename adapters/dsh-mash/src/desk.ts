import { createHash, randomUUID } from 'node:crypto'
import type { Context } from '@deepseek-ai/cordis'
import type { ToolDefinition } from '@deepseek-ai/dsh-tools'
import { requiredId, State, string } from './state.js'
import { Fault, type Peer, timestamp } from './wire.js'

type Fields = Record<string, unknown>
const forbidden = /^(?:idle|blink|turn|look_at|dragged|poke_cheek|pending_cue|holding_letter)(?:$|[_-])/i
const field = (description: string) => ({type: 'string', description} as const)
const operation = (values: string[]) => ({type: 'string', enum: values} as const)
const schemas = {
  stage_express: {actionId: field('Semantic action from active persona'), emotion: field('Persona emotion'),
    stickerId: field('Persona sticker')},
  journal_write: {id: field('Optional entry ID'), chapter: operation(['diary', 'topics']),
    title: field('Entry title'), bodyMarkdown: field('Entry text')},
  journal_list: {chapter: operation(['diary', 'memo', 'topics'])},
  journal_remove: {id: field('Entry ID')},
  focus_control: {command: operation(['state', 'start', 'pause', 'resume', 'stop']), minutes: {type: 'integer', minimum: 1, maximum: 180}},
  todo_board: {operation: operation(['list', 'create', 'update', 'completion']),
    id: field('Todo ID'), filter: operation(['today', 'deadline', 'done', 'all']),
    expectedEtag: field('ETag from a current read'), title: field('Title'), description: field('Description'),
    dueAtUtc: field('ISO-8601 deadline'), priority: field('Stage priority'), steps: {type: 'array', items: {type: 'object'}},
    completed: {type: 'boolean'}},
} as const
type Tool = keyof typeof schemas
const descriptions: Record<Tool, string> = {
  stage_express: 'Perform a semantic action on Mash Stage.',
  journal_write: 'Write a diary entry or topic clipping.',
  journal_list: 'Read Mash’s journal.',
  journal_remove: 'Remove a diary entry or topic clipping.',
  focus_control: 'Read or control the local Focus timer.',
  todo_board: 'List, create, update or complete local Todo items. Use the current ETag for changes.',
}

export class Desk {
  constructor(private state: State, private profile: (role: string) => Fields) {}
  async snapshot(peer: Peer, roleId: string) {
    return peer.request('POST', '/v1/journal/sync-snapshot', {roleId, entries: Object.values(this.state.journal(roleId).entries)})
  }
  upsert(roleId: string, entry: Fields) {
    const id = requiredId(entry.id)
    const journal = this.state.journal(roleId)
    if (entry.chapter === 'memo' || journal.entries[id]?.chapter === 'memo' ||
        Object.values(journal.corrections).some(item => item.entryId === id)) throw new Fault('MEMO_USER_CONTROLLED')
    Object.defineProperty(journal.entries, id, {value: entry, enumerable: true, configurable: true})
    this.state.save(roleId, 'journal', journal)
  }
  async run(peer: Peer, roleId: string, tool: Tool, args: Fields, signal: AbortSignal, confirm?: () => Promise<boolean>) {
    signal.throwIfAborted()
    if (tool === 'stage_express') {
      const persona = this.profile(roleId)
      const ids = (list: unknown) => Array.isArray(list) ? list.map(value => typeof value === 'string' ? value : value?.id) : []
      const selected = {actionId: args.actionId, emotion: args.emotion, stickerId: args.stickerId}
      if (!Object.values(selected).some(Boolean) ||
          (selected.actionId && (!ids(persona.actions).includes(selected.actionId) || forbidden.test(String(selected.actionId)))) ||
          (selected.emotion && !ids(persona.emotions).includes(selected.emotion)) ||
          (selected.stickerId && !ids(persona.stickers).includes(selected.stickerId))) throw new Fault('INVALID_STAGE_INTENT')
      return peer.command('stage.perform', {roleId, correlationId: randomUUID(), ...selected}, signal)
    }
    if (tool === 'focus_control') {
      if (args.command === 'state') return peer.request('GET', '/v1/focus/state', undefined, signal)
      if (!['start', 'pause', 'resume', 'stop'].includes(String(args.command))) throw new Fault('INVALID_REQUEST')
      return peer.request('POST', '/v1/focus/command', {command: args.command, minutes: args.minutes}, signal)
    }
    if (tool === 'todo_board') {
      const {operation, id, ...data} = args
      if (operation === 'list') return peer.request('GET', '/v1/todo/items?filter=' + encodeURIComponent(string(args.filter) || 'all'), undefined, signal)
      if (operation === 'create') return peer.request('POST', '/v1/todo/items', data, signal)
      const item = '/v1/todo/items/' + encodeURIComponent(requiredId(id))
      if (!string(data.expectedEtag)) throw new Fault('INVALID_REQUEST')
      if (operation === 'update') return peer.request('PATCH', item, data, signal)
      if (operation !== 'completion' || typeof data.completed !== 'boolean') throw new Fault('INVALID_REQUEST')
      const request = {completed: data.completed, expectedEtag: data.expectedEtag}
      try { return await peer.request('POST', item + '/completion', request, signal) }
      catch (error) {
        if (!(error instanceof Fault) || error.code !== 'TODO_CONFIRM_INCOMPLETE_STEPS' || !confirm || !await confirm()) throw error
        return peer.request('POST', item + '/completion', {...request, confirmIncompleteSteps: true}, signal)
      }
    }
    const journal = this.state.journal(roleId)
    if (tool === 'journal_list') return Object.values(journal.entries).filter(entry => !args.chapter || entry.chapter === args.chapter)
    if (tool === 'journal_remove') {
      const id = requiredId(args.id)
      if (journal.entries[id]?.chapter === 'memo' ||
          Object.values(journal.corrections).some(item => item.entryId === id)) throw new Fault('MEMO_USER_CONTROLLED')
      delete journal.entries[id]
      this.state.save(roleId, 'journal', journal)
      await this.snapshot(peer, roleId)
      return {deletedEntryId: id}
    }
    const id = args.id === undefined ? randomUUID() : requiredId(args.id)
    if ((args.chapter !== 'diary' && args.chapter !== 'topics') || !string(args.title).trim() ||
        !string(args.bodyMarkdown).trim()) throw new Fault('INVALID_REQUEST')
    const updatedAtUtc = timestamp()
    const entry = {id, roleId, chapter: args.chapter, title: string(args.title, 200), bodyMarkdown: string(args.bodyMarkdown, 8000),
      createdAtUtc: Object.hasOwn(journal.entries, id) ? journal.entries[id].createdAtUtc ?? updatedAtUtc : updatedAtUtc,
      updatedAtUtc}
    this.upsert(roleId, entry)
    await this.snapshot(peer, roleId)
    return {id, saved: true}
  }
  register(ctx: Context, peer: Peer, role: string, confirm: (args: Fields, signal: AbortSignal) => Promise<boolean>) {
    for (const name of Object.keys(schemas) as Tool[]) {
      ctx.tools.register({
        name, description: descriptions[name], parameters: {type: 'object', properties: schemas[name], additionalProperties: false},
        output: {schema: {type: 'object'}, render: (_args, value) => [{type: 'text', text: JSON.stringify(value)}]},
        execute: async (args, execution) => {
          try {
            const fields = args as Fields
            return {ok: true, data: (await this.run(peer, role, name, fields, execution.signal,
              () => confirm(fields, execution.signal))) ?? null}
          } catch (error) {
            if (execution.signal.aborted) throw error
            if (!(error instanceof Fault)) return {ok: false, code: 'STAGE_RPC_FAILED'}
            return {ok: false, code: error.code, data: error.data}
          }
        },
      } satisfies ToolDefinition)
    }
  }
}

export const topicId = (url: string) => 'topic_' + createHash('sha256').update(url).digest('hex').slice(0, 24)
