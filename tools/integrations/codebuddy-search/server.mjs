import { createServer } from 'node:http';
import { randomUUID, timingSafeEqual } from 'node:crypto';
import { SearchError } from './search.mjs';

const controls = /[\p{Cc}\p{Cs}]/u;
function reply(response, status, body) {
  if (response.destroyed || response.writableEnded) return;
  response.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store', Connection: 'close' });
  response.end(JSON.stringify(body));
}
function fail(response, status, errorCode) {
  reply(response, status, { protocolVersion: 1, success: false, errorCode });
}

function project(sources, maxResults) {
  const results = [];
  const seen = new Set();
  let truncated = false;
  for (const source of sources) {
    if (results.length === maxResults) { truncated = true; break; }
    const url = typeof source?.url === 'string' && source.url.length <= 2048 && !controls.test(source.url) ? URL.parse(source.url) : null;
    if (!url || !['https:', 'http:'].includes(url.protocol) || url.username || url.password) { truncated = true; continue; }
    if (seen.has(source.url)) continue;
    seen.add(source.url);
    const title = [...(typeof source.title === 'string' ? source.title : '').replace(/[\p{Cc}\p{Cs}]/gu, ' ')];
    const snippet = [...(typeof source.snippet === 'string' ? source.snippet : '').replace(/[\p{Cc}\p{Cs}]/gu, ' ')];
    const titleTruncated = title.length > 256;
    const snippetTruncated = snippet.length > 2000;
    truncated ||= titleTruncated || snippetTruncated;
    results.push({ url: source.url, title: title.slice(0, 256).join(''), content: snippet.slice(0, 2000).join(''), titleTruncated, snippetTruncated });
  }
  return { protocolVersion: 1, success: true, results, truncated };
}

export async function startBridge({ token, port = 8327, search, diagnostic = () => {} }) {
  if (!/^[A-Za-z0-9_-]{43}$/u.test(token ?? '') || !Number.isInteger(port) || port < 0 || port > 65535) {
    throw new Error('Invalid bridge startup configuration');
  }
  const expected = Buffer.from(`Bearer ${token}`);
  let busy = false;
  const active = new Set();
  const server = createServer({ headersTimeout: 5000, requestTimeout: 5000, connectionsCheckingInterval: 1000 }, async (request, response) => {
    if (request.method !== 'POST' || request.url !== '/v1/search') { fail(response, 404, 'WEB_SEARCH_ROUTE_NOT_FOUND'); return; }
    const supplied = Buffer.from(request.headers.authorization ?? '');
    if (request.headers.host !== `127.0.0.1:${server.address().port}` || request.headers.origin !== undefined
        || supplied.length !== expected.length || !timingSafeEqual(supplied, expected)) {
      fail(response, 403, 'WEB_SEARCH_SCOPE_DENIED'); return;
    }
    if (request.headers['content-type']?.split(';')[0].trim() !== 'application/json') { fail(response, 400, 'WEB_SEARCH_ARGUMENTS_INVALID'); return; }
    if (busy) { fail(response, 429, 'WEB_SEARCH_BUSY'); return; }
    busy = true;
    const correlation = randomUUID();
    const log = (stage, result) => diagnostic({ at: new Date().toISOString(), correlation, stage, result });
    const controller = new AbortController();
    active.add(controller);
    response.once('close', () => controller.abort());
    const signal = AbortSignal.any([controller.signal, AbortSignal.timeout(30_000)]);
    const abort = () => { request.destroy(); response.destroy(); };
    signal.addEventListener('abort', abort, { once: true });
    log('received', 'accepted');
    try {
      const chunks = [];
      let length = 0;
      for await (const chunk of request.iterator({ destroyOnReturn: false })) {
        length += chunk.length;
        if (length > 4096) { fail(response, 413, 'WEB_SEARCH_ARGUMENTS_INVALID'); return; }
        chunks.push(chunk);
      }
      let input;
      try { input = JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(Buffer.concat(chunks))); }
      catch { fail(response, 400, 'WEB_SEARCH_ARGUMENTS_INVALID'); return; }
      if (!input || Array.isArray(input) || typeof input !== 'object'
          || Object.keys(input).some(key => !['protocolVersion', 'query', 'maxResults'].includes(key))
          || input.protocolVersion !== 1 || typeof input.query !== 'string' || !input.query.trim()
          || [...input.query].length > 400 || controls.test(input.query)
          || !Number.isInteger(input.maxResults) || input.maxResults < 1 || input.maxResults > 5) {
        fail(response, 400, 'WEB_SEARCH_ARGUMENTS_INVALID'); return;
      }
      signal.throwIfAborted();
      log('dispatch', 'tencent_search');
      const sources = await search(input.query, input.maxResults, signal);
      signal.throwIfAborted();
      if (!Array.isArray(sources)) throw new SearchError('WEB_SEARCH_RESPONSE_INVALID');
      const projected = project(sources, input.maxResults);
      log('result', 'success');
      reply(response, 200, projected);
    } catch (error) {
      const safe = error instanceof SearchError ? error : new SearchError('WEB_SEARCH_NETWORK_FAILED');
      log('result', signal.aborted ? 'cancelled' : safe.code);
      fail(response, safe.status, safe.code);
    } finally {
      signal.removeEventListener('abort', abort);
      active.delete(controller);
      busy = false;
    }
  });
  server.on('close', () => { for (const controller of active) controller.abort(); });
  await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(port, '127.0.0.1', () => { server.off('error', reject); resolve(); });
  });
  return server;
}
