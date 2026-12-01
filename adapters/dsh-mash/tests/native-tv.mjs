import { randomUUID } from 'node:crypto'
import { createUserMessage } from '@deepseek-ai/dsh-llm'
import { SessionId } from '@deepseek-ai/dsh-session/types'
import { occurrenceToday } from '../dist/schedule.js'

export const name = 'mash-native-technical-probe'
export const inject = ['agents', 'compaction', 'systemPrompt', 'web']

export function apply(ctx) {
  void probe(ctx).then(receipt => {
    console.info(JSON.stringify({mashNativeProbe: true, ...receipt}))
  }, error => {
    const name = error?.constructor?.name
    console.info(JSON.stringify({mashNativeProbe: false, error: /^[A-Za-z]+$/.test(name) ? name : 'Error',
      code: /^[A-Za-z0-9_-]+$/.test(error?.code) ? error.code : null}))
  })
}

async function probe(ctx) {
  const opened = []
  const create = async setup => {
    const handle = await ctx.agents.create({sessionId: SessionId(randomUUID()),
      meta: {cwd: process.env.DSH_HOME}, agentOptions: {provider: 'mash-fixture', model: 'mash-fixture'}, setup})
    opened.push(handle)
    return handle.agent
  }
  try {
    const original = await create()
    for (let i = 0; i < 3; i++) {
      original.followup(createUserMessage({source: {kind: 'user'}, content: [{type: 'text', text: 'Synthetic older history '.repeat(90) + i}]}))
      await original.whenIdle()
    }
    const signal = AbortSignal.timeout(10000)
    const compacted = await ctx.compaction.compactNow(original, signal)
    const branch = await create(scope => {
      scope.systemPrompt.section({name: 'mash-probe-context', order: -99,
        text: 'Mash continuity fixture marker. Synthetic source preview and recent turns.'})
    })
    branch.followup(createUserMessage({source: {kind: 'user'}, content: [{type: 'text', text: 'Synthetic follow-up'}]}))
    await branch.whenIdle()
    const hasHistory = branch.session.deriveMessages().some(message => message.role === 'system' &&
      message.content.some(block => block.type === 'text' && block.text.includes('Mash continuity fixture marker.')))
    const stageMemory = {ctxMemoryService: !!ctx.get('memory'), ctxMemoriesService: !!ctx.get('memories')}
    const cron = occurrenceToday('0 9 * * *', 'Asia/Tokyo', Date.parse('2026-11-28T10:00:00+09:00'))
    return {compaction: Boolean(compacted), newSessionHistory: hasHistory, ...stageMemory, cronDue: cron === '2026-11-28'}
  } finally { for (const handle of opened.reverse()) await handle.dispose() }
}
