// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
'use strict';

const assert = require('node:assert/strict');
const { execFileSync } = require('node:child_process');
const { createHash } = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');
const { test } = require('node:test');
const { manifest } = require('../lib/manifest.js');
const trees = require('../lib/trees.js');
const { SDK, describe, digest, folder, write } = require('./support.js');

const fast = () => new trees.Pace(async () => {});
const scan = async (directory) => {
  const found = await trees.scan(directory, fast());
  return { ...found, digests: Object.fromEntries(trees.artifacts(found.trees).map((a) => [a.name, a.digest])) };
};

test('digests: the vectors of the specification', () => {
  const shared = JSON.parse(fs.readFileSync(path.join(SDK, '../../contracts/collector/tree-digest.v1.json'), 'utf8'));
  assert.ok(shared.cases.length && shared.refused.length);
  for (const c of shared.cases) {
    assert.equal(trees.treeDigest(c.files.map((f) => [f.path, createHash('sha256').update(f.content).digest('hex')])), c.digest, c.name);
  }
  for (const c of shared.refused) assert.throws(() => trees.treeDigest(c.files.map((f) => [f.path, f.sha256])), { message: c.error }, c.name);
});

test('what is code', () => {
  for (const name of ['a.js', 'a/b.MJS', 'a.cjs', 'a.ts', 'a.mts', 'build/x.node', 'a.wasm', 'a.jsc', 'package.json', 'a/package.json', 'bin/www', 'x/bin/tool']) {
    assert.ok(trees.isCode(name), name);
  }
  for (const name of ['a.d.ts', 'a.d.mts', 'a.json', 'a.map', 'a.jsx', 'README', '.js', 'cabin/www', 'bin/www.txt', 'package.json.bak']) assert.ok(!trees.isCode(name), name);
});

test('npm: application, scoped and nested packages', async (t) => {
  const root = folder(t);
  const [app, a1, a2, b] = [describe('shop', '1.0.0'), describe('a', '1.0.0'), describe('a', '2.0.0'), describe('@x/b', '1.0.0')];
  write(root, {
    'package.json': app, 'src/main.js': 'm', '.next/server/page.js': 'p', '.git/hooks/x.js': 'x', 'config.json': '{}', 'views/page.html': 'x',
    'node_modules/.package-lock.json': '{}', 'node_modules/.cache/x.js': 'x',
    'node_modules/a/package.json': a1, 'node_modules/a/index.js': 'a1', 'node_modules/a/README.md': 'x', 'node_modules/a/dist/node_modules/c/x.js': 'c',
    'node_modules/@x/b/package.json': b, 'node_modules/@x/b/index.js': 'b', 'node_modules/@x/b/node_modules/a/package.json': a2, 'node_modules/@x/b/node_modules/a/index.js': 'a2',
    'node_modules/types-only/package.json': describe('types-only', '1.0.0'), 'node_modules/types-only/index.d.ts': 'x',
    'node_modules/aftory-collector/package.json': describe('aftory-collector', '1.0.0'), 'node_modules/aftory-collector/index.js': 'x',
  });
  const { digests, unnamed } = await scan(root);
  assert.deepEqual(digests, {
    'tree:app': digest({ 'package.json': app, 'src/main.js': 'm', '.next/server/page.js': 'p' }),
    'tree:a@1.0.0': digest({ 'package.json': a1, 'index.js': 'a1', 'dist/node_modules/c/x.js': 'c' }),
    'tree:a@2.0.0': digest({ 'package.json': a2, 'index.js': 'a2' }),
    'tree:@x+b@1.0.0': digest({ 'package.json': b, 'index.js': 'b' }),
  });
  assert.equal(unnamed, 0);
});

test('one package in several places: the same is one artifact, a different one has no digest', async (t) => {
  const root = folder(t);
  const a = describe('a', '1.0.0');
  write(root, {
    'main.js': '', 'node_modules/a/package.json': a, 'node_modules/a/index.js': '1',
    'node_modules/b/package.json': describe('b', '1.0.0'), 'node_modules/b/index.js': '', 'node_modules/b/node_modules/a/package.json': a, 'node_modules/b/node_modules/a/index.js': '1',
  });
  assert.equal((await scan(root)).digests['tree:a@1.0.0'], digest({ 'package.json': a, 'index.js': '1' }));
  write(root, { 'node_modules/b/node_modules/a/index.js': 'patched' });
  assert.equal((await scan(root)).digests['tree:a@1.0.0'], null);
  await assert.rejects(manifest({ release: 'r', version: '1', directory: root }), /tree:a@1\.0\.0/);
});

test('pnpm, workspaces and packages above the application', async (t) => {
  const root = folder(t);
  write(root, {
    'apps/shop/main.js': '', 'apps/shop/node_modules/.modules.yaml': '', 'packages/shared/package.json': describe('shared', '1.0.0'), 'packages/shared/index.js': 's',
    'node_modules/hoisted/package.json': describe('hoisted', '1.0.0'), 'node_modules/hoisted/index.js': 'h',
    'node_modules/.pnpm/a@1/node_modules/a/package.json': describe('a', '1.0.0'), 'node_modules/.pnpm/a@1/node_modules/a/index.js': 'a',
    'node_modules/.pnpm/b@1/node_modules/b/package.json': describe('b', '1.0.0'), 'node_modules/.pnpm/b@1/node_modules/b/index.js': 'b',
  });
  const link = (to, from) => fs.symlinkSync(path.join(root, to), path.join(root, from), 'junction');
  link('node_modules/.pnpm/a@1/node_modules/a', 'apps/shop/node_modules/a');
  link('node_modules/.pnpm/b@1/node_modules/b', 'node_modules/.pnpm/a@1/node_modules/b');
  link('packages/shared', 'apps/shop/node_modules/shared');
  assert.deepEqual(Object.keys((await scan(path.join(root, 'apps/shop'))).digests), ['tree:a@1.0.0', 'tree:app', 'tree:b@1.0.0', 'tree:hoisted@1.0.0', 'tree:shared@1.0.0']);
  // Seen from the root, the workspace is the application's own code.
  const whole = await scan(root);
  assert.ok(!('tree:shared@1.0.0' in whole.digests));
  assert.ok(whole.trees[0].files.has('packages/shared/index.js'));
});

test('manifest from the command line', async (t) => {
  const root = folder(t);
  write(root, {
    'main.js': 'm', 'node_modules/a/package.json': describe('a', '1.0.0'), 'node_modules/a/index.js': 'a', 'node_modules/pm2/package.json': describe('pm2', '7.0.0'),
    'node_modules/pm2/index.js': 'p',
  });
  const cli = (...args) => execFileSync(process.execPath, [path.join(SDK, 'bin/aftory-collector.js'), 'manifest', ...args], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
  const common = ['--release', 'shop-1', '--version', '1.0', '--application-directory', root];
  const written = JSON.parse(cli(...common, '--exclude', 'pm2'));
  assert.deepEqual([written.releaseExternalId, written.versionLabel, written.artifacts.map((a) => a.name)], ['shop-1', '1.0', ['tree:a@1.0.0', 'tree:app']]);
  for (const [args, code] of [[['--release', 'a b', '--version', '1', '--application-directory', root], 2], [['--release', 'a'], 2], [[...common, '--typo'], 2],
    [[...common, '--published-at', '2026-12-23'], 2]]) {
    assert.throws(() => cli(...args), { status: code });
  }
  write(root, { 'node_modules/odd/index.js': '' });
  assert.throws(() => cli(...common), { status: 1, stderr: /no name and version/ });
});
