import { mkdirSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { spawn } from 'node:child_process'
import { createInterface } from 'node:readline'
import { randomUUID } from 'node:crypto'

const cli = process.env.MASH_DSH_CLI
if (!cli || !process.env.MASH_DSH_PROBE_ROOT) throw new Error('Set MASH_DSH_CLI and MASH_DSH_PROBE_ROOT.')
const isolated = resolve(process.env.MASH_DSH_PROBE_ROOT, randomUUID())
mkdirSync(isolated, {recursive: true})
const patch = join(isolated, 'native-tv.patch.json')
writeFileSync(patch, JSON.stringify([
  {insert: [
    {id: 'mash-native-provider', name: fileURLToPath(new URL('./native-provider.mjs', import.meta.url))},
    {id: 'mash-native-tv', name: fileURLToPath(new URL('./native-tv.mjs', import.meta.url))},
  ]},
  {id: 'agent-default-model', config: {provider: 'mash-fixture', model: 'mash-fixture'}},
  {id: 'compaction-basic', disabled: false},
]))
const env = {...process.env, DSH_HOME: isolated, DSH_TELEMETRY_DISABLED: '1', DSH_TOOLS_MODE: 'native'}
for (const key of Object.keys(env)) {
  if (/token|api.?key|credential|password|secret/i.test(key)) delete env[key]
}
const child = spawn(process.execPath, [resolve(cli), 'web', '--patch', patch, '--no-open', '--port', '0'],
  {env, stdio: ['ignore', 'pipe', 'ignore'], windowsHide: true})
let finished = false
const deadline = setTimeout(() => {
  console.log(JSON.stringify({mashNativeProbe: false, code: 'TIMEOUT'}))
  process.exitCode = 1
  child.kill()
}, 40000)
createInterface({input: child.stdout}).on('line', line => {
  if (!line.startsWith('{"mashNativeProbe":')) return
  const receipt = JSON.parse(line)
  finished = true
  console.log(JSON.stringify(receipt))
  process.exitCode = receipt.mashNativeProbe && receipt.compaction && receipt.newSessionHistory && receipt.cronDue ? 0 : 1
  child.kill()
})
child.on('exit', () => { clearTimeout(deadline); if (!finished) process.exitCode = 1 })
