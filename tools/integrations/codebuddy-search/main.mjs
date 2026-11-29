import { parseArgs } from 'node:util';
import { randomUUID } from 'node:crypto';
import { createWindowsVault } from './vault.mjs';
import { createCodeBuddySearch, parseCredential } from './search.mjs';
import { startBridge } from './server.mjs';
import { login } from './login.mjs';

const correlation = randomUUID();
const diagnostic = (stage, result) => process.stdout.write(`${JSON.stringify({ at: new Date().toISOString(), correlation, stage, result })}\n`);

async function main() {
  const { values } = parseArgs({ options: {
    'platform-directory': { type: 'string' }, pwsh: { type: 'string' }, login: { type: 'boolean' },
    check: { type: 'boolean' }, probe: { type: 'boolean' }, import: { type: 'boolean' },
  } });
  if (!values['platform-directory']) throw new Error('WEB_SEARCH_PLATFORM_REQUIRED');
  const vault = createWindowsVault({ platformDirectory: values['platform-directory'], pwsh: values.pwsh });
  if (values.import) {
    let data = '';
    for await (const chunk of process.stdin) {
      data += chunk;
      if (data.length > 32_768) throw new Error('WEB_SEARCH_CREDENTIAL_INVALID');
    }
    await vault.save(parseCredential(JSON.parse(data)));
    diagnostic('account_import', 'saved');
    return;
  }
  if (values.check) {
    diagnostic('credential_check', (await vault.read()) ? 'configured' : 'login_required');
    return;
  }
  if (values.login || !(await vault.read())) {
    await login({ vault, diagnostic });
  }
  const search = createCodeBuddySearch({ vault });
  if (values.probe) {
    const sources = await search('Godot Engine official download', 3);
    diagnostic('live_search', 'success');
    process.stdout.write(`${JSON.stringify({ resultCount: sources.length, provider: 'codebuddy-direct' })}\n`);
    return;
  }
  const server = await startBridge({ token: process.env.FGO_PET_DSH_SEARCH_TOKEN, search,
    diagnostic: row => process.stdout.write(`${JSON.stringify(row)}\n`) });
  diagnostic('listener', 'ready');
  const stop = () => { server.closeAllConnections(); server.close(); };
  process.once('SIGINT', stop);
  process.once('SIGTERM', stop);
  server.on('error', () => { diagnostic('listener', 'failed'); stop(); process.exitCode = 1; });
}

main().catch(error => {
  const code = error?.code?.startsWith('WEB_SEARCH_') ? error.code : 'WEB_SEARCH_STARTUP_FAILED';
  diagnostic('result', code);
  process.exitCode = 1;
});
