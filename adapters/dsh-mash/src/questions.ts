import { randomUUID } from 'node:crypto'
import type { AskUserQuestionAnswer, AskUserQuestionItem } from '@deepseek-ai/dsh-user-questions'
import type { RunIdentity } from './approvals.js'
import { Fault, type Peer } from './wire.js'

type Pending = {runId: string; questions: AskUserQuestionItem[]; resolve: (answer?: AskUserQuestionAnswer) => void}
export class Questions {
  private pending = new Map<string, Pending>()
  async ask(peer: Peer, run: RunIdentity, questions: AskUserQuestionItem[], signal: AbortSignal) {
    if (!questions.length || questions.length > 20) throw new Fault('INVALID_REQUEST')
    const requestId = randomUUID()
    const deadline = 60000
    const lifetime = AbortSignal.any([signal, peer.lifetime, AbortSignal.timeout(deadline)])
    lifetime.throwIfAborted()
    const answer = await new Promise<AskUserQuestionAnswer | undefined>(resolve => {
      const finish = (answer?: AskUserQuestionAnswer) => {
        lifetime.removeEventListener('abort', cancel)
        this.pending.delete(requestId)
        resolve(answer)
      }
      const cancel = () => finish()
      this.pending.set(requestId, {questions, runId: run.runId, resolve: finish})
      lifetime.addEventListener('abort', cancel, {once: true})
      void peer.command('turn.ask', {...run, requestId, revision: 1, title: '需要你的回复',
        expiresAtUtc: new Date(Date.now() + deadline).toISOString(),
        questions: questions.map(question => ({questionId: question.id, prompt: question.question,
          options: question.options?.map(option => option.label) ?? [], multiSelect: question.multiSelect ?? false, allowFreeText: true})),
      }, lifetime).catch(cancel)
    })
    if (!answer) throw new Fault('ASK_EXPIRED')
    return answer
  }
  answer(payload: Record<string, unknown>) {
    const entry = typeof payload.requestId === 'string' ? this.pending.get(payload.requestId) : undefined
    if (!entry || payload.runId !== entry.runId || payload.revision !== 1) throw new Fault('ASK_EXPIRED')
    const batch = payload.answers
    if (!Array.isArray(batch) || batch.length !== entry.questions.length) throw new Fault('INVALID_REQUEST')
    const answers = entry.questions.map(question => {
      const matches = batch.filter(item => item?.questionId === question.id)
      if (matches.length !== 1) throw new Fault('INVALID_REQUEST')
      const {selectedOptionIndices = [], text} = matches[0]
      if (!Array.isArray(selectedOptionIndices) ||
          new Set(selectedOptionIndices).size !== selectedOptionIndices.length ||
          selectedOptionIndices.some(index => !Number.isInteger(index) || index < 0 || index >= (question.options?.length ?? 0)) ||
          (text != null && (typeof text !== 'string' || text.length > 16000))) throw new Fault('INVALID_REQUEST')
      const selected: string[] = selectedOptionIndices.map(index => question.options![index].label)
      const custom: string = typeof text === 'string' ? text.trim() : ''
      const count = selected.length + Number(!!custom)
      if (!count || (!question.multiSelect && count !== 1)) throw new Fault('INVALID_REQUEST')
      return {id: question.id, selected, ...(custom ? {custom} : {})}
    })
    entry.resolve({answers})
  }
  cancelAll() { for (const request of this.pending.values()) request.resolve() }
}
