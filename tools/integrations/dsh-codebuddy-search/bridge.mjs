import { randomUUID, timingSafeEqual } from 'node:crypto';
import { createServer } from 'node:http';

export const name = 'fgo-pet-search-bridge';
export const inject = ['tools', 'agents', 'accountPool'];

const loopback = '127.0.0.1';
const searchPath = '/v1/search';
const maxBodyBytes = 4096;
const deadlineMs = 30_000;
const controlCharacters = /[\p{Cc}\p{Cs}]/u;

function failure(response, status, errorCode) {
  reply(response, status, { protocolVersion: 1, success: false, errorCode });
}

function reply(response, status, data) {
  if (response.destroyed || response.writableEnded) return;
  response.writeHead(status, {
    'Cache-Control': 'no-store',
    'Connection': 'close',
    'Content-Type': 'application/json; charset=utf-8',
  });
  response.end(JSON.stringify(data));
}

async function readInput(request) {
  let bytes = 0;
  const chunks = [];
  for await (const chunk of request.iterator({ destroyOnReturn: false })) {
    bytes += chunk.length;
    if (bytes > maxBodyBytes) return { tooLarge: true };
    chunks.push(chunk);
  }
  let value;
  try {
    value = JSON.parse(new TextDecoder('utf-8', { fatal: true }).decode(Buffer.concat(chunks)));
  } catch {
    return {};
  }
  if (!value || Array.isArray(value) || typeof value !== 'object'
      || Object.keys(value).some(key => !['protocolVersion', 'query', 'maxResults'].includes(key))) return {};
  const { protocolVersion, query, maxResults } = value;
  if (protocolVersion !== 1 || typeof query !== 'string' || !query.trim()
      || [...query].length > 400 || controlCharacters.test(query)
      || !Number.isInteger(maxResults) || maxResults < 1 || maxResults > 5) return {};
  return { query, maxResults };
}

function projectSources(sources, maxResults) {
  const results = [];
  let truncated = false;
  const seen = new Set();
  for (const source of sources) {
    if (results.length === maxResults) {
      truncated = true;
      break;
    }
    const url = source?.url;
    const parsed = typeof url === 'string' && url.length <= 2048 && !controlCharacters.test(url)
      ? URL.parse(url) : null;
    if (!parsed || !['http:', 'https:'].includes(parsed.protocol) || parsed.username || parsed.password) {
      truncated = true;
      continue;
    }
    if (seen.has(url)) continue;
    seen.add(url);
    const title = [...(source.title ?? '').replace(/[\p{Cc}\p{Cs}]/gu, ' ')];
    const snippet = [...(source.snippet ?? '').replace(/[\p{Cc}\p{Cs}]/gu, ' ')];
    const titleTruncated = title.length > 256;
    const snippetTruncated = snippet.length > 2000;
    truncated ||= titleTruncated || snippetTruncated;
    results.push({ url, title: title.slice(0, 256).join(''), content: snippet.slice(0, 2000).join(''),
      titleTruncated, snippetTruncated });
  }
  return { protocolVersion: 1, success: true, results, truncated };
}

export async function apply(ctx, config) {
  const token = process.env.FGO_PET_DSH_SEARCH_TOKEN ?? '';
  if (!/^[a-zA-Z0-9_-]{43}$/.test(token)) throw new Error('A 32-byte base64url bridge token is required');
  if (!config || typeof config.sessionId !== 'string' || !config.sessionId.trim()) {
    throw new Error('A dedicated DSH sessionId is required');
  }
  const { sessionId, port = 8327 } = config;
  if (!Number.isInteger(port) || port < 0 || port > 65535) throw new Error('Invalid bridge port');
  const expected = Buffer.from(`Bearer ${token}`);
  const logger = ctx.logger(name);
  let busy = false;

  const server = createServer({ headersTimeout: 5_000, requestTimeout: 5_000, connectionsCheckingInterval: 1_000 }, async (request, response) => {
    if (request.method !== 'POST' || request.url !== searchPath) {
      failure(response, 404, 'WEB_SEARCH_ROUTE_NOT_FOUND');
      return;
    }
    const supplied = Buffer.from(request.headers.authorization ?? '');
    const host = `${loopback}:${server.address().port}`;
    if (request.headers.host !== host || request.headers.origin !== undefined
        || supplied.length !== expected.length || !timingSafeEqual(supplied, expected)) {
      failure(response, 403, 'WEB_SEARCH_SCOPE_DENIED');
      return;
    }
    if (request.headers['content-type']?.split(';')[0].trim() !== 'application/json') {
      failure(response, 400, 'WEB_SEARCH_ARGUMENTS_INVALID');
      return;
    }
    if (busy) {
      failure(response, 429, 'WEB_SEARCH_BUSY');
      return;
    }
    busy = true;
    const callId = randomUUID();
    const disconnected = new AbortController();
    response.once('close', () => disconnected.abort());
    const deadline = AbortSignal.timeout(deadlineMs);
    const signal = AbortSignal.any([disconnected.signal, deadline]);
    const log = (stage, result) => logger.info(JSON.stringify({ at: new Date().toISOString(), callId, stage, result }));
    log('received', 'accepted');
    try {
      const input = await readInput(request);
      if (input.query === undefined) {
        log('result', 'invalid_arguments');
        failure(response, input.tooLarge ? 413 : 400, 'WEB_SEARCH_ARGUMENTS_INVALID');
        return;
      }
      const agent = ctx.agents.get(sessionId);
      const route = agent?.session.requestHeader()?.config;
      if (route?.provider !== 'buddy' || !ctx.accountPool.nativeWebSearchEnabled()) {
        log('result', 'buddy_scope_unavailable');
        failure(response, 503, 'WEB_SEARCH_SCOPE_DENIED');
        return;
      }
      signal.throwIfAborted();
      log('dispatch', 'dsh_web_search');
      const result = await ctx.tools.execute({ name: 'web_search', callId, agent, signal,
        arguments: { queries: [input.query] } });
      signal.throwIfAborted();
      if (result.isError || !Array.isArray(result.value?.sources)) {
        log('result', 'tool_failed');
        failure(response, 502, 'WEB_SEARCH_RUNTIME_FAILED');
        return;
      }
      const projected = projectSources(result.value.sources, input.maxResults);
      log('result', 'success');
      reply(response, 200, projected);
    } catch {
      log('result', deadline.aborted ? 'timeout' : disconnected.signal.aborted ? 'disconnected' : 'failed');
      failure(response, deadline.aborted ? 504 : 502, deadline.aborted ? 'WEB_SEARCH_TIMEOUT' : 'WEB_SEARCH_RUNTIME_FAILED');
    } finally {
      busy = false;
    }
  });

  ctx.effect(() => () => {
    server.close();
    server.closeAllConnections();
  }, name);

  await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(port, loopback, () => {
      server.off('error', reject);
      resolve();
    });
  });
  server.on('error', () => logger.info(JSON.stringify({ at: new Date().toISOString(), stage: 'listener', result: 'failed' })));
  logger.info(JSON.stringify({ at: new Date().toISOString(), stage: 'listener', result: 'ready', port: server.address().port }));
}
