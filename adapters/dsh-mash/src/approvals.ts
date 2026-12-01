import { randomUUID } from 'node:crypto'
import type { ApprovalOutcome } from '@deepseek-ai/dsh-user-approval'
import { Fault, type Peer } from './wire.js'

export type RunIdentity = {roleId: string; letterId: string; runId: string; messageId: string}
type Approval = {runId: string; decide: (outcome: ApprovalOutcome) => void}

export class Approvals {
  private pending = new Map<string, Approval>()
  constructor(private timeoutMs = 60000) {}
  async ask(peer: Peer, run: RunIdentity, title: string, reason: string, args: string, signal: AbortSignal): Promise<ApprovalOutcome> {
    if (signal.aborted || peer.lifetime.aborted) return 'rejected'
    const requestId = randomUUID()
    const lifetime = AbortSignal.any([signal, peer.lifetime, AbortSignal.timeout(this.timeoutMs)])
    return new Promise(resolve => {
      const finish = (answer: ApprovalOutcome) => {
        this.pending.delete(requestId)
        lifetime.removeEventListener('abort', deny)
        resolve(answer)
      }
      const deny = () => finish('rejected')
      this.pending.set(requestId, {runId: run.runId, decide: finish})
      lifetime.addEventListener('abort', deny, {once: true})
      void peer.command('turn.approval', {...run, requestId, revision: 1,
        expiresAtUtc: new Date(Date.now() + this.timeoutMs).toISOString(),
        title, description: reason, frozenCommandOrArgs: args}, lifetime).catch(deny)
    })
  }
  decide(payload: Record<string, unknown>) {
    const pending = typeof payload.requestId === 'string' ? this.pending.get(payload.requestId) : undefined
    if (!pending || payload.runId !== pending.runId || payload.revision !== 1) throw new Fault('APPROVAL_EXPIRED')
    const choice = payload.decision
    if (choice !== 'allow_once' && choice !== 'deny' && choice !== 'cancel') throw new Fault('INVALID_REQUEST')
    pending.decide(choice === 'allow_once' ? 'allowed-once' : 'rejected')
    return {accepted: true}
  }
  denyAll() { for (const pending of this.pending.values()) pending.decide('rejected') }
}

const desk = /^(?:stage_express|focus_control|todo_board|journal_(?:write|list|remove)|web_search)$/
const internal = /(?:memory|recall|context|internal|self_check|diagnostic)/i
export function toolReceipt(name: string, toolCallId: string, failed: boolean) {
  if (internal.test(name) || !/^[a-zA-Z0-9_.:-]{1,128}$/.test(name)) return null
  return {name, toolCallId, visibility: desk.test(name) ? 'companion_receipt' : 'collapsed_summary',
    status: failed ? 'failed' : 'succeeded', summary: name + (failed ? ' 未完成' : ' 已完成')}
}
