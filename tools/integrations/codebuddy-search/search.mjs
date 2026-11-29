export class SearchError extends Error {
  constructor(code, status = 502) {
    super(code);
    this.code = code;
    this.status = status;
  }
}

const origin = 'https://copilot.tencent.com';
const responseLimit = 128 * 1024;

export async function readJson(response, signal) {
  if (Number(response.headers.get('content-length')) > responseLimit) {
    await response.body?.cancel();
    throw new SearchError('WEB_SEARCH_RESPONSE_TOO_LARGE');
  }
  const reader = response.body?.getReader();
  if (!reader) throw new SearchError('WEB_SEARCH_RESPONSE_INVALID');
  const chunks = [];
  let length = 0;
  const cancel = () => { void reader.cancel().catch(() => {}); };
  signal?.addEventListener('abort', cancel, { once: true });
  try {
    for (;;) {
      signal?.throwIfAborted();
      const { done, value } = await reader.read();
      signal?.throwIfAborted();
      if (done) break;
      length += value.length;
      if (length > responseLimit) throw new SearchError('WEB_SEARCH_RESPONSE_TOO_LARGE');
      chunks.push(value);
    }
    try { return JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(Buffer.concat(chunks))); }
    catch { throw new SearchError('WEB_SEARCH_RESPONSE_INVALID'); }
  } finally {
    signal?.removeEventListener('abort', cancel);
    await reader.cancel().catch(() => {});
    reader.releaseLock();
  }
}

export function parseCredential(value) {
  if (!value || typeof value.access_token !== 'string' || !value.access_token.trim()
      || value.access_token.length > 16_000 || /[\r\n]/u.test(value.access_token)
      || (value.refresh_token != null && (typeof value.refresh_token !== 'string'
        || value.refresh_token.length > 16_000 || /[\r\n]/u.test(value.refresh_token)))) {
    throw new SearchError('WEB_SEARCH_ACCOUNT_REQUIRED', 401);
  }
  return { access_token: value.access_token, refresh_token: value.refresh_token ?? '', expires_at: value.expires_at ?? null };
}

export function credentialFromResponse(data, previous = {}) {
  if (!data || typeof data.accessToken !== 'string') throw new SearchError('WEB_SEARCH_RESPONSE_INVALID');
  let expiresAt = data.expiresAt;
  if (!expiresAt && Number.isFinite(Number(data.expiresIn)) && Number(data.expiresIn) > 0) {
    expiresAt = Date.now() + Number(data.expiresIn) * 1000;
  }
  return parseCredential({ access_token: data.accessToken, refresh_token: data.refreshToken || previous.refresh_token || '', expires_at: expiresAt });
}

function expiresSoon(credential) {
  let expiresAt = credential.expires_at;
  if (!expiresAt) {
    try { expiresAt = JSON.parse(Buffer.from(credential.access_token.split('.')[1], 'base64url').toString('utf8')).exp; }
    catch { return false; }
  }
  const numeric = Number(expiresAt);
  const timestamp = Number.isFinite(numeric) ? numeric * (numeric < 1e12 ? 1000 : 1) : Date.parse(expiresAt);
  return Number.isFinite(timestamp) && timestamp <= Date.now() + 60_000;
}

export function createCodeBuddySearch({ vault, fetcher = fetch }) {
  let refreshing;
  async function refresh(credential, signal) {
    if (!credential.refresh_token) throw new SearchError('WEB_SEARCH_ACCOUNT_REQUIRED', 401);
    if (!refreshing) {
      refreshing = (async () => {
        const response = await fetcher(`${origin}/v2/plugin/auth/token/refresh`, {
          method: 'POST', redirect: 'error', signal,
          headers: { Authorization: `Bearer ${credential.access_token}`, 'X-Refresh-Token': credential.refresh_token,
            'X-Auth-Refresh-Source': 'ide-main', 'X-Domain': 'copilot.tencent.com', 'User-Agent': 'CodeBuddyIDE/1.106.1' },
        });
        if ([401, 403].includes(response.status)) {
          await response.body?.cancel();
          throw new SearchError('WEB_SEARCH_ACCOUNT_REQUIRED', 401);
        }
        if (!response.ok) {
          await response.body?.cancel();
          throw new SearchError(response.status === 429 ? 'WEB_SEARCH_RATE_LIMITED' : 'WEB_SEARCH_NETWORK_FAILED', response.status === 429 ? 429 : 502);
        }
        const body = await readJson(response, signal);
        const next = credentialFromResponse(body?.data, credential);
        await vault.save(next);
        return next;
      })().finally(() => { refreshing = undefined; });
    }
    return refreshing;
  }

  return async (query, maxResults, cancellation) => {
    cancellation?.throwIfAborted();
    const timeout = AbortSignal.timeout(20_000);
    const signal = cancellation ? AbortSignal.any([cancellation, timeout]) : timeout;
    try {
      let credential = parseCredential(await vault.read());
      signal.throwIfAborted();
      let refreshed = false;
      if (expiresSoon(credential)) {
        credential = await refresh(credential, signal);
        refreshed = true;
      }
      const request = () => fetcher(`${origin}/agenttool/v1/search`, {
        method: 'POST', redirect: 'error', signal,
        headers: { Authorization: `Bearer ${credential.access_token}`, 'Content-Type': 'application/json;charset=UTF-8', Accept: 'application/json' },
        body: JSON.stringify({ query, type: 'text2text', max_results: maxResults }),
      });
      let response = await request();
      if (response.status === 401 && !refreshed) {
        await response.body?.cancel();
        credential = await refresh(credential, signal);
        response = await request();
      }
      if (!response.ok) {
        await response.body?.cancel();
        if ([401, 403].includes(response.status)) throw new SearchError('WEB_SEARCH_ACCOUNT_REQUIRED', 401);
        if (response.status === 429) throw new SearchError('WEB_SEARCH_RATE_LIMITED', 429);
        throw new SearchError('WEB_SEARCH_NETWORK_FAILED');
      }
      const body = await readJson(response, signal);
      if (!Array.isArray(body?.results)) throw new SearchError('WEB_SEARCH_RESPONSE_INVALID');
      return body.results;
    } catch (error) {
      if (cancellation?.aborted) cancellation.throwIfAborted();
      if (timeout.aborted) throw new SearchError('WEB_SEARCH_TIMEOUT', 504);
      if (error instanceof SearchError) throw error;
      throw new SearchError('WEB_SEARCH_NETWORK_FAILED');
    }
  };
}
