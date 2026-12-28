import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';
import { pathToFileURL } from 'node:url';

const root = process.argv[2] ? pathToFileURL(process.argv[2] + '/') :
  new URL('../../../src/FgoPet.App/Stage/Web/chat-envelope-r4/', import.meta.url);

async function letter(harnessKind = 'hermes') {
  const events = new Map(), nodes = new Map(), timers = new Map(), calls = [];
  const element = () => ({
    hidden: true, textContent: '', dataset: {}, style: {}, value: '',
    classList: { toggle() {} }, addEventListener() {}, setAttribute() {}, removeAttribute() {}, hasAttribute() { return false; },
    querySelector: key => node(key), replaceChildren(...items) { this.textContent = items.map(x => x.textContent).join(''); }
  });
  const node = k => {
    if (!nodes.has(k)) nodes.set(k, element());
    return nodes.get(k);
  };
  const page = node('#page');
  page.clientHeight = 500;
  let top = 500;
  Object.defineProperties(page, {
    scrollHeight: { get: () => node('#fileDeliveryStatus').hidden ? 1000 : 1024 },
    scrollTop: { get: () => top, set: y => { top = Math.min(y, page.scrollHeight - page.clientHeight); } }
  });
  let now = 0, serial = 0;
  const info = { roleId: 'mash', activeLetterId: 'one', canSendLetter: true, personalDesktopEnabled: true,
    profile: { identityOverlay: {} }, preferences: { theme: 'light' },
    adapter: { harnessKind, capabilities: {} } };
  const sandbox = vm.createContext({
    document: { querySelector: node, documentElement: node('doc'), createElement: element,
      createTextNode: textContent => ({ textContent }), addEventListener() {} },
    footprintRegions() {}, StageTips: null, selectPreviewSession() {}, buildLetterNodes() { return []; },
    clearInterval() {}, setInterval() {},
    setTimeout(fn, delay) { timers.set(++serial, { at: now + delay, fn }); return serial; },
    clearTimeout(id) { timers.delete(id); },
    StageHost: {
      on(type, fn) { events.set(type, fn); }, ready() {}, applyTheme() {}, refreshRegions() {},
      async call(type) { calls.push(type); return type === 'stage.state' ? structuredClone(info) : null; }
    }
  });
  const run = value => vm.runInContext(value, sandbox);
  run(readFileSync(new URL('state.js', root), 'utf8'));
  run(readFileSync(new URL('envelope.js', root), 'utf8'));
  run(readFileSync(new URL('native.js', root), 'utf8'));
  await new Promise(resolve => setImmediate(resolve));
  const emit = (type, data = {}) => events.get(type)({ data: {
    roleId: 'mash', letterId: 'one', runId: 'turn1', ...data
  } });
  function tick(ms) {
    const until = now + ms;
    for (;;) {
      const next = [...timers].sort(([, a], [, b]) => a.at - b.at)[0];
      if (!next || next[1].at > until) break;
      timers.delete(next[0]);
      now = next[1].at;
      next[1].fn();
    }
    now = until;
  }
  const banner = node('#fileDeliveryStatus');
  return { run, emit, tick, calls, info, events, node, page, message: () => banner.hidden ? '' : banner.textContent,
    toast: () => node('#notice').textContent };
}

test('A slow reply gets a neutral wait message. The first text clears it without polluting the letter.', async () => {
  const ui = await letter();
  ui.emit('turn.started');
  ui.tick(11999);
  assert.equal(ui.message(), '');
  ui.tick(1);
  assert.match(ui.message(), /等.*回复.*停笔/);
  assert.doesNotMatch(ui.message(), /未就绪|无法|离线/);
  assert.equal(ui.run('current().turns.length'), 0);
  ui.tick(8000);
  ui.emit('turn.delta', { delta: 'reply' });
  assert.equal(ui.message(), '');
  ui.tick(140000);
  assert.equal(ui.message(), '');
  assert.equal(ui.run('current().turns[0].text'), 'reply');
  ui.emit('turn.completed', { finalText: 'done' });
  assert.equal(ui.run('working()'), false);
  assert.equal(ui.calls.includes('letter.stop'), false);
});

test('Waiting keeps the footer visible at the end of a long letter without pulling the reader down.', async () => {
  const ui = await letter();
  ui.emit('turn.started');
  ui.tick(12000);
  assert.equal(ui.page.scrollTop + ui.page.clientHeight, ui.page.scrollHeight);
  assert.equal(ui.node('#send').disabled, false);
  ui.page.scrollTop = 50;
  ui.tick(30000);
  assert.equal(ui.page.scrollTop, 50);
  ui.emit('turn.completed', { finalText: 'ok' });
  ui.emit('turn.started', { runId: 'next', localModelMissingAtStart: true });
  assert.equal(ui.page.scrollTop + ui.page.clientHeight, ui.page.scrollHeight);
});

test('A disconnected personal desktop distinguishes the Gateway from the model.', async () => {
  const ui = await letter();
  ui.info.adapter = null;
  ui.info.canSendLetter = false;
  await ui.events.get('stage.changed')();
  assert.match(ui.node('#tierBanner').textContent, /Hermes.*网关.*草稿/);
  assert.equal(ui.node('#send').disabled, true);
  assert.equal(ui.message(), '');
});

test('A missing local service at send time gives an immediate, cancellable hint. Stop is never automatic.', async () => {
  const ui = await letter();
  ui.emit('turn.started', { localModelMissingAtStart: true });
  assert.match(ui.message(), /本机模型服务.*启动.*停笔/);
  ui.tick(140000);
  assert.match(ui.message(), /本机模型服务/);
  assert.equal(ui.calls.includes('letter.stop'), false);
  await ui.run('stop()');
  assert.equal(ui.calls.filter(x => x === 'letter.stop').length, 1);
  ui.emit('turn.failed', { errorCode: 'TURN_CANCELLED' });
  assert.equal(ui.message(), '');
  assert.match(ui.toast(), /停笔/);
  assert.equal(ui.run('working()'), false);
  ui.emit('turn.started', { runId: 'next' });
  ui.emit('turn.failed', { errorCode: 'HERMES_RUN_FAILED' });
  assert.equal(ui.message(), '');
  ui.tick(12000);
  assert.match(ui.message(), /等.*回复/);
  ui.emit('turn.completed', { runId: 'next', finalText: 'ok' });
  assert.equal(ui.message(), '');
});

test('A prolonged wait suggests a check without diagnosing a connection failure or resending.', async () => {
  const ui = await letter();
  ui.emit('turn.started', { localModelMissingAtStart: 'true' });
  assert.equal(ui.message(), '');
  ui.tick(35000);
  assert.match(ui.message(), /检查.*模型服务.*停笔/);
  assert.doesNotMatch(ui.message(), /未就绪|离线|断开/);
  assert.equal(ui.calls.includes('letter.send'), false);
  ui.emit('turn.failed', { errorCode: 'HERMES_GATEWAY_UNAVAILABLE' });
  assert.equal(ui.message(), '');
  assert.match(ui.toast(), /网关/);
});

test('Ask, approval and tools take precedence. Resume waiting only while no reply text exists.', async () => {
  for (const type of ['turn.ask', 'turn.approval']) {
    const ui = await letter();
    ui.emit('turn.started', { localModelMissingAtStart: true });
    ui.emit(type, { requestId: 'ask', revision: 1 });
    ui.tick(35000);
    assert.equal(ui.message(), '');
    await ui.run("replyToInteraction(true, 'allow_once')");
    ui.tick(12000);
    assert.match(ui.message(), /等.*回复/);
    ui.emit('turn.tool', { toolCallId: 't1', status: 'running' });
    ui.tick(40000);
    assert.equal(ui.message(), '');
    ui.emit('turn.tool', { toolCallId: 't1', status: 'succeeded' });
    ui.tick(12000);
    assert.match(ui.message(), /等.*回复/);
    ui.emit('turn.delta', { delta: 'visible' });
    ui.emit('turn.tool', { toolCallId: 't2', status: 'succeeded' });
    ui.tick(35000);
    assert.equal(ui.message(), '');
  }
});

test('Wait state stays with one active letter and stops on disconnect or switching. Non-Hermes is unchanged.', async () => {
  const ui = await letter();
  ui.emit('turn.started');
  ui.run("state.viewing = 'older'");
  ui.tick(13000);
  assert.equal(ui.message(), '');
  ui.run('state.viewing = null; draw()');
  assert.match(ui.message(), /等.*回复/);
  ui.info.activeLetterId = 'other';
  await ui.events.get('stage.changed')();
  ui.tick(40000);
  assert.equal(ui.message(), '');
  ui.emit('turn.started', { letterId: 'other', localModelMissingAtStart: true });
  assert.match(ui.message(), /本机模型服务/);
  ui.info.adapter = null;
  await ui.events.get('stage.changed')();
  ui.tick(13000);
  assert.equal(ui.message(), '');
  const alternate = await letter('dsh');
  alternate.emit('turn.started', { localModelMissingAtStart: true });
  alternate.tick(35000);
  assert.equal(alternate.message(), '');
});

test('Attachment progress and retry instructions survive waiting and failure.', async () => {
  const ui = await letter();
  ui.run("current().fileDelivery = { phase:'sending', text:'fixture' }");
  ui.emit('turn.started');
  assert.match(ui.message(), /附件/);
  ui.tick(12000);
  assert.match(ui.message(), /附件.*停笔/);
  ui.emit('turn.failed', { errorCode: 'HERMES_RUN_FAILED' });
  assert.match(ui.message(), /附件/);
  assert.doesNotMatch(ui.message(), /停笔|等待/);
});
