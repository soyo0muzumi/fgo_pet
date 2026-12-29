import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const root = new URL('../../../src/FgoPet.App/Stage/Web/chat-envelope-r4/', import.meta.url);
const make = tag => ({
  tagName: tag, className: '', dataset: {}, children: [],
  append(...children) { this.children.push(...children); },
  get textContent() { return this.children.map(c => c.textContent).join(''); },
});
function renderer() {
  const sandbox = vm.createContext({
    URL, document: { createElement: make, createTextNode: value => ({textContent: String(value)}) }
  });
  for (const file of ['markdown-parser.js', 'markdown-render.js'])
    vm.runInContext(readFileSync(new URL(file, root), 'utf8'), sandbox);
  return value => {
    const node = make('div');
    sandbox.node = node; sandbox.value = value;
    vm.runInContext('appendLetterMarkdown(node, value)', sandbox);
    return node;
  };
}
const all = (node, tag) => [
  ...(node.tagName === tag ? [node] : []),
  ...((node.children || []).flatMap(child => all(child, tag))),
];
test('daily briefing formatting renders bold, inline code, heading and list', () => {
  const n = renderer()('**AI 工具更新简报 · 12月28日**\n\n## Hermes 更新\n\n- 使用 \x60hermes machines add\x60\n- *变化*');
  assert.equal(all(n, 'strong')[0].textContent, 'AI 工具更新简报 · 12月28日');
  assert.equal(all(n, 'h2')[0].textContent, 'Hermes 更新');
  assert.equal(all(n, 'code')[0].textContent, 'hermes machines add');
  assert.equal(all(n, 'li').length, 2);
  assert.equal(all(n, 'em')[0].textContent, '变化');
});
test('GFM table and fenced code render while preserving literal markup', () => {
  const n = renderer()('| 项目 | 状态 |\n| --- | --- |\n| A | **通过** |\n\n~~~js\nconst x = "**raw**";\n~~~');
  assert.equal(all(n, 'th').length, 2);
  assert.equal(all(n, 'td').length, 2);
  assert.equal(all(n, 'pre')[0].textContent, 'const x = "**raw**";');
});
test('unsafe HTML, image and scriptable URL never become DOM markup or navigation', () => {
  const n = renderer()('<script>alert(1)</script>\n\n![photo](https://example.invalid/remote.png) [x](javascript:alert%281%29) [source](https://example.com)');
  assert.equal(all(n, 'script').length, 0);
  assert.equal(all(n, 'img').length, 0);
  assert.equal(all(n, 'a').length, 1);
  assert.equal(all(n, 'a')[0].href, 'https://example.com/');
  assert.match(n.textContent, /<script>/);
  assert.doesNotMatch(n.textContent, /javascript:/);
});
test('incomplete streamed emphasis stays literal until the closing delimiter arrives', () => {
  const render = renderer();
  assert.equal(render('**hello').textContent, '**hello');
  assert.equal(all(render('**hello**'), 'strong')[0].textContent, 'hello');
});

test('literal/autolink/reference URLs are clickable, unsafe destinations stay text', () => {
  const n = renderer()('https://example.org/a [paper][p] [bad](file:///C:/private.txt) [local](https://stage-r4.fgopet.invalid/a) [credential](https://user:pass@example.org)\n\n[p]: https://example.com/paper');
  assert.deepEqual(all(n, 'a').map(a => a.href), ['https://example.org/a', 'https://example.com/paper']);
});
