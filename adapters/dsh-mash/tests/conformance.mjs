import { openSync, closeSync } from 'node:fs'
import { mkdirSync, writeFileSync } from 'node:fs'
import { join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { spawn } from 'node:child_process'

const cli = process.env.MASH_DSH_CLI
if (!cli || !process.env.FGO_PET_STAGE_ROOT) throw new Error('Set MASH_DSH_CLI and run through the C# conformance runner.')
const isolated = join(process.env.FGO_PET_STAGE_ROOT, 'dsh')
mkdirSync(isolated, {recursive: true})
const patch = join(isolated, 'mash.patch.json')
writeFileSync(patch, JSON.stringify([
  {insert: [
    {id: 'mash-conformance-provider', name: fileURLToPath(new URL('./native-provider.mjs', import.meta.url))},
    {id: 'dsh-mash', name: fileURLToPath(new URL('../dist/index.js', import.meta.url)), config: {patrol: {enabled: false}}},
  ]},
  {id: 'agent-default-model', config: {provider: 'mash-fixture', model: 'mash-fixture'}},
]))
const env = {...process.env, DSH_HOME: isolated, DSH_TELEMETRY_DISABLED: '1', DSH_TOOLS_MODE: 'native'}
for (const key of Object.keys(env)) {
  if (/token|api.?key|credential|password|secret/i.test(key)) delete env[key]
}
const log = process.env.MASH_DSH_TEST_LOG ? openSync(process.env.MASH_DSH_TEST_LOG, 'w') : undefined
const child = spawn(process.execPath, [resolve(cli), 'web', '--patch', patch, '--no-open', '--port', '0'],
  {env, stdio: log === undefined ? 'inherit' : ['ignore', log, log], windowsHide: true})
child.on('exit', code => { process.exitCode = code ?? 1 })
if (log !== undefined) closeSync(log)
