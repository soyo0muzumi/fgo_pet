import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import { test } from 'node:test';
import { createCodeBuddySearch } from './search.mjs';
import { startBridge } from './server.mjs';
import { login } from './login.mjs';

const credential = () => ({ access_token: 'synthetic-access', refresh_token: 'synthetic-refresh', expires_at: Date.now() + 3_600_000 });
const success = () => Response.json({ results: [{ url: 'https://example.com/source', title: 'Fixture', snippet: 'Public result' }] });
function memoryVault(initial = credential()) {
  let value = initial;
  return { read: async () => value, save: async next => { value = next; } };
}

test('direct search uses only the Tencent search endpoint and bounded public arguments', async () => {
  let called = 0;
  const search = createCodeBuddySearch({ vault: memoryVault(), fetcher: async (url, init) => {
    called++;
    assert.equal(url, 'https://copilot.tencent.com/agenttool/v1/search');
    assert.equal(init.headers.Authorization, 'Bearer synthetic-access');
    assert.equal(init.redirect, 'error');
    assert.deepEqual(JSON.parse(init.body), { query: 'public query', type: 'text2text', max_results: 3 });
    return success();
  } });
  assert.equal((await search('public query', 3, new AbortController().signal))[0].snippet, 'Public result');
  assert.equal(called, 1);
});

test('missing authorization prevents any upstream request', async () => {
  const search = createCodeBuddySearch({ vault: memoryVault(null), fetcher: () => assert.fail('unauthorized dispatch') });
  await assert.rejects(search('query', 1), { code: 'WEB_SEARCH_ACCOUNT_REQUIRED' });
});

test('expired credentials refresh once, persist rotated tokens and then search', async () => {
  const vault = memoryVault({ ...credential(), expires_at: 1 });
  const calls = [];
  const search = createCodeBuddySearch({ vault, fetcher: async (url, init) => {
    calls.push(url);
    if (url.endsWith('/refresh')) {
      assert.equal(init.headers['X-Refresh-Token'], 'synthetic-refresh');
      return Response.json({ data: { accessToken: 'rotated-access', refreshToken: 'rotated-refresh', expiresIn: 3600 } });
    }
    assert.equal(init.headers.Authorization, 'Bearer rotated-access');
    return success();
  } });
  await search('query', 1);
  assert.equal(calls.length, 2);
  assert.equal((await vault.read()).refresh_token, 'rotated-refresh');
  assert.ok((await vault.read()).expires_at > Date.now());
});

test('an unauthorized search refreshes at most once', async () => {
  let searches = 0;
  let refreshes = 0;
  const search = createCodeBuddySearch({ vault: memoryVault(), fetcher: async url => {
    if (url.endsWith('/refresh')) {
      refreshes++;
      return Response.json({ data: { accessToken: 'rotated-access', refreshToken: 'rotated-refresh', expiresIn: 3600 } });
    }
    searches++;
    return new Response('', { status: 401 });
  } });
  await assert.rejects(search('query', 1), { code: 'WEB_SEARCH_ACCOUNT_REQUIRED' });
  assert.equal(searches, 2);
  assert.equal(refreshes, 1);
});

test('a proactive refresh is not repeated when the renewed account is rejected', async () => {
  let refreshes = 0;
  const search = createCodeBuddySearch({ vault: memoryVault({ ...credential(), expires_at: 1 }), fetcher: async url => {
    if (url.endsWith('/refresh')) {
      refreshes++;
      return Response.json({ data: { accessToken: 'rotated-access', refreshToken: 'rotated-refresh', expiresIn: 3600 } });
    }
    return new Response('', { status: 401 });
  } });
  await assert.rejects(search('query', 1), { code: 'WEB_SEARCH_ACCOUNT_REQUIRED' });
  assert.equal(refreshes, 1);
});

test('browser login validates its destination and saves credentials after token polling', async () => {
  let saved;
  let opened;
  let polls = 0;
  const vault = { open: async url => { opened = url; }, save: async value => { saved = value; } };
  await login({ vault, fetcher: async (url, init) => {
    assert.equal(init.redirect, 'error');
    if (url.includes('/state?')) return Response.json({ data: { state: 'synthetic-state', authUrl: 'https://www.codebuddy.cn/login/?state=synthetic-state' } });
    polls++;
    if (polls === 1) return Response.json({ code: 11217 }, { status: 400 });
    return Response.json({ data: { accessToken: 'login-access', refreshToken: 'login-refresh', expiresIn: 3600 } });
  } });
  assert.equal(new URL(opened).hostname, 'www.codebuddy.cn');
  assert.equal(saved.access_token, 'login-access');
  assert.equal(polls, 2);
  await assert.rejects(login({ vault: { open: () => assert.fail('untrusted browser destination') },
    fetcher: async () => Response.json({ data: { state: 'synthetic-state', authUrl: 'https://example.com/login' } }) }), { code: 'WEB_SEARCH_LOGIN_FAILED' });
});

test('rate limits and forbidden responses never trigger search retries', async () => {
  for (const [status, code] of [[429, 'WEB_SEARCH_RATE_LIMITED'], [403, 'WEB_SEARCH_ACCOUNT_REQUIRED']]) {
    let calls = 0;
    const search = createCodeBuddySearch({ vault: memoryVault(), fetcher: async () => { calls++; return new Response('', { status }); } });
    await assert.rejects(search('query', 1), { code });
    assert.equal(calls, 1);
  }
});

test('invalid or oversized responses have safe errors', async () => {
  for (const response of [Response.json({ results: null }), new Response('x'.repeat(131_073))]) {
    const search = createCodeBuddySearch({ vault: memoryVault(), fetcher: async () => response });
    await assert.rejects(search('query', 1), error => ['WEB_SEARCH_RESPONSE_INVALID', 'WEB_SEARCH_RESPONSE_TOO_LARGE'].includes(error.code));
  }
});

test('cancellation prevents dispatch and terminates response reads', async () => {
  const controller = new AbortController();
  controller.abort();
  const search = createCodeBuddySearch({ vault: memoryVault(), fetcher: () => assert.fail('cancelled dispatch') });
  await assert.rejects(search('query', 1, controller.signal), { name: 'AbortError' });
});

test('loopback bridge authenticates, bounds results and does not log query or tokens', async t => {
  const token = randomBytes(32).toString('base64url');
  const logs = [];
  let calls = 0;
  const server = await startBridge({ token, port: 0, diagnostic: row => logs.push(row), search: async (query, maxResults) => {
    calls++;
    assert.equal(query, 'synthetic public query');
    assert.equal(maxResults, 1);
    return [{ url: 'javascript:alert(1)' }, { url: 'https://example.com', title: 'Title\n', snippet: 'Snippet' }];
  } });
  t.after(() => { server.close(); server.closeAllConnections(); });
  const url = `http://127.0.0.1:${server.address().port}/v1/search`;
  const request = options => fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}`, ...options?.headers },
    body: JSON.stringify({ protocolVersion: 1, query: 'synthetic public query', maxResults: 1, ...options?.body }) });
  assert.equal((await request({ headers: { Authorization: 'Bearer wrong' } })).status, 403);
  assert.equal((await request({ headers: { Origin: 'https://example.com' } })).status, 403);
  assert.equal((await request({ body: { endpoint: 'https://example.com' } })).status, 400);
  assert.equal((await request({ body: { query: '字'.repeat(1500) } })).status, 413);
  const response = await request();
  assert.equal(response.status, 200);
  const result = await response.json();
  assert.equal(result.results[0].content, 'Snippet');
  assert.equal(result.results[0].title, 'Title ');
  assert.equal(result.truncated, true);
  assert.equal(calls, 1);
  assert.ok(logs.every(row => row.at && row.correlation && row.stage && row.result));
  assert.equal(JSON.stringify(logs).includes(token), false);
  assert.equal(JSON.stringify(logs).includes('synthetic public query'), false);
});

test('a busy bridge rejects another request and cancels upstream work on disconnect', async t => {
  const token = randomBytes(32).toString('base64url');
  let started;
  let cancelled;
  const dispatched = new Promise(resolve => { started = resolve; });
  const aborted = new Promise(resolve => { cancelled = resolve; });
  const server = await startBridge({ token, port: 0, search: async (query, maxResults, signal) => {
    started();
    return new Promise((resolve, reject) => signal.addEventListener('abort', () => { cancelled(); reject(signal.reason); }, { once: true }));
  } });
  t.after(() => { server.closeAllConnections(); server.close(); });
  const url = `http://127.0.0.1:${server.address().port}/v1/search`;
  const options = { method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
    body: JSON.stringify({ protocolVersion: 1, query: 'synthetic query', maxResults: 1 }) };
  const controller = new AbortController();
  const request = assert.rejects(fetch(url, { ...options, signal: controller.signal }), { name: 'AbortError' });
  await dispatched;
  assert.equal((await fetch(url, options)).status, 429);
  controller.abort();
  await Promise.all([request, aborted]);
});
