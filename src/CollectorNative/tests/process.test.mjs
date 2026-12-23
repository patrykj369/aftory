// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Real processes that look at themselves (docs/88 §3 and §4). BUILD names the CMake build directory. PROBE and MANIFEST
// name the programs of another implementation, which has to pass the same tests (docs/90 §3).

import assert from 'node:assert/strict';
import { execFile, spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createInterface } from 'node:readline';
import { test } from 'node:test';
import { setTimeout as sleep } from 'node:timers/promises';
import { promisify } from 'node:util';

const BUILD = process.env.BUILD ?? path.join(import.meta.dirname, '..', 'build');
const built = (name) => path.join(BUILD, name);
const PROBE = process.env.PROBE ?? built('tests/probe');
const MANIFEST = process.env.MANIFEST ?? built('aftory-native-manifest');
/** What only the library in C has. */
const onlyC = { skip: process.env.PROBE ? 'fork() and the interface of C' : false };
const sha = (file) => createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const ONE = sha(built('tests/libone.so'));
const TWO = sha(built('tests/libtwo.so'));

/** An application of an executable and two copies of a library, with a link to one as packages have it. */
function install(t) {
  const root = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), 'aftory-native-')));
  t.after(() => fs.rmSync(root, { recursive: true, force: true }));
  const app = path.join(root, 'app');
  fs.mkdirSync(path.join(app, 'lib'), { recursive: true });
  fs.copyFileSync(PROBE, path.join(app, 'shop'));
  fs.copyFileSync(built('tests/libone.so'), path.join(app, 'lib/libused.so.1'));
  fs.symlinkSync('libused.so.1', path.join(app, 'lib/libused.so'));
  fs.copyFileSync(built('tests/libone.so'), path.join(app, 'lib/libidle.so'));
  fs.writeFileSync(path.join(app, 'lib/readme.so'), 'not a library');
  return { root, app, used: path.join(app, 'lib/libused.so.1'), idle: path.join(app, 'lib/libidle.so') };
}

/** Puts a file in place the way an update does: another file under the same name. */
function replace(file, by) {
  fs.copyFileSync(by, `${file}.new`);
  fs.renameSync(`${file}.new`, file);
}

function run(t, executable, directory, env = {}) {
  const child = spawn(executable, [directory], { stdio: ['pipe', 'pipe', 'inherit'], env: { PATH: process.env.PATH, ...env } });
  t.after(() => child.stdin.end());
  const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
  return async (command) => {
    child.stdin.write(`${command}\n`);
    return JSON.parse((await lines.next()).value);
  };
}

const started = async (t, options = {}) => {
  const place = install(t);
  options.before?.(place);
  const ask = run(t, path.join(place.app, 'shop'), options.directory?.(place) ?? place.app);
  assert.equal(await ask(`load ${place.app}/lib/libused.so`), options.answer ?? 1);
  return { ...place, ask };
};
const entry = (digest, changed = false, loaded = true) => ({ digest, changed, loaded });

test('the executable, a loaded library and an idle one; nothing of the system', async (t) => {
  const { app, ask } = await started(t);
  const expected = { problem: '', notes: '', shop: entry(sha(path.join(app, 'shop'))), 'libused.so.1': entry(ONE), 'libidle.so': entry(ONE, false, false) };
  assert.deepEqual(await ask('look'), expected);
  assert.deepEqual(await ask('look'), expected);
});

test('files replaced after the first look: the digest stays the one of what runs', async (t) => {
  const { app, used, ask } = await started(t);
  const shop = sha(path.join(app, 'shop'));
  await ask('look');
  replace(used, built('tests/libtwo.so'));
  replace(path.join(app, 'shop'), built('tests/unit'));
  const now = await ask('look');
  assert.deepEqual([now['libused.so.1'], now.shop], [entry(ONE, true), entry(shop, true)]);
  fs.rmSync(used);
  assert.deepEqual((await ask('look'))['libused.so.1'], entry(ONE, true));
});

test('files replaced before the first look: only the executable is still known', async (t) => {
  const { app, used, idle, ask } = await started(t);
  const shop = sha(path.join(app, 'shop'));
  await sleep(1200);
  replace(used, built('tests/libtwo.so'));
  replace(idle, built('tests/libtwo.so'));
  replace(path.join(app, 'shop'), built('tests/unit'));
  const now = await ask('look');
  assert.deepEqual([now['libused.so.1'], now['libidle.so'], now.shop], [entry('', true), entry('', true, false), entry(shop, true)]);
});

test('a loaded library that is gone, and an old date on the new file, hide nothing', async (t) => {
  const { used, ask } = await started(t);
  const old = fs.statSync(used).mtime;
  replace(used, built('tests/libtwo.so'));
  fs.utimesSync(used, old, old);
  assert.deepEqual((await ask('look'))['libused.so.1'], entry('', true));
  const gone = await started(t);
  fs.rmSync(gone.used);
  assert.deepEqual((await gone.ask('look'))['libused.so.1'], entry('', true));
});

test('a file with the same content is no change', async (t) => {
  const { app, used, ask } = await started(t);
  const before = await ask('look');
  for (const file of [used, path.join(app, 'shop')]) replace(file, fs.realpathSync(file));
  fs.chmodSync(used, 0o700);
  assert.deepEqual(await ask('look'), before);
  replace(used, built('tests/libtwo.so'));
  assert.equal((await ask('look'))['libused.so.1'].changed, true);
});

test('a library loaded later: known when nobody touched it, unknown when it was replaced before', async (t) => {
  for (const [touch, expected] of [[() => {}, entry(ONE)], [(f) => replace(f, built('tests/libtwo.so')), entry('', true)], [(f) => fs.writeFileSync(f, fs.readFileSync(built('tests/libtwo.so'))), entry('', true)]]) {
    const { idle, ask } = await started(t);
    await ask('look');
    touch(idle);
    await ask(`load ${idle}`);
    assert.deepEqual((await ask('look'))['libidle.so'], expected);
  }
  // Another look between the change and the loading must not make it known.
  const { idle, ask } = await started(t);
  await ask('look');
  replace(idle, built('tests/libtwo.so'));
  await ask('look');
  await ask(`load ${idle}`);
  assert.deepEqual((await ask('look'))['libidle.so'], entry('', true));
});

test('a plug-in that came after the start', async (t) => {
  const { app, ask } = await started(t);
  await ask('look');
  const plugin = path.join(app, 'plugin.so');
  replace(plugin, built('tests/libtwo.so'));
  assert.equal((await ask('look'))['plugin.so'], undefined, 'not loaded, not part of the release');
  await sleep(1200);
  await ask('look');
  await ask(`load ${plugin}`);
  assert.deepEqual((await ask('look'))['plugin.so'], entry(TWO), 'in place before the last look at which it was not loaded');
  const late = path.join(app, 'late.so');
  await sleep(1200);
  replace(late, built('tests/libtwo.so'));
  await ask(`load ${late}`);
  assert.deepEqual((await ask('look'))['late.so'], entry('', true), 'it may have been replaced after it was loaded');
});

test('a library of the release loaded from elsewhere', async (t) => {
  const { root, idle, ask } = await started(t);
  const other = path.join(root, 'libidle.so');
  fs.copyFileSync(idle, other);
  assert.equal(await ask(`load ${other}`), 1);
  const now = await ask('look');
  assert.equal(now['libidle.so'].digest, '');
  assert.match(now.notes, /^libidle\.so is loaded from another directory/);
});

test('an executable of that name from elsewhere is not the one of the release', async (t) => {
  const { root, app, used } = install(t);
  const other = path.join(root, 'shop');
  fs.copyFileSync(path.join(app, 'shop'), other);
  const ask = run(t, other, app);
  assert.match((await ask('look')).problem, /nothing under .+ is loaded/);
  await ask(`load ${used}`);
  const now = await ask('look');
  assert.deepEqual([now.problem, now.shop.digest, now['libused.so.1'].loaded], ['', '', true]);
});

test('without a directory the release is the executable alone', async (t) => {
  const { app, ask } = await started(t, { directory: () => '' });
  const shop = sha(path.join(app, 'shop'));
  const expected = { problem: '', notes: '', shop: entry(shop) };
  assert.deepEqual(await ask('look'), expected);
  assert.deepEqual(await ask('look'), expected);
  replace(path.join(app, 'shop'), built('tests/unit'));
  assert.deepEqual((await ask('look')).shop, entry(shop, true));
  const late = await started(t, { directory: () => '' });
  replace(path.join(late.app, 'shop'), built('tests/unit'));
  assert.deepEqual((await late.ask('look')).shop, entry(shop, true), 'replaced before the first look');
});

test('two files of one name', async (t) => {
  const { app, ask } = await started(t, {
    before: ({ app: dir }) => {
      fs.mkdirSync(path.join(dir, 'a'));
      fs.copyFileSync(built('tests/libone.so'), path.join(dir, 'a/LIBIDLE.so'));
      fs.copyFileSync(built('tests/libtwo.so'), path.join(dir, 'a/libused.so.1'));
    },
  });
  const now = await ask('look');
  const names = Object.keys(now).map((n) => n.toLowerCase());
  assert.equal(new Set(names).size, names.length);
  assert.equal(now['LIBIDLE.so'].digest, ONE, 'the same content is one artifact');
  assert.deepEqual(now['libused.so.1'], entry(''), 'another content has no digest');
  assert.ok(app);
});

test('a link to the current release that is switched', async (t) => {
  const { root, ask } = await started(t, {
    before: ({ root: dir, app }) => fs.symlinkSync(app, path.join(dir, 'current')),
    directory: ({ root: dir }) => path.join(dir, 'current'),
  });
  assert.equal((await ask('look'))['libused.so.1'].changed, false);
  fs.mkdirSync(path.join(root, 'next'));
  fs.symlinkSync(path.join(root, 'next'), path.join(root, 'link'));
  fs.renameSync(path.join(root, 'link'), path.join(root, 'current'));
  const now = await ask('look');
  assert.deepEqual([now['libused.so.1'], now.shop.changed], [entry(ONE, true), true]);
});

test('names that say "(deleted)" or have odd characters', async (t) => {
  const { app, ask } = await started(t, {
    before: ({ app: dir }) => {
      fs.copyFileSync(built('tests/libone.so'), path.join(dir, 'zażółć "x".so'));
      fs.copyFileSync(built('tests/libone.so'), path.join(dir, 'bad\\name.so'));
      fs.copyFileSync(built('tests/libone.so'), path.join(dir, 'libz.so (deleted)'));
    },
  });
  await ask(`load ${app}/zażółć "x".so`);
  await ask(`load ${app}/libz.so (deleted)`);
  const now = await ask('look');
  assert.deepEqual(now['zażółć "x".so'], entry(ONE));
  assert.equal(now['bad\\name.so'], undefined);
  assert.match(now.notes, /name that Aftory does not accept/);
  // The kernel would say the same of a libz.so that was deleted, so nothing is claimed.
  assert.deepEqual(now['libz.so'], entry('', true));
});

test('code in memory compared with a file, for file systems with other inode numbers', async (t) => {
  const { used, ask } = await started(t);
  assert.equal(await ask(`compare libused ${used}`), true);
  assert.equal(await ask(`compare libused ${built('tests/libtwo.so')}`), false);
  assert.equal(await ask(`compare libused ${used}.missing`), false);
});

test('a worker reports the start of its server, and nothing older', onlyC, async (t) => {
  const { ask } = await started(t);
  const server = await ask('started');
  assert.ok(server.application <= server.now && server.now - server.application < 5000, JSON.stringify(server));
  await sleep(300);
  await ask('fork');
  await ask('fork');
  const worker = await ask('started');
  assert.notEqual(worker.pid, server.pid);
  assert.equal(worker.key, server.key);
  assert.ok(Math.abs(worker.application - server.application) <= 20);
  assert.ok(worker.own - server.own >= 250, 'its own start is later');
  // This test started it with fork and exec: the parent is another program and does not count.
  assert.ok(server.key.startsWith(`${server.pid}/`));
});

test('a worker after the files were replaced: the inherited library is unknown, one it loads itself is known', onlyC, async (t) => {
  const { app, used, idle, ask } = await started(t);
  const shop = sha(path.join(app, 'shop'));
  await sleep(1200);
  for (const file of [used, idle]) replace(file, built('tests/libtwo.so'));
  await ask('fork');
  assert.equal(await ask(`load ${idle}`), 2);
  const now = await ask('look');
  assert.deepEqual([now.shop, now['libused.so.1'], now['libidle.so']], [entry(shop), entry('', true), entry(TWO)]);
});

test('one reporter for the same code, the next one when it ends', async (t) => {
  const { app, root } = install(t);
  const env = { TMPDIR: root };
  const [a, b, c] = [1, 2, 3].map(() => run(t, path.join(app, 'shop'), app, env));
  const key = 'a'.repeat(64);
  assert.deepEqual([await a(`take ${key}`), await b(`take ${key}`), await c(`take ${'b'.repeat(64)}`), await a(`take ${key}`)], [true, false, true, true]);
  // A lock that a fork inherited would outlive the reporter.
  await a('give');
  assert.equal(await b(`take ${key}`), true);
  if (!process.env.PROBE) await b('fork');
  assert.equal(await a(`take ${key}`), false);
  // A directory somebody else may write to is not used, and then everybody reports.
  const [folder] = fs.readdirSync(root).filter((n) => n.startsWith('aftory-collector-'));
  assert.equal(fs.statSync(path.join(root, folder)).mode & 0o777, 0o700);
  fs.chmodSync(path.join(root, folder), 0o777);
  assert.equal(await c(`take ${key}`), true);
});

test('from C++: log, second start, off, and a worker after fork()', onlyC, async (t) => {
  const { app, root } = install(t);
  fs.copyFileSync(built('tests/cpp-app'), path.join(app, 'cpp-app'));
  fs.chmodSync(path.join(app, 'cpp-app'), 0o755);
  const start = async (mode) => {
    const env = { AFTORY_COLLECTOR_TOKEN: 'test-token', TMPDIR: root };
    const { stdout, stderr } = await promisify(execFile)(path.join(app, 'cpp-app'), [app, mode], { env, timeout: 20_000 });
    assert.equal(stderr, '', 'with a log function nothing goes to standard error');
    return stdout.trim().split('\n');
  };
  const [on, twice, off, fork] = await Promise.all(['', 'twice', 'off', 'fork'].map(start));
  assert.deepEqual(on.slice(0, 2), ['1 - unreachable', 'stopped 0']);
  assert.match(on.join('\n'), /0 reports node .* of installation test to http:\/\/127\.0\.0\.1:9 every 900 s\n0 Aftory could not be reached: /);
  assert.equal(twice[0], '1 - unreachable');
  assert.deepEqual(off, ['0 not_enabled -', 'stopped 0', '0 off (not_enabled)']);
  assert.deepEqual(fork.slice(0, 3), ['1 - unreachable', 'child 0 not_enabled', 'child 1 - standby 1']);
});

test('the manifest names what the collector reports', async (t) => {
  const { app, ask } = await started(t);
  const tool = (...args) => promisify(execFile)(MANIFEST, ['--release', 'shop-1', '--version', '1.0 "x"', '--application-directory', app, ...args]);
  const { stdout } = await tool('--published-at', '2026-12-23T18:00:00+01:00', '--exclude', 'LIBIDLE.so');
  const now = await ask('look');
  assert.deepEqual(JSON.parse(stdout), {
    schemaVersion: 1, releaseExternalId: 'shop-1', versionLabel: '1.0 "x"', identity: 'sha256 of each executable and shared library', publishedAt: '2026-12-23T18:00:00+01:00',
    artifacts: ['libused.so.1', 'shop'].map((name) => ({ name, algorithm: 'sha256', digest: now[name].digest })),
  });
  const refused = (...args) => tool(...args).then(() => assert.fail('accepted'), (e) => [e.code, e.stderr.split('\n')[0]]);
  assert.deepEqual(await refused('--published-at', 'yesterday'), [2, '--published-at needs a time with an offset.']);
  fs.mkdirSync(path.join(app, 'other'));
  fs.copyFileSync(built('tests/libtwo.so'), path.join(app, 'other/libidle.so'));
  assert.deepEqual(await refused(), [1, 'It cannot be read, or two different files have this name: libidle.so']);
});
