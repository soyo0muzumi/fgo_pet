// Offline only. Use the same face removal and UV measurements as the local
// expression review. Only the resulting data is consumed by the pack builder.
'use strict';
const fs = require('node:fs');
const path = require('node:path');
const crypto = require('node:crypto');
const [motion, output] = process.argv.slice(2).map(p => path.resolve(p));
process.chdir(path.join(motion, 'Face-Ensemble-Preview-01/work'));
for (const [file, expected] of [
  ['take.cjs','254397c3e7ed3e68e8222eeb90ec23621873d35eb61a2580853b192d76d7111e'],
  ['performance.js','2ad545a4e1d22b3f4d86711a43f70e731b667d0f201f0e6be7e8d1304e3bc8f1'],
  ['../../Face-Layers-Preview-01/work/features.js','13cf66dc438620f46411b9184c6cd7e305229d40352a80a68625c712b51b0fdd']
]) {
  if (crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex') !== expected)
    throw Error('Unexpected local review source');
}
const take = require(path.resolve('take.cjs'));
const interactions = process.argv[4] === '--interactions';
const ranges = interactions ? {
  head: [0,55], wristR: [0,55], wristL: [0,55], right: [0,51], left: [0,33],
  up: [0,35], down: [0,32], dizzy: [12,35], ankle: [0,133], walk: [0,17], tap: [0,31]
} : {reply: [0,38], return: [18,38]};
for (const [tag, [start, end]] of Object.entries(ranges)) {
  const dir = path.join(output, tag);
  fs.mkdirSync(dir);
  for (let i = start; i < end; ++i) {
    const raw = take.single(tag, i);
    const {clean, mapData, w, h, state} = take.draw(tag, i, raw);
    // The preview bakes its anger mark. The desktop already draws its own
    // timed sprite above the character, so retain the body underneath.
    if (tag === 'ankle' && i >= 115) {
      const sprite = Buffer.alloc(raw.length);
      take.prop(tag, i, sprite, w, h);
      for (let p = 0; p < sprite.length; p += 4)
        if (sprite[p+3]) raw.copy(clean, p, p, p+4);
    }
    const stem = path.join(dir, take.pad(i));
    for (const [ext, data] of [['raw',clean], ['uv',mapData], ['json',JSON.stringify({w,h,state})]])
      fs.writeFileSync(stem+'.'+ext, data, {flag:'wx'});
  }
  console.log(JSON.stringify({time:Date.now(), phase:interactions?'interactions.export':'wave.export', tag, result:'ok'}));
}
