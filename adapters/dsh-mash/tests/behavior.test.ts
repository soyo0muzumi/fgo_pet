import { Questions } from '../src/questions.js'
import { updateVolatile } from '@deepseek-ai/cosmokit'
import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { afterEach, expect, test, vi } from 'vitest'
import { Approvals, toolReceipt } from '../src/approvals.js'
import { Config } from '../src/config.js'
import { Desk } from '../src/desk.js'
import { Schedule } from '../src/schedule.js'
import { State } from '../src/state.js'
import { Fault, Peer } from '../src/wire.js'

const role = 'official.mash'
const run = {roleId: role, letterId: 'letter', runId: 'run', messageId: 'msg'}
const roots: string[] = []
const makeState = () => {
  const root = mkdtempSync(join(tmpdir(), 'dsh-mash-test-'))
  roots.push(root)
  return new State(root, 50)
}
afterEach(() => {
  vi.useRealTimers()
  for (const root of roots.splice(0)) rmSync(root, {recursive: true})
})

function peer(lifetime = new AbortController().signal) {
  const result = new Peer({baseUrl: 'http://127.0.0.1:1', wsUrl: 'ws://127.0.0.1:1/v1/events',
    token: 'synthetic', protocolVersion: '1.0'}, lifetime)
  const command = vi.spyOn(result, 'command').mockResolvedValue(null)
  return {result, command}
}

test('legacy memos remain readable but cannot be added, replaced or deleted by desk tools', async () => {
  const state = makeState()
  const desk = new Desk(state, () => ({}))
  const {result} = peer()
  const request = vi.spyOn(result, 'request').mockResolvedValue(null)
  const signal = new AbortController().signal
  const memo = {id: 'old', chapter: 'memo', title: 'Synthetic title', bodyMarkdown: 'Synthetic fact'}
  state.save(role, 'journal', {entries: {old: memo}, corrections: {}})
  await expect(desk.run(result, role, 'journal_write', {...memo, id: 'new'}, signal)).rejects.toThrow('INVALID_REQUEST')
  await expect(desk.run(result, role, 'journal_write', {...memo, chapter: 'topics'}, signal)).rejects.toThrow('MEMO_USER_CONTROLLED')
  await expect(desk.run(result, role, 'journal_remove', {id: 'old'}, signal)).rejects.toThrow('MEMO_USER_CONTROLLED')
  expect(() => desk.upsert(role, {...memo, id: 'new'})).toThrow('MEMO_USER_CONTROLLED')
  expect(await desk.run(result, role, 'journal_list', {chapter: 'memo'}, signal)).toEqual([memo])
  expect(request).not.toHaveBeenCalled()
  await desk.run(result, role, 'journal_write', {...memo, id: 'clip', chapter: 'topics'}, signal)
  expect(request).toHaveBeenCalledOnce()
})

test('one-shot approval preserves the frozen arguments and rejects wrong revisions and repeats', async () => {
  const {result, command} = peer()
  const approvals = new Approvals()
  const args = '{"operation":"local test","text":"Keep this exact."}'
  const promise = approvals.ask(result, run, 'Test', 'Confirm', args, new AbortController().signal)
  const frame = command.mock.calls[0][1] as {requestId: string; frozenCommandOrArgs: string}
  expect(frame.frozenCommandOrArgs).toBe(args)
  expect(() => approvals.decide({...run, ...frame, revision: 2, decision: 'allow_once'})).toThrow('APPROVAL_EXPIRED')
  approvals.decide({...run, ...frame, revision: 1, decision: 'allow_once'})
  await expect(promise).resolves.toBe('allowed-once')
  expect(() => approvals.decide({...run, ...frame, revision: 1, decision: 'allow_once'})).toThrow('APPROVAL_EXPIRED')
})

test('approval denies on a disconnected peer', async () => {
  const lifetime = new AbortController()
  const {result} = peer(lifetime.signal)
  const approvals = new Approvals()
  const promise = approvals.ask(result, run, 'Test', '', '{}', new AbortController().signal)
  lifetime.abort()
  await expect(promise).resolves.toBe('rejected')
})

test('an expired or undeliverable approval never succeeds', async () => {
  const {result, command} = peer()
  command.mockRejectedValueOnce(new Fault('APPROVAL_EXPIRED'))
  const approvals = new Approvals(20)
  await expect(approvals.ask(result, run, 'Test', '', '{}', new AbortController().signal)).resolves.toBe('rejected')
  const timeout = approvals.ask(result, run, 'Test', '', '{}', new AbortController().signal)
  await new Promise(resolve => setTimeout(resolve, 30))
  await expect(timeout).resolves.toBe('rejected')
})

test('tool projection drops internal tools and never emits arguments or raw output', () => {
  expect(toolReceipt('memory_recall', 'private', false)).toBeNull()
  expect(toolReceipt('todo_board', 'todo', false)).toMatchObject({visibility: 'companion_receipt', status: 'succeeded'})
  expect(Object.keys(toolReceipt('custom_tool', 'custom', true)!)).toEqual(
    ['name', 'toolCallId', 'visibility', 'status', 'summary'])
})

test('semantic performance blocks microactions even if present in a persona', async () => {
  const desk = new Desk(makeState(), () => ({actions: [{id: 'blink_fast'}, {id: 'nod'}], emotions: ['happy']}))
  const {result, command} = peer()
  const signal = new AbortController().signal
  await expect(desk.run(result, role, 'stage_express', {actionId: 'blink_fast'}, signal)).rejects.toThrow('INVALID_STAGE_INTENT')
  await desk.run(result, role, 'stage_express', {actionId: 'nod', blink: true}, signal)
  expect(command.mock.calls[0][1]).toMatchObject({actionId: 'nod'})
  expect(command.mock.calls[0][1]).not.toHaveProperty('blink')
})

test('Todo need-confirmation requests a one-shot decision and preserves the ETag', async () => {
  const desk = new Desk(makeState(), () => ({}))
  const {result} = peer()
  const request = vi.spyOn(result, 'request')
  request.mockRejectedValueOnce(new Fault('TODO_CONFIRM_INCOMPLETE_STEPS')).mockResolvedValueOnce({completed: true})
  const data = {operation: 'completion', id: 'item', expectedEtag: 'etag-1', completed: true}
  await desk.run(result, role, 'todo_board', data, new AbortController().signal, async () => true)
  expect(request.mock.calls.map(call => call[2])).toEqual([{completed: true, expectedEtag: 'etag-1'},
    {completed: true, expectedEtag: 'etag-1', confirmIncompleteSteps: true}])
  request.mockRejectedValueOnce(new Fault('TODO_CONFLICT', false, {etag: 'etag-2'}))
  const confirmation = vi.fn()
  await expect(desk.run(result, role, 'todo_board', data, new AbortController().signal, confirmation)).rejects.toMatchObject({
    code: 'TODO_CONFLICT', data: {etag: 'etag-2'},
  })
  expect(confirmation).not.toHaveBeenCalled()
})

test('startup catch-up does not repeat a successful patrol after schedule restart', async () => {
  vi.useFakeTimers()
  vi.setSystemTime(new Date(2026, 10, 28, 10, 0))
  const state = makeState()
  const job = vi.fn(async () => true)
  const schedule = new Schedule(state, Config({}), () => role, job)
  try {
    schedule.start(true)
    await vi.advanceTimersByTimeAsync(0)
    expect(job).toHaveBeenCalledWith('patrol', role, '2026-11-28')
    schedule.start(true)
    await vi.advanceTimersByTimeAsync(0)
    expect(job).toHaveBeenCalledTimes(1)
  } finally { schedule.stop() }
})

test('rescheduling after a volatile update cancels the prior deadline without replacing config', async () => {
  vi.useFakeTimers()
  vi.setSystemTime(new Date(2026, 10, 28, 8, 59))
  const config = Config({})
  const state = makeState()
  const job = vi.fn(async () => true)
  const schedule = new Schedule(state, config, () => role, job)
  try {
    schedule.start(false)
    const reference = config.patrol.cron
    updateVolatile(reference, Config({patrol: {cron: '30 10 * * *'}}).patrol.cron)
    expect(config.patrol.cron).toBe(reference)
    expect(reference.get()).toBe('30 10 * * *')
    schedule.start(false)
    await vi.advanceTimersByTimeAsync(60_000)
    expect(job).not.toHaveBeenCalled()
    await vi.advanceTimersByTimeAsync(90 * 60_000)
    expect(job).toHaveBeenCalledExactlyOnceWith('patrol', role, '2026-11-28')
  } finally { schedule.stop() }
})

test('question replies require matching revisions and valid option indexes', async () => {
  const {result, command} = peer()
  const questions = new Questions()
  const answer = questions.ask(result, run, [{id: 'q1', question: 'Pick one',
    options: [{label: 'A'}, {label: 'B'}]}], new AbortController().signal)
  const request = command.mock.calls[0][1] as {requestId: string}
  const response = {...run, requestId: request.requestId, revision: 1}
  expect(() => questions.answer({...response, answers: [{questionId: 'q1', selectedOptionIndices: [2]}]}))
    .toThrow('INVALID_REQUEST')
  questions.answer({...response, answers: [{questionId: 'q1', selectedOptionIndices: [1]}]})
  await expect(answer).resolves.toEqual({answers: [{id: 'q1', selected: ['B']}]})
})
