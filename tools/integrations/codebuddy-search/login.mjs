import { setTimeout as delay } from 'node:timers/promises';
import { credentialFromResponse, readJson, SearchError } from './search.mjs';

export async function login({ vault, fetcher = fetch, signal = AbortSignal.timeout(300_000), diagnostic = () => {} }) {
  const origin = 'https://copilot.tencent.com';
  const baseHeaders = { 'User-Agent': 'CodeBuddyIDE/1.106.1', 'X-No-Authorization': 'true' };
  const response = await fetcher(`${origin}/v2/plugin/auth/state?platform=ide`, {
    method: 'POST', redirect: 'error', signal: AbortSignal.any([signal, AbortSignal.timeout(10_000)]),
    headers: { ...baseHeaders, 'X-Domain': 'copilot.tencent.com', 'X-No-User-Id': 'true', 'X-No-Enterprise-Id': 'true', 'X-No-Department-Info': 'true' },
  });
  if (!response.ok) { await response.body?.cancel(); throw new SearchError('WEB_SEARCH_LOGIN_FAILED'); }
  const state = (await readJson(response, signal))?.data;
  const destination = typeof state?.authUrl === 'string' ? URL.parse(state.authUrl) : null;
  if (typeof state?.state !== 'string' || !state.state || state.state.length > 2048
      || !destination || destination.protocol !== 'https:' || destination.username || destination.password
      || !['www.codebuddy.cn', 'copilot.tencent.com'].includes(destination.hostname)) {
    throw new SearchError('WEB_SEARCH_LOGIN_FAILED');
  }
  diagnostic('login', 'browser_opening');
  await vault.open(destination.href);
  const endpoint = `${origin}/v2/plugin/auth/token?state=${encodeURIComponent(state.state)}`;
  for (;;) {
    await delay(1000, undefined, { signal });
    const tokenResponse = await fetcher(endpoint, {
      method: 'GET', redirect: 'error', signal: AbortSignal.any([signal, AbortSignal.timeout(10_000)]), headers: baseHeaders,
    });
    const body = await readJson(tokenResponse, signal);
    if (tokenResponse.ok && body?.data?.accessToken) {
      await vault.save(credentialFromResponse(body.data));
      diagnostic('login', 'success');
      return;
    }
    if (body?.code === 11217 || (tokenResponse.ok && body?.data == null)) continue;
    throw new SearchError('WEB_SEARCH_LOGIN_FAILED');
  }
}
