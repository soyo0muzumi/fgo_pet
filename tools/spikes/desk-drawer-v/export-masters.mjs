// Render the closed poses from the sibling Desk Kit masters. No source page is changed.
import { spawn } from 'node:child_process';
import { mkdtemp, mkdir, readdir, writeFile } from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { setTimeout as wait } from 'node:timers/promises';

const artifacts = fileURLToPath(new URL('../../../artifacts/', import.meta.url));
const output = process.argv[2];
if (!output) throw Error('Supply an intermediate output directory.');
await mkdir(output, { recursive: true });
const profile = await mkdtemp(path.join(os.tmpdir(), 'desk-drawer-export-'));
const chrome = process.env.CHROME_PATH || path.join(process.env.ProgramFiles, 'Google/Chrome/Application/chrome.exe');
const child = spawn(chrome, ['--headless', '--remote-debugging-pipe', '--no-first-run',
  '--disable-background-networking', '--disable-sync', '--user-data-dir=' + profile, 'about:blank'],
  { windowsHide: true, stdio: ['ignore','ignore','ignore','pipe','pipe'] });
let pending = new Map(), serial = 0, buf = Buffer.alloc(0), sessionId;
child.stdio[4].on('data', chunk => {
  buf = Buffer.concat([buf, chunk]);
  let end;
  while ((end = buf.indexOf(0)) >= 0) {
    const msg = JSON.parse(buf.subarray(0, end)); buf = buf.subarray(end + 1);
    const task = pending.get(msg.id);
    if (task) { pending.delete(msg.id); msg.error ? task.reject(Error(msg.error.message)) : task.resolve(msg.result); }
  }
});
function call(method, params = {}, scoped = true) {
  return new Promise((resolve, reject) => {
    const id = ++serial;
    const timer = setTimeout(() => { pending.delete(id); reject(Error('Timeout: ' + method)); }, 12000);
    pending.set(id, {resolve: value => { clearTimeout(timer); resolve(value); }, reject: e => { clearTimeout(timer); reject(e); }});
    child.stdio[3].write(JSON.stringify({id, method, params, ...(scoped && sessionId ? {sessionId} : {})}) + '\0');
  });
}
async function evaluate(expression) {
  const result = await call('Runtime.evaluate', {expression, returnByValue:true});
  if (result.exceptionDetails) throw Error(result.exceptionDetails.exception?.description || 'Page evaluation failed');
  return result.result.value;
}
try {
  const {targetId} = await call('Target.createTarget', {url:'about:blank'}, false);
  ({sessionId} = await call('Target.attachToTarget', {targetId, flatten:true}, false));
  await call('Page.enable');
  await call('Emulation.setDeviceMetricsOverride', {width:1000,height:1000,deviceScaleFactor:1,mobile:false});
  await call('Emulation.setDefaultBackgroundColorOverride', {color:{r:0,g:0,b:0,a:0}});
  const masters = [
    ['focus','focus-v','states','#b1-closed svg'],
    ['todo','todo-v','1','#b1-closed svg'],
    ['chat','chat-envelope-v','1','.cell-stage svg']
  ];
  for (const [id, folder, board, selector] of masters) {
    const dir = path.join(artifacts,'mash-desk-kit-' + folder + '-design');
    const file = (await readdir(dir)).find(n => n.endsWith('.html'));
    const url = pathToFileURL(path.join(dir, file)).href + '?board=' + board;
    await call('Page.navigate', {url});
    for (let i=0; i<80 && !await evaluate('location.href === '+JSON.stringify(url)+' && !!document.querySelector('+JSON.stringify(selector)+')'); i++) await wait(75);
    const size = await evaluate(`(() => {
      const svg = document.querySelector(${JSON.stringify(selector)});
      const box = svg.viewBox.baseVal, w = Math.ceil(box.width), h = Math.ceil(box.height);
      document.body.replaceChildren(svg);
      document.documentElement.style.cssText = document.body.style.cssText =
        'background:transparent!important;margin:0!important;padding:0!important;border:0;overflow:hidden;';
      svg.style.cssText='position:fixed;top:0;left:0;background:transparent!important;border:0!important;box-shadow:none;max-width:none;border-radius:0;width:'+w+'px;height:'+h+'px;';
      return {width:w,height:h};
    })()`);
    await wait(120);
    const {data} = await call('Page.captureScreenshot', {format:'png',clip:{x:0,y:0,...size,scale:1}});
    await writeFile(path.join(output,id+'.png'),Buffer.from(data,'base64'));
    console.log(id, size);
  }
} finally {
  await call('Browser.close', {}, false).catch(() => child.kill());
}
