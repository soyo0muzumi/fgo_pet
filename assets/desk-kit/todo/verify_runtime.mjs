// Run with the built Stage/Web directory to check deployed copies as well.
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync, readdirSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = dirname(fileURLToPath(import.meta.url));
const manifest = JSON.parse(readFileSync(join(root, 'manifest.json')));
assert.equal(manifest.version, '4.3.0');
const sha = data => createHash('sha256').update(data).digest('hex');
const expected = new Map();
function include(file, hash) {
  assert.match(file, /^runtime-export\/(layers|vectors|fonts)\/[\w./-]+$/);
  assert(!file.includes('..') && !expected.has(file));
  assert.equal(sha(readFileSync(join(root, file))), hash, file);
  expected.set(file, hash);
}
for (const entry of [...manifest.layers, ...manifest.vectors]) include(entry.file, entry.sha256);
const { stylesheet, stylesheetSha256, excalifont, xiaolaiSC } = manifest.fonts;
include(stylesheet, stylesheetSha256);
include(excalifont.file, excalifont.sha256);
for (const font of [excalifont, xiaolaiSC]) include(font.license, font.licenseSha256);
const slices = readdirSync(join(root, xiaolaiSC.sliceDir)).sort();
assert.equal(slices.length, xiaolaiSC.sliceCount);
const set = slices.map(name => {
  assert.match(name, /^[\w-]+\.woff2$/);
  const file = xiaolaiSC.sliceDir + name;
  const hash = sha(readFileSync(join(root, file)));
  include(file, hash);
  return name + ':' + hash + '\n';
});
assert.equal(sha(set.join('')), xiaolaiSC.sliceSetSha256);
const web = process.argv[2] && resolve(process.argv[2]);
for (const folder of ['layers', 'vectors', 'fonts']) {
  const prefix = 'runtime-export/' + folder + '/';
  const paths = [...expected.keys()].filter(k => k.startsWith(prefix)).map(k => k.slice(prefix.length)).sort();
  const dirs = [join(root, prefix)];
  if (web) dirs.push(join(web, folder === 'fonts' ? 'shared-r4' : 'todo-clipboard-r4', folder));
  for (const dir of dirs) {
    const files = readdirSync(dir, {recursive:true, withFileTypes:true}).filter(e => !e.isDirectory());
    const names = files.map(e => {
      assert(e.isFile());
      return join(e.parentPath, e.name).slice(dir.replace(/[\\/]$/, '').length + 1).replaceAll('\\', '/');
    });
    assert.deepEqual(names.sort(), paths);
    for (const name of paths) assert.equal(sha(readFileSync(join(dir, name))), expected.get(prefix + name), name);
  }
}
console.log('Todo V4.3 verified', expected.size, web ? 'archive + Stage/Web' : 'archive');
