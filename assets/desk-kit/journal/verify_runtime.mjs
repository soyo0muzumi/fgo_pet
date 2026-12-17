import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync, readdirSync } from 'node:fs';
import { join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const root = fileURLToPath(new URL('.', import.meta.url));
export const manifest = JSON.parse(readFileSync(join(root, 'manifest.json'), 'utf8'));

export function verifyFile(path, item) {
  const data = readFileSync(path);
  assert.equal(data.length, item.bytes, path);
  assert.equal(createHash('sha256').update(data).digest('hex'), item.sha256, path);
  if (path.endsWith('.png')) {
    assert.deepEqual([data.readUInt32BE(16), data.readUInt32BE(20)], item.size, path);
  } else if (path.endsWith('.webp')) {
    assert.equal(data.toString('ascii', 12, 16), 'VP8X', path);
    assert.deepEqual([data.readUIntLE(24, 3) + 1, data.readUIntLE(27, 3) + 1], item.size, path);
  }
}

export function verifyReader(dir, scripts = []) {
  const layout = JSON.parse(readFileSync(join(dir, 'layout.js'), 'utf8')
    .split('window.JOURNAL_LAYOUT = ')[1].trim().replace(/;$/, ''));
  assert.equal(layout.version, manifest.version);
  assert.deepEqual(layout.canvas, { w: 1760, h: 1260 });
  const files = ['layout.js', ...['closed-cover', 'open-spread', 'closed-ribbon-index',
    'closed-ribbon-reading', 'open-ribbon-index', 'open-ribbon-reading'].map(name => 'layers/' + name + '.png')];
  for (const [motion, count] of [['open', 16], ['turn', 12]]) {
    const frames = Array.from({ length: count }, (_, i) =>
      'layers/anim/' + motion + '-' + String(i).padStart(2, '0') + '.webp');
    assert.deepEqual(layout.animations[motion + 'Frames'], frames);
    files.push(...frames);
  }
  assert.deepEqual(manifest.runtime.map(x => x.file).sort(), files.map(f => 'runtime-export/' + f).sort());
  const actual = readdirSync(dir, { recursive: true, withFileTypes: true })
    .filter(entry => !entry.isDirectory()).map(entry => {
      assert(entry.isFile(), entry.name);
      return relative(dir, join(entry.parentPath, entry.name)).replaceAll('\\', '/');
    });
  assert.deepEqual(actual.sort(), [...files, ...scripts].sort());
  for (const item of manifest.runtime) verifyFile(join(dir, item.file.slice('runtime-export/'.length)), item);
}

if (resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const web = resolve(process.argv[2]);
  verifyReader(join(web, 'journal-diary-v5'), ['index.html', 'reader.css', 'desktop-reader.js', 'pagination.js', 'reader.js']);
  for (const file of ['host.js', 'tips.js', 'tips.css', 'fonts/fonts.css']) assert(readFileSync(join(web, 'shared-r4', file)).length);
  console.log('Journal V5 runtime verified (35 assets, 5 reader files).');
}
