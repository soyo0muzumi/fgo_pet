import { mkdtempSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { expect, test } from 'vitest'
import { State, prompt } from '../src/state.js'
import { Config } from '../src/config.js'
import { occurrenceToday } from '../src/schedule.js'

test('tear followed by branch leaves exactly one active letter and preserves the source', () => {
  const state = new State(mkdtempSync(join(tmpdir(), 'mash-state-')), 50)
  const roleId = 'official.mash'
  const mainChannelId = 'main:official.mash'
  const letterId = 'original'
  state.bootstrap(roleId, mainChannelId, letterId)
  const request = {roleId, mainChannelId, letterId}
  state.record(request, 'first', 'Old context', 'Original reply')
  const torn = state.letter('letter.tear', request, 'tear')
  const sealed = state.get(request)
  const branched = state.letter('letter.history.continue', {...request, expectedRevision: torn.indexRevision}, 'continue')
  expect(branched.activeLetter?.resumedFromLetterId).toBe(letterId)
  expect(state.get(request)).toEqual(sealed)
  expect(state.list({roleId}).items.filter((item: {status: string}) => item.status === 'active')).toHaveLength(1)
  expect(state.list({roleId, query: 'original reply'}).items).toHaveLength(1)
})

test('memo writes persist before acknowledgment and a deletion supersedes its correction', () => {
  const root = mkdtempSync(join(tmpdir(), 'mash-memo-'))
  const state = new State(root, 50)
  const base = {roleId: 'official.mash', entryId: 'memo', wrongClaim: 'wrong', correctedFact: 'correct'}
  const entry = {...base, correctionId: 'c1', updatedAtUtc: '2026-11-27T00:00:00Z'}
  expect(state.memo('journal.memo.corrected', entry).persisted).toBe(true)
  state.memo('journal.memo.deleted', {...base, correctionId: 'c2', targetClaim: 'correct', deletedAtUtc: '2026-11-28T00:00:00Z'})
  const reloaded = new State(root, 50)
  expect(reloaded.journal(base.roleId).entries).toEqual({})
  expect(prompt({}, {memoryCorrections: [entry]}, reloaded.journal(base.roleId).corrections, [])).toContain('"action":"delete"')
})

test('daily local catch-up respects the due minute and DST-aware IANA timezone', () => {
  expect(Config({}).patrol.cron.get()).toBe('0 9 * * *')
  expect(() => Config({proactive: {dailyBudget: -1}})).toThrow()
  expect(occurrenceToday('0 9 * * *', 'Asia/Tokyo', Date.parse('2026-11-28T08:59:00+09:00'))).toBeNull()
  expect(occurrenceToday('0 9 * * *', 'Asia/Tokyo', Date.parse('2026-11-28T10:00:00+09:00'))).toBe('2026-11-28')
})
