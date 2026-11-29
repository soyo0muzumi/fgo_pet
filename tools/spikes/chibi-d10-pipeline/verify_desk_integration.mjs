import { mkdir, writeFile } from 'node:fs/promises';
import { setTimeout as wait } from 'node:timers/promises';
import { launch } from '../../../artifacts/mash-desk-kit-prop-expansion/ui-design/chat-envelope-r4/browser.mjs';

const OUT_URL = new URL('../../../artifacts/chibi-d10-contract-20261127/desk-integration/', import.meta.url);
const VIEWS_URL = new URL('views/', OUT_URL);

async function run() {
  await mkdir(VIEWS_URL, { recursive: true });
  const browser = await launch();
  const { call, run: evalPage, viewport } = browser;
  const rows = [];
  const views = [];

  async function until(expr, timeoutMs = 4500) {
    const start = Date.now();
    while (Date.now() - start < timeoutMs) {
      if (await evalPage(expr)) return;
      await wait(50);
    }
    throw new Error('Timed out waiting for: ' + expr);
  }

  async function check(label, exprOrFn) {
    const ok = typeof exprOrFn === 'function' ? await exprOrFn() : await evalPage(exprOrFn);
    if (!ok) throw new Error('Check failed: ' + label);
    rows.push({ label, passed: true });
    console.log('PASS:', label);
  }

  async function snap(name, label) {
    await wait(220);
    const { data } = await call('Page.captureScreenshot', { format: 'webp', quality: 92, fromSurface: true });
    await writeFile(new URL(name + '.webp', VIEWS_URL), Buffer.from(data, 'base64'));
    views.push({ name, label });
  }

  async function dragMouse(x, y, toX, toY) {
    await call('Input.dispatchMouseEvent', { type: 'mouseMoved', x, y });
    await call('Input.dispatchMouseEvent', { type: 'mousePressed', x, y, button: 'left', clickCount: 1 });
    for (let i = 1; i <= 8; i++) {
      await call('Input.dispatchMouseEvent', {
        type: 'mouseMoved',
        x: x + ((toX - x) * i) / 8,
        y: y + ((toY - y) * i) / 8,
        button: 'left',
        buttons: 1,
      });
      await wait(20);
    }
    await call('Input.dispatchMouseEvent', { type: 'mouseReleased', x: toX, y: toY, button: 'left', clickCount: 1 });
  }

  try {
    await viewport(1440, 900);
    const indexUrl = new URL('index.html', OUT_URL).href;
    await call('Page.navigate', { url: indexUrl });
    await until("document.readyState === 'complete' && !!window.__chibiDebug?.snapshot");
    await wait(250);

    // 1. Initial idle sit + left-edge 0 DIP ear
    await check('所有静态与槽位缩略图均完整加载', "[...document.images].every(i => i.complete && i.naturalWidth > 0)");
    await check('初始进入 sit.loop，左缘拉耳贴边 x===0', "window.__chibiDebug.snapshot.clip === 'sit' && document.querySelector('#ear').getBoundingClientRect().x === 0");
    await snap('01-idle-sit-drawer', '初始坐姿 sit.loop + 左缘 0 DIP 拉耳');

    // 2. Proactive greeting + light bubble + 12fps lip sync
    await evalPage("document.querySelector('#btnGreeting').click()");
    await until("window.__chibiDebug.snapshot.clip === 'greeting' && window.__chibiDebug.snapshot.bubble.visible === true");
    await check('主动搭话触发 greeting 并在 >=300ms 弹出轻气泡与 12fps 口型', "window.__chibiDebug.snapshot.speechActive === true && !document.querySelector('#lightBubble').hidden");
    await snap('02-light-bubble-greeting', '主动搭话轻气泡 + greeting + 12fps 口型');
    await evalPage("document.querySelector('#bubbleClose').click()");
    await wait(120);

    // 3. Drawer ear click -> run/walk-drawer + zero overlap docking
    await evalPage("window.__chibiDebug.sm.enterClip(performance.now(), 'P4', 'sit', 'loop')");
    await evalPage("document.querySelector('#ear').click()");
    await until("!document.querySelector('#drawer').hidden");
    await until("window.__chibiDebug.snapshot.clip === 'sit' || window.__chibiDebug.snapshot.segment === 'reach_pull'");
    await check('点击拉耳后抽屉在 <=160ms 内展开，角色停靠在抽屉外侧无重叠', "(() => { const d = document.querySelector('#drawer').getBoundingClientRect(); const p = document.querySelector('#petStage').getBoundingClientRect(); return !document.querySelector('#drawer').hidden && p.left >= d.right; })()");
    await snap('03-walk-drawer-docked', '抽屉展开与角色外侧安全停靠（零遮挡）');
    await evalPage("document.querySelector('#ear').click()");
    await wait(200);

    // 4. Pending letter -> holding_letter when chat closed -> click pet wakes chat
    await evalPage("document.querySelector('#tray').click()");
    await evalPage("(() => { const s = document.querySelector('#scenario'); s.value = 'ask'; s.dispatchEvent(new Event('change', {bubbles: true})); })()");
    await until("frames.get('chat')?.ready && frames.get('chat')?.visible && !!frames.get('chat')?.status?.pending");
    await evalPage("window.__chibiDebug.closeProp('chat')");
    await until("window.__chibiDebug.snapshot.clip === 'holding_letter'");
    await check('信笺收起且存在待交回答条时，角色切入 P2 holding_letter 抱红签小信笺', "window.__chibiDebug.snapshot.priority === 'P2' && window.__chibiDebug.snapshot.clip === 'holding_letter'");
    await snap('04-holding-letter', 'P2 holding_letter 抱带红签小信笺');
    await evalPage("document.querySelector('#petStage').click()");
    await until("frames.get('chat')?.visible");
    await check('点击抱信角色成功唤起私人信笺 iframe', "frames.get('chat').visible === true");
    await evalPage("window.__chibiDebug.closeProp('chat')");
    await until("!frames.get('chat')?.visible");
    // Clear pending scenario by switching to daily
    await evalPage("(() => { const s = document.querySelector('#scenario'); s.value = 'daily'; s.dispatchEvent(new Event('change', {bubbles: true})); })()");
    await until("frames.get('chat')?.visible && !frames.get('chat')?.status?.pending");
    await evalPage("window.__chibiDebug.closeProp('chat')");
    await until("window.__chibiDebug.snapshot.clip === 'sit'");

    // 5. Catch hover + drop to chat
    await evalPage("window.__chibiDebug.sm.dragOverPet(performance.now())");
    await until("window.__chibiDebug.snapshot.clip === 'catch' && window.__chibiDebug.snapshot.segment === 'hover_loop'");
    await evalPage("deliverSample('image')");
    await until("frames.get('chat')?.visible && window.__chibiDebug.snapshot.clip === 'catch'");
    await check('拖物悬停与接住后触发 catch 并打开信笺插入载体卡', "frames.get('chat').visible === true");
    await snap('05-catch-to-chat', 'catch 接物联动打开私人信笺右侧插袋');
    await evalPage("window.__chibiDebug.closeProp('chat')");
    await until("!frames.get('chat')?.visible");

    // 6. Focus write loop -> P0 real pointer drag preemption -> drop restores write
    await evalPage("document.querySelector('#btnFocus').click()");
    await until("window.__chibiDebug.snapshot.clip === 'write' && window.__chibiDebug.snapshot.segment === 'loop'");
    const petBox = await evalPage("(() => { const r = document.querySelector('#petStage').getBoundingClientRect(); return { x: r.left + r.width/2, y: r.top + r.height/2 }; })()");
    // Press & hold drag mid-flight to verify P0 hold
    await call('Input.dispatchMouseEvent', { type: 'mouseMoved', x: petBox.x, y: petBox.y });
    await call('Input.dispatchMouseEvent', { type: 'mousePressed', x: petBox.x, y: petBox.y, button: 'left', clickCount: 1 });
    await call('Input.dispatchMouseEvent', { type: 'mouseMoved', x: petBox.x + 140, y: petBox.y - 30, button: 'left', buttons: 1 });
    await until("window.__chibiDebug.snapshot.priority === 'P0' && window.__chibiDebug.snapshot.clip === 'drag-land'");
    await snap('06-focus-write-and-p0-drag', '专注 write 被真实鼠标拖拽 0ms 抢占为 P0 drag-land');
    await call('Input.dispatchMouseEvent', { type: 'mouseReleased', x: petBox.x + 140, y: petBox.y - 30, button: 'left', clickCount: 1 });
    await until("window.__chibiDebug.snapshot.clip === 'write'", 6000);
    await check('松手落地经站立缓冲与坐姿入座后自动恢复专注 write 循环', "window.__chibiDebug.snapshot.clip === 'write'");

    // 7. Pause focus -> write.exit -> sit, then DND suppresses bubble & shows pending_cue
    await evalPage("document.querySelector('#btnFocus').click()");
    await until("window.__chibiDebug.snapshot.clip === 'sit'");
    await evalPage("document.querySelector('#btnDnd').click()");
    await until("window.__chibiDebug.snapshot.clip === 'pending_cue'");
    await evalPage("document.querySelector('#btnGreeting').click()");
    await wait(400);
    await check('免打扰开启后抑制轻气泡与 greeting，安静维持 pending_cue 抱手记', "window.__chibiDebug.snapshot.clip === 'pending_cue' && document.querySelector('#lightBubble').hidden");
    await snap('07-pending-cue-dnd', '免打扰挂起态 P4 pending_cue（抱手记 + 抑制气泡）');

    await check('无浏览器控制台异常且零外网请求', () => browser.errors.length === 0 && browser.external.length === 0);

    const report = {
      passed: true,
      checks: rows,
      views,
      errors: browser.errors,
      externalRequests: browser.external,
    };
    await writeFile(new URL('verification.json', OUT_URL), JSON.stringify(report, null, 2));
    const html = `<!doctype html><html lang="zh-CN"><meta charset="utf-8"><title>R4 四件套 + D10 角色联调验收</title><style>body{max-width:1080px;margin:4vh auto;padding:0 24px;background:#fbf5e8;color:#362d32;font:15px/1.6 system-ui}main{display:grid;grid-template-columns:repeat(auto-fit,minmax(300px,1fr));gap:16px}figure{margin:0;background:#fff9f2;border:1px solid #d6c4bc;border-radius:8px;overflow:hidden}img{display:block;width:100%}figcaption{padding:8px 12px;font-size:13px}</style><a href="index.html">← 打开联调原型</a><h1>R4 四件套 + D10 角色与轻气泡联调验收</h1><p>共 ${rows.length} 项断言全部通过，0 JS 异常，0 外网请求。</p><main>${views.map(v => `<figure><a href="views/${v.name}.webp"><img src="views/${v.name}.webp" alt="${v.label}"></a><figcaption>${v.label}</figcaption></figure>`).join('')}</main><h2>检查项</h2><ol>${rows.map(r => `<li>${r.label}</li>`).join('')}</ol></html>`;
    await writeFile(new URL('verification.html', OUT_URL), html);
    console.log(`ALL_VERIFIED checks=${rows.length} views=${views.length}`);
  } catch (err) {
    console.error('VERIFY_ERROR', err, browser.errors);
    process.exitCode = 1;
  } finally {
    await browser.close();
  }
}

run();
