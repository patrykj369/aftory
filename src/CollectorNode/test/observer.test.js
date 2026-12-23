// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Real processes, looked at with the collector's own eyes (docs/87 §3).
'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const { describe, digest, folder, run, write } = require('./support.js');

const LIB = { 'package.json': describe('lib', '1.0.0', { exports: { '.': './index.js', './late': './late.js' } }), 'index.js': "exports.value = 'one';\n", 'late.js': "exports.late = 'one';\n" };
const ESM = { 'package.json': describe('esm', '1.0.0', { type: 'module', exports: './index.js' }), 'index.js': "export const value = 'żółć';\n" };
const IDLE = { 'package.json': describe('idle', '1.0.0'), 'index.js': 'exports.x = 1;\n' };
const APP = { 'package.json': describe('shop', '1.0.0'), 'shop.cjs': "exports.lib = require('lib').value;\n" };
const inside = (name, files) => Object.fromEntries(Object.entries(files).map(([k, v]) => [`node_modules/${name}/${k}`, v]));

/** The application looks at itself, runs `between`, and looks again. */
function install(t, { before = '', between = '', directory, more = {} } = {}) {
  const root = path.join(folder(t), 'app');
  const main = `
import fs from 'node:fs';
import { createRequire } from 'node:module';
import path from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';
import './shop.cjs';
import 'esm';
const require = createRequire(import.meta.url);
const root = import.meta.dirname;
// The collector rests on timers that do not keep a process alive.
const alive = setInterval(() => {}, 1000);
const { Observer } = require(path.join(process.env.SDK, 'lib/observer.js'));
${before}
const observer = new Observer(${directory ?? 'root'}, Date.now() - process.uptime() * 1000);
const look = async () => {
  const seen = Object.fromEntries((await observer.observe()).map((a) => [a.name, a]));
  console.log(JSON.stringify({ ...seen, notes: observer.notes.join(' | ') }));
};
await look();
${between}
await look();
clearInterval(alive);
`;
  const app = { ...APP, 'main.mjs': main };
  write(root, { ...app, ...inside('lib', LIB), ...inside('esm', ESM), ...inside('idle', IDLE), ...more });
  return { root, app: digest(app), look: (options) => run(path.join(root, 'main.mjs'), options) };
}
const seen = (name, sha, changed = false, loaded = true) => ({ name, digest: sha, changed, loaded });

test('CommonJS and ESM: what is loaded, and what is not', async (t) => {
  const { app, look } = install(t);
  for (const now of await look()) {
    assert.deepEqual(now, {
      'tree:app': seen('tree:app', app), 'tree:lib@1.0.0': seen('tree:lib@1.0.0', digest(LIB)), 'tree:esm@1.0.0': seen('tree:esm@1.0.0', digest(ESM)),
      'tree:idle@1.0.0': seen('tree:idle@1.0.0', digest(IDLE), false, false), notes: '',
    });
  }
});

test('a replaced file is a change, and the digest stays the one of what runs', async (t) => {
  for (const file of ['node_modules/lib/index.js', 'node_modules/esm/index.js']) {
    const { look } = install(t, { between: `fs.writeFileSync(path.join(root, '${file}'), 'export {};');` });
    const [, second] = await look();
    const name = `tree:${file.split('/')[1]}@1.0.0`;
    assert.deepEqual(second[name], seen(name, digest(file.includes('esm') ? ESM : LIB), true));
    assert.equal(second['tree:app'].changed, false);
  }
});

test('the same bytes again are no change', async (t) => {
  const { look } = install(t, { between: "const f = path.join(root, 'node_modules/lib/index.js'); const b = fs.readFileSync(f); fs.rmSync(f); fs.writeFileSync(f, b);" });
  assert.equal((await look())[1]['tree:lib@1.0.0'].changed, false);
});

test('new and removed files of the application are a change', async (t) => {
  for (const between of ["fs.writeFileSync(path.join(root, 'new.js'), '');", "fs.rmSync(path.join(root, 'shop.cjs'));"]) {
    assert.equal((await install(t, { between }).look())[1]['tree:app'].changed, true);
  }
});

test('replaced between loading and the first look, with an old date: V8 still has the source that runs', async (t) => {
  for (const [name, file] of [['lib', 'index.js'], ['esm', 'index.js']]) {
    const before = `const f = path.join(root, 'node_modules/${name}/${file}'); fs.writeFileSync(f, 'export {};'); fs.utimesSync(f, 1e9, 1e9);`;
    for (const now of await install(t, { before }).look()) {
      assert.deepEqual(now[`tree:${name}@1.0.0`], seen(`tree:${name}@1.0.0`, null, true));
      assert.match(now.notes, /runs source that is not in its files/);
    }
  }
});

test('a file that is not loaded rests on its dates', async (t) => {
  const before = "await sleep(1200); const f = path.join(root, 'node_modules/idle/index.js'); fs.writeFileSync(f, 'exports.x = 2;'); fs.utimesSync(f, 1e9, 1e9);";
  const [first] = await install(t, { before }).look();
  assert.deepEqual(first['tree:idle@1.0.0'], seen('tree:idle@1.0.0', null, true, false));
  assert.equal(first['tree:lib@1.0.0'].digest, digest(LIB));
});

test('a module loaded later', async (t) => {
  assert.deepEqual((await install(t, { between: "require('lib/late');" }).look())[1]['tree:lib@1.0.0'], seen('tree:lib@1.0.0', digest(LIB)));
  const between = "fs.writeFileSync(path.join(root, 'node_modules/lib/late.js'), 'exports.late = 2;'); require('lib/late');";
  assert.deepEqual((await install(t, { between }).look())[1]['tree:lib@1.0.0'], seen('tree:lib@1.0.0', null, true), 'the release never had this source');
});

test('a link that is switched to another release', async (t) => {
  const { root, look } = install(t, {
    directory: 'process.env.CURRENT', between: 'fs.rmSync(process.env.CURRENT); fs.symlinkSync(path.dirname(root), process.env.CURRENT, "junction");',
  });
  const current = path.join(path.dirname(root), 'current');
  fs.symlinkSync(root, current, 'junction');
  const [first, second] = await look({ env: { CURRENT: current } });
  assert.equal(first['tree:app'].changed, false);
  assert.deepEqual([second['tree:app'].digest, second['tree:app'].changed], [first['tree:app'].digest, true]);
});

test('code from elsewhere', async (t) => {
  const other = folder(t);
  write(other, { ...inside('idle', IDLE), 'tool.cjs': '' });
  const [first] = await install(t, { before: `require('${other}/node_modules/idle/index.js'); require('${other}/tool.cjs');` }).look();
  assert.equal(first['tree:idle@1.0.0'].digest, null, 'the copy of the release is not the one that runs');
  assert.match(first.notes, /idle@1\.0\.0 is not what runs.*a module is loaded from outside/s);
  assert.ok(!first.notes.includes(other), 'no paths in the log');

  const more = { 'node_modules/lib/odd.txt': '' };
  const [unlisted] = await install(t, { more, before: "require.extensions['.txt'] = require.extensions['.js']; require('./node_modules/lib/odd.txt');" }).look();
  assert.deepEqual(unlisted['tree:lib@1.0.0'], seen('tree:lib@1.0.0', null, true), 'runs a file that is not in the tree');
});

test('packages of pm2, which runs the application in its own process', async (t) => {
  const other = folder(t);
  write(other, { 'node_modules/pm2/lib/run.js': '', ...inside('idle', IDLE), 'node_modules/pm2/node_modules/lib/index.js': '' });
  const before = ['pm2/lib/run.js', 'idle/index.js', 'pm2/node_modules/lib/index.js'].map((f) => `require('${other}/node_modules/${f}');`).join(' ');
  const [first] = await install(t, { before }).look();
  assert.deepEqual([first['tree:idle@1.0.0'].digest, first['tree:lib@1.0.0'].digest, first.notes], [digest(IDLE), digest(LIB), '']);
  const [reachable] = await install(t, { before }).look({ env: { NODE_PATH: path.join(other, 'node_modules') } });
  assert.deepEqual([reachable['tree:idle@1.0.0'].digest, reachable['tree:lib@1.0.0'].digest], [null, digest(LIB)], 'the application may have taken it from there');
});

test('TypeScript that Node.js runs itself', { skip: !process.features.typescript && 'this Node.js does not run TypeScript' }, async (t) => {
  const more = { 'price.ts': 'export const price: number = 1;\nexport interface Tax { rate: number }\n' };
  const ts = install(t, { more, before: "await import('./price.ts');" });
  const [first] = await ts.look();
  assert.equal(first.notes, '');
  assert.ok(first['tree:app'].digest);
  const replaced = install(t, { more, before: "await import('./price.ts'); const f = path.join(root, 'price.ts'); fs.writeFileSync(f, 'export const price: number = 2;'); fs.utimesSync(f, 1e9, 1e9);" });
  assert.equal((await replaced.look())[0]['tree:app'].digest, null);
});

test('wrappers of OpenTelemetry in front of the real module', { skip: !require('node:module').registerHooks && 'needs module.registerHooks' }, async (t) => {
  const hooks = `require('node:module').registerHooks({ load: (url, context, next) => (url.endsWith('?iitm=true')
    ? { format: 'module', shortCircuit: true, source: 'export * from ' + JSON.stringify(url.replace('?iitm=true', '')) } : next(url, context)) });`;
  const [wrapped] = await install(t, { before: `${hooks} await import('./node_modules/esm/index.js?iitm=true');` }).look();
  assert.deepEqual([wrapped['tree:esm@1.0.0'].digest, wrapped.notes], [digest(ESM), '']);
  const [alone] = await install(t, { before: `${hooks.replace("url.replace('?iitm=true', '')", "'node:fs'")} await import('./node_modules/idle/index.js?iitm=true');` }).look();
  assert.equal(alone['tree:idle@1.0.0'].digest, null, 'without the real module it is other code');
});

test('a bundle is an application of one file', async (t) => {
  const root = folder(t);
  const bundle = `
const { Observer } = require(process.env.SDK + '/lib/observer.js');
setTimeout(() => {}, 1000);
new Observer(__dirname, Date.now() - process.uptime() * 1000).observe().then((a) => console.log(JSON.stringify(a)));
//# sourceMappingURL=server.js.map
`;
  write(root, { 'dist/server.js': bundle, 'dist/server.js.map': '{}' });
  assert.deepEqual(await run(path.join(root, 'dist/server.js')), [[seen('tree:app', digest({ 'server.js': bundle }))]]);
});

test('a directory that is not the one of the application', async (t) => {
  const { root } = install(t);
  const other = folder(t);
  write(other, { 'x.js': '' });
  fs.writeFileSync(path.join(root, 'wrong.cjs'), `
const { Observer } = require(process.env.SDK + '/lib/observer.js');
setTimeout(() => {}, 1000);
new Observer(${JSON.stringify(other)}, 0).observe().catch((e) => console.log(JSON.stringify(e.message)));`);
  assert.match((await run(path.join(root, 'wrong.cjs')))[0], /applicationDirectory/);
});
