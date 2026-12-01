import { LlmAdapter } from '@deepseek-ai/dsh-llm'

export const name = 'mash-conformance-provider'
export const inject = ['llm']
class Fixture extends LlmAdapter {
  async resolveModel(provider, id) { return {provider, id, name: id, context: {contextWindow: 100000}} }
  async *stream(options) {
    console.info(JSON.stringify({stage: 'fixture.model', result: 'called'}))
    options.signal?.throwIfAborted()
    const text = 'Synthetic DSH reply.'
    yield {type: 'block-start', index: 0, blockType: 'text'}
    yield {type: 'text-delta', index: 0, text}
    yield {type: 'block-end', index: 0, block: {type: 'text', text}}
    yield {type: 'finish', reason: {kind: 'stop'}}
  }
}
export function apply(ctx) { ctx.llm.registerAdapter(['mash-fixture'], new Fixture()) }
