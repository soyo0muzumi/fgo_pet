import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { SearchError, parseCredential } from './search.mjs';

export function createWindowsVault({ platformDirectory, pwsh = 'pwsh' }) {
  const invoke = input => new Promise((resolve, reject) => {
    const child = spawn(pwsh, ['-NoProfile', '-NonInteractive', '-File', fileURLToPath(new URL('./vault.ps1', import.meta.url)), '-PlatformDirectory', platformDirectory],
      { windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'] });
    let output = '';
    const timeout = setTimeout(() => child.kill(), 15_000);
    child.on('error', () => { clearTimeout(timeout); reject(new SearchError('WEB_SEARCH_CREDENTIAL_STORE_FAILED')); });
    child.stdout.setEncoding('utf8');
    child.stdout.on('data', chunk => {
      output += chunk;
      if (output.length > 32_768) child.kill();
    });
    child.stderr.resume();
    child.stdin.on('error', () => {});
    child.on('close', code => {
      clearTimeout(timeout);
      if (code !== 0 || output.length > 32_768) { reject(new SearchError('WEB_SEARCH_CREDENTIAL_STORE_FAILED')); return; }
      try { resolve(JSON.parse(output)); }
      catch { reject(new SearchError('WEB_SEARCH_CREDENTIAL_STORE_FAILED')); }
    });
    child.stdin.end(JSON.stringify(input));
  });
  return {
    read: () => invoke({ operation: 'read' }),
    save: credential => invoke({ operation: 'save', credential: parseCredential(credential) }),
    open: url => invoke({ operation: 'open', url }),
  };
}
