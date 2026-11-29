import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import { after, before, test } from 'node:test';
import { apply } from './bridge.mjs';

const token = randomBytes(32).toString('base64url');
const query = 'Godot official download';
const callBody = { protocolVersion: 1, query, maxResults: 2 };
const logs = [];
const calls = [];
const route = { provider: 'buddy' };
const agent = { session: { requestHeader: () => ({ config: route }) } };
let nativeSearch = true;
let address;
let dispose;
let runTool;

before(async () => {
  const previous = process.env.FGO_PET_DSH_SEARCH_TOKEN;
  process.env.FGO_PET_DSH_SEARCH_TOKEN = token;
  try {
    await apply({
      agents: { get: id => id === 'dedicated-test' ? agent : undefined },
      accountPool: { nativeWebSearchEnabled: () => nativeSearch },
      logger: () => ({ info: message => logs.push(JSON.parse(message)) }),
      effect: setup => { dispose = setup(); },
      tools: { execute: async call => { calls.push(call); return await runTool(call); } },
    }, { sessionId: 'dedicated-test', port: 0 });
  } finally {
    if (previous === undefined) delete process.env.FGO_PET_DSH_SEARCH_TOKEN;
    else process.env.FGO_PET_DSH_SEARCH_TOKEN = previous;
  }
  address = `http://127.0.0.1:${logs.find(row => row.result === 'ready').port}/v1/search`;
});

after(() => dispose?.());

function request({ key = token, body = callBody, extraHeaders, signal } = {}) {
  return fetch(address, {
    method: 'POST', signal,
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${key}`, ...extraHeaders },
    body: JSON.stringify(body),
  });
}

test('only a valid loopback request reaches the dedicated CodeBuddy search scope', async () => {
  const initial = calls.length;
  for (const [options, status] of [
    [{ key: 'wrong' }, 403],
    [{ extraHeaders: { Origin: 'https://site.example' } }, 403],
    [{ body: { ...callBody, sessionId: 'different' } }, 400],
    [{ body: { ...callBody, query: '文'.repeat(1500) } }, 413],
  ]) {
    const rejected = await request(options);
    assert.equal(rejected.status, status);
    assert.equal((await rejected.json()).success, false);
  }
  route.provider = 'deepseek';
  assert.equal((await request()).status, 503);
  route.provider = 'buddy';
  nativeSearch = false;
  assert.equal((await request()).status, 503);
  nativeSearch = true;
  assert.equal(calls.length, initial);

  runTool = async () => ({ isError: false, value: { sources: [
    { url: 'javascript:alert(1)' },
    { title: 'Download\nGodot', url: 'https://godotengine.org/download/', snippet: 'Official downloads.' },
    { title: 'Duplicate', url: 'https://godotengine.org/download/' },
    { title: 'Godot Docs', url: 'https://docs.godotengine.org/' },
  ] } });
  const response = await request();
  assert.equal(response.status, 200);
  assert.equal(calls.length, initial + 1);
  assert.equal(calls.at(-1).agent, agent);
  assert.equal(calls.at(-1).name, 'web_search');
  assert.deepEqual(calls.at(-1).arguments, { queries: [query] });
  assert.deepEqual(await response.json(), {
    protocolVersion: 1, success: true, truncated: true, results: [
      { url: 'https://godotengine.org/download/', title: 'Download Godot', content: 'Official downloads.',
        titleTruncated: false, snippetTruncated: false },
      { url: 'https://docs.godotengine.org/', title: 'Godot Docs', content: '',
        titleTruncated: false, snippetTruncated: false },
    ],
  });
  assert.equal(JSON.stringify(logs).includes(query), false);
  assert.equal(JSON.stringify(logs).includes(token), false);
});

test('a busy bridge refuses a second dispatch and cancels a disconnected client', { timeout: 5_000 }, async () => {
  let started;
  let cancelled;
  const dispatch = new Promise(resolve => { started = resolve; });
  const abort = new Promise(resolve => { cancelled = resolve; });
  runTool = ({ signal }) => new Promise(resolve => {
    signal.addEventListener('abort', () => {
      cancelled();
      resolve({ isError: true });
    }, { once: true });
    started();
  });
  const controller = new AbortController();
  const inflight = assert.rejects(request({ signal: controller.signal }), { name: 'AbortError' });
  await dispatch;
  assert.equal((await request()).status, 429);
  controller.abort();
  await Promise.all([inflight, abort]);
});
