// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Real processes that look at themselves, on Windows (docs/88 §8). Windows lets nobody write over or delete a program that
// runs, so an update renames: the file, or the whole directory. BUILD names the CMake build directory.

import assert from 'node:assert/strict';
import { execFile, execFileSync, spawn } from 'node:child_process';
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
const PROBE = built('tests/probe.exe');
const OTHER = built('tests/unit.exe');
const sha = (file) => createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const ONE = sha(built('tests/one.dll'));
const TWO = sha(built('tests/two.dll'));
const SHOP = sha(PROBE);

/** What ends the processes of a test: Windows deletes no program that runs, so they go before the files. */
const stops = new WeakMap();
const stopAll = async (t) => { for (const stop of stops.get(t) ?? []) await stop(); };

/** A file that was just written may be open in a virus scanner for some milliseconds, and then nothing around it can be renamed. */
function rename(from, to) {
  for (let i = 0; ; i++) {
    try {
      return fs.renameSync(from, to);
    } catch (e) {
      if (e.code !== 'EPERM' && e.code !== 'EBUSY' || i === 40) throw e;
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 25);
    }
  }
}

/** An application of an executable and two copies of a library. */
function install(t) {
  const root = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), 'aftory-native-')));
  t.after(async () => {
    await stopAll(t);
    fs.rmSync(root, { recursive: true, force: true, maxRetries: 20, retryDelay: 100 });
  });
  const app = path.join(root, 'app');
  fill(app);
  return { root, app, shop: path.join(app, 'shop.exe'), used: path.join(app, 'lib', 'used.dll'), idle: path.join(app, 'lib', 'idle.dll') };
}
function fill(app, probe = PROBE, library = built('tests/one.dll')) {
  fs.mkdirSync(path.join(app, 'lib'), { recursive: true });
  fs.copyFileSync(probe, path.join(app, 'shop.exe'));
  fs.copyFileSync(library, path.join(app, 'lib', 'used.dll'));
  fs.copyFileSync(library, path.join(app, 'lib', 'idle.dll'));
  fs.writeFileSync(path.join(app, 'lib', 'readme.dll'), 'MZ, but not a library');
}

let kept = 0;
/** Puts a file in place the way an update does while it may run: the old one is renamed, a new one takes the name. */
function replace(file, by, keep = `${file}.old${kept++}`) {
  if (fs.existsSync(file)) rename(file, keep);
  fs.copyFileSync(by, `${file}.new`);
  rename(`${file}.new`, file);
  return keep;
}

function run(t, executable, directory, options = {}) {
  const child = spawn(executable, [directory], { stdio: ['pipe', 'pipe', 'inherit'], cwd: os.tmpdir(), ...options });
  const ended = new Promise((ok) => { child.once('exit', ok); });
  stops.set(t, [...(stops.get(t) ?? []), async () => { child.stdin.end(); await ended; }]);
  t.after(() => stopAll(t));
  const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
  return async (command) => {
    child.stdin.write(`${command}\n`);
    return JSON.parse((await lines.next()).value);
  };
}

const started = async (t, options = {}) => {
  const place = install(t);
  options.before?.(place);
  const ask = run(t, options.executable?.(place) ?? place.shop, options.directory?.(place) ?? place.app);
  assert.equal(await ask(`load ${options.library?.(place) ?? place.used}`), 1);
  return { ...place, ask };
};
const entry = (digest, changed = false, loaded = true) => ({ digest, changed, loaded });
const fresh = { problem: '', notes: '', 'shop.exe': entry(SHOP), 'used.dll': entry(ONE), 'idle.dll': entry(ONE, false, false) };

test('the executable, a loaded library and an idle one; nothing of the system', async (t) => {
  const { ask } = await started(t);
  assert.deepEqual(await ask('look'), fresh);
  assert.deepEqual(await ask('look'), fresh);
});

test('the directory in other letters and with slashes', async (t) => {
  const { ask } = await started(t, { directory: ({ app }) => app.toUpperCase().replaceAll('\\', '/') });
  assert.deepEqual(await ask('look'), fresh);
});

test('files replaced after the first look: the digest stays the one of what runs', async (t) => {
  const { shop, used, ask } = await started(t);
  await ask('look');
  replace(used, built('tests/two.dll'));
  replace(shop, OTHER);
  const now = await ask('look');
  assert.deepEqual(now, { ...fresh, 'shop.exe': entry(SHOP, true), 'used.dll': entry(ONE, true) });
  fs.rmSync(used);
  assert.deepEqual((await ask('look'))['used.dll'], entry(ONE, true));
});

test('files replaced before the first look: what runs is found under its new name', async (t) => {
  const { shop, used, idle, ask } = await started(t);
  await sleep(1200);
  for (const file of [used, idle]) replace(file, built('tests/two.dll'));
  replace(shop, OTHER, `${shop}.old`);
  const now = await ask('look');
  assert.deepEqual([now['shop.exe'], now['used.dll'], now['idle.dll']], [entry(SHOP, true), entry(ONE, true), entry('', true, false)]);
  assert.equal(now['shop.exe.old'], undefined, 'the renamed file is not a second part of the release');
  assert.deepEqual(await ask('look'), now);
});

test('kept outside the release, or with nothing in its place', async (t) => {
  const { root, shop, used, ask } = await started(t);
  replace(used, built('tests/two.dll'), path.join(root, 'kept.dll'));
  rename(shop, path.join(root, 'kept.exe'));
  const now = await ask('look');
  assert.deepEqual([now['shop.exe'], now['used.dll']], [entry(SHOP, true), entry(ONE, true)]);
});

test('the whole directory replaced before the first look: the new files are not taken for those that run', async (t) => {
  const { root, app, ask } = await started(t);
  rename(app, path.join(root, 'app.old'));
  fill(app, OTHER, built('tests/two.dll'));
  const now = await ask('look');
  assert.deepEqual([now['shop.exe'], now['used.dll']], [entry('', true), entry('', true)]);
  assert.notEqual(now['idle.dll'].loaded, true);
});

test('the whole directory replaced after the first look', async (t) => {
  const { root, app, ask } = await started(t);
  await ask('look');
  rename(app, path.join(root, 'app.old'));
  assert.deepEqual((await ask('look'))['shop.exe'], entry(SHOP, true), 'gone');
  fill(app, OTHER, built('tests/two.dll'));
  const now = await ask('look');
  assert.deepEqual([now['shop.exe'], now['used.dll'], now['idle.dll']], [entry(SHOP, true), entry(ONE, true), entry(ONE, true, false)]);
});

test('a look keeps no file open that an update has to rename or delete', async (t) => {
  const { root, app, idle, ask } = await started(t);
  await ask('look');
  fs.rmSync(idle);
  rename(app, path.join(root, 'app.old'));
});

test('a file with the same content is no change, an old date hides none', async (t) => {
  const { shop, used, ask } = await started(t);
  await ask('look');
  for (const [file, by] of [[used, built('tests/one.dll')], [shop, PROBE]]) replace(file, by);
  assert.deepEqual(await ask('look'), fresh);
  const { atime, mtime } = fs.statSync(used);
  replace(used, built('tests/two.dll'));
  fs.utimesSync(used, atime, mtime);
  assert.deepEqual((await ask('look'))['used.dll'], entry(ONE, true));
});

test('bytes added to a program that runs', async (t) => {
  const { used, ask } = await started(t);
  await sleep(1200);
  fs.appendFileSync(used, 'more');
  assert.deepEqual((await ask('look'))['used.dll'], entry('', true), 'the file is not what was loaded');
  const later = await started(t);
  await later.ask('look');
  fs.appendFileSync(later.used, 'more');
  assert.deepEqual((await later.ask('look'))['used.dll'], entry(ONE, true));
});

test('a library loaded later: known when nobody touched it, unknown when it was replaced before', async (t) => {
  const two = built('tests/two.dll');
  for (const [touch, expected] of [[() => {}, entry(ONE)], [(f) => replace(f, two), entry('', true)], [(f) => fs.writeFileSync(f, fs.readFileSync(two)), entry('', true)]]) {
    const { idle, ask } = await started(t);
    await ask('look');
    touch(idle);
    await ask(`load ${idle}`);
    assert.deepEqual((await ask('look'))['idle.dll'], expected);
  }
  // Another look between the change and the loading must not make it known.
  const { idle, ask } = await started(t);
  await ask('look');
  replace(idle, two);
  await ask('look');
  await ask(`load ${idle}`);
  assert.deepEqual((await ask('look'))['idle.dll'], entry('', true));
});

test('a plug-in that came after the start', async (t) => {
  const { app, ask } = await started(t);
  await ask('look');
  const plugin = path.join(app, 'plugin.node');
  replace(plugin, built('tests/two.dll'));
  fs.utimesSync(plugin, new Date(), new Date());
  assert.equal((await ask('look'))['plugin.node'], undefined, 'not loaded, not part of the release');
  await sleep(1200);
  await ask('look');
  await ask(`load ${plugin}`);
  assert.deepEqual((await ask('look'))['plugin.node'], entry(TWO), 'in place before the last look at which it was not loaded');
});

test('a library of the release loaded from elsewhere', async (t) => {
  const { root, idle, ask } = await started(t);
  const other = path.join(root, 'IDLE.dll');
  fs.copyFileSync(idle, other);
  assert.equal(await ask(`load ${other}`), 1);
  const now = await ask('look');
  assert.equal(now['idle.dll'].digest, '');
  assert.match(now.notes, /^idle\.dll is loaded from another directory/);
});

test('an executable of that name from elsewhere is not the one of the release', async (t) => {
  const { root, app, shop, used } = install(t);
  const other = path.join(root, 'shop.exe');
  fs.copyFileSync(shop, other);
  const ask = run(t, other, app);
  assert.match((await ask('look')).problem, /nothing under .+ is loaded/);
  await ask(`load ${used}`);
  const now = await ask('look');
  assert.deepEqual([now.problem, now['shop.exe'].digest, now['used.dll'].loaded], ['', '', true]);
});

test('without a directory the release is the executable alone', async (t) => {
  const { shop, ask } = await started(t, { directory: () => '' });
  const expected = { problem: '', notes: '', 'shop.exe': entry(SHOP) };
  assert.deepEqual(await ask('look'), expected);
  assert.deepEqual(await ask('look'), expected);
  replace(shop, OTHER);
  assert.deepEqual(await ask('look'), { ...expected, 'shop.exe': entry(SHOP, true) });
  const late = await started(t, { directory: () => '' });
  replace(late.shop, OTHER);
  assert.deepEqual(await late.ask('look'), { ...expected, 'shop.exe': entry(SHOP, true) }, 'replaced before the first look');
});

test('two files of one name', async (t) => {
  const { ask } = await started(t, {
    before: ({ app }) => {
      fs.mkdirSync(path.join(app, 'a'));
      fs.copyFileSync(built('tests/one.dll'), path.join(app, 'a', 'IDLE.dll'));
      fs.copyFileSync(built('tests/two.dll'), path.join(app, 'a', 'used.dll'));
    },
  });
  const now = await ask('look');
  assert.equal(now['IDLE.dll'].digest, ONE, 'the same content is one artifact');
  assert.equal(now['idle.dll'], undefined);
  assert.deepEqual(now['used.dll'], entry(''), 'another content has no digest');
});

test('a junction to the current release that is switched', async (t) => {
  const current = ({ root }) => path.join(root, 'current');
  const options = {
    before: (place) => fs.symlinkSync(place.app, current(place), 'junction'),
    executable: (place) => path.join(current(place), 'shop.exe'),
    library: (place) => path.join(current(place), 'lib', 'used.dll'),
    directory: current,
  };
  const change = (place) => {
    fill(path.join(place.root, 'next'), OTHER, built('tests/two.dll'));
    fs.rmdirSync(current(place));
    fs.symlinkSync(path.join(place.root, 'next'), current(place), 'junction');
  };
  const seen = await started(t, options);
  assert.deepEqual(await seen.ask('look'), fresh);
  change(seen);
  assert.deepEqual(await seen.ask('look'), { ...fresh, 'shop.exe': entry(SHOP, true), 'used.dll': entry(ONE, true), 'idle.dll': entry(ONE, true, false) });
  const late = await started(t, options);
  change(late);
  const now = await late.ask('look');
  assert.deepEqual([now['shop.exe'], now['used.dll']], [entry(SHOP, true), entry(ONE, true)], 'the kernel still leads to the old directory');
});

test('hard links are the same file', async (t) => {
  const { root, ask } = await started(t, {
    before: ({ root: dir, app }) => {
      for (const name of ['shop.exe', 'lib/used.dll']) fs.linkSync(path.join(app, name), path.join(dir, path.basename(name)));
    },
  });
  // The kernel may know a program by the name under which it was started first.
  const first = run(t, path.join(root, 'shop.exe'), root);
  await first(`load ${path.join(root, 'used.dll')}`);
  assert.deepEqual((await first('look'))['shop.exe'], entry(SHOP));
  assert.deepEqual(await ask('look'), fresh);
});

test('names with odd characters', async (t) => {
  const name = 'zażółć 日本 (x).dll';
  const { app, ask } = await started(t, { before: ({ app: dir }) => fs.copyFileSync(built('tests/one.dll'), path.join(dir, name)) });
  await ask(`load ${path.join(app, name)}`);
  assert.deepEqual((await ask('look'))[name], entry(ONE));
});

test('a directory deeper than 260 characters', async (t) => {
  const { ask } = await started(t, {
    before: ({ app }) => {
      const deep = path.join(app, 'd'.repeat(120), 'e'.repeat(120), 'f'.repeat(120));
      fs.mkdirSync(deep, { recursive: true });
      fs.copyFileSync(built('tests/two.dll'), path.join(deep, 'deep.dll'));
    },
  });
  assert.deepEqual(await ask('look'), { ...fresh, 'deep.dll': entry(TWO, false, false) });
});

test('whether a module and a file are the same', async (t) => {
  const { used, idle, ask } = await started(t);
  assert.equal(await ask(`compare used.dll ${used}`), true);
  assert.equal(await ask(`compare used.dll ${idle}`), false, 'the same bytes, another file');
  assert.equal(await ask(`compare used.dll ${used}.missing`), false);
  const old = replace(used, built('tests/two.dll'));
  assert.deepEqual([await ask(`compare used.dll ${used}`), await ask(`compare used.dll ${old}`)], [false, true]);
});

test('a worker reports the start of its server, and nothing older', async (t) => {
  const { ask } = await started(t);
  const server = await ask('started');
  assert.ok(server.application <= server.now && server.now - server.application < 5000, JSON.stringify(server));
  assert.equal(server.application, server.own, 'this test is another program and does not count');
  assert.ok(server.key.startsWith(`${server.pid}/`));
  await sleep(300);
  await ask('fork');
  await ask('fork');
  const worker = await ask('started');
  assert.notEqual(worker.pid, server.pid);
  assert.deepEqual([worker.key, worker.application], [server.key, server.application]);
  assert.ok(worker.own - server.own >= 250, 'its own start is later');
});

test('one reporter for the same code, the next one when it ends', async (t) => {
  const { app, shop } = install(t);
  const [a, b, c] = [1, 2, 3].map(() => run(t, shop, app));
  const key = 'a'.repeat(60) + process.pid.toString(16).padStart(4, '0');
  const mine = key.split('').reverse().join('');
  assert.deepEqual([await a(`take ${mine}`), await b(`take ${mine}`), await c(`take b${mine.slice(1)}b`), await a(`take ${mine}`)], [true, false, true, true]);
  await a('give');
  assert.equal(await b(`take ${mine}`), true);
  assert.equal(await a(`take ${mine}`), false);
});

test('from C++: log, second start and off', async (t) => {
  const { app } = install(t);
  fs.copyFileSync(built('tests/cpp-app.exe'), path.join(app, 'cpp-app.exe'));
  const start = async (mode) => {
    const env = { ...process.env, AFTORY_COLLECTOR_TOKEN: 'test-token' };
    const { stdout, stderr } = await promisify(execFile)(path.join(app, 'cpp-app.exe'), [app, mode], { env, timeout: 20_000 });
    assert.equal(stderr, '', 'with a log function nothing goes to standard error');
    return stdout.trim().split(/\r?\n/);
  };
  const [on, twice, off] = await Promise.all(['on', 'twice', 'off'].map(start));
  assert.deepEqual(on.slice(0, 2), ['1 - unreachable', 'stopped 0']);
  assert.match(on.join('\n'), /0 reports node .* of installation test to http:\/\/127\.0\.0\.1:9 every 900 s\n0 Aftory could not be reached: /);
  assert.equal(twice[0], '1 - unreachable');
  assert.deepEqual(off, ['0 not_enabled -', 'stopped 0', '0 off (not_enabled)']);
});

test('the manifest names what the collector reports', async (t) => {
  const { root, app, ask } = await started(t);
  const tool = (...args) => promisify(execFile)(built('aftory-native-manifest.exe'), ['--release', 'shop-1', '--version', '1.0 "ż"', '--application-directory', app, ...args]);
  const out = path.join(root, 'manifest ż.json');
  await tool('--application-directory', app.replaceAll('\\', '/'), '--published-at=2026-12-23T18:00:00+01:00', '--exclude', 'IDLE.dll', '--out', out);
  const now = await ask('look');
  const written = fs.readFileSync(out, 'utf8');
  assert.ok(!written.includes('\r'), 'the same bytes as on Linux');
  assert.deepEqual(JSON.parse(written), {
    schemaVersion: 1, releaseExternalId: 'shop-1', versionLabel: '1.0 "ż"', identity: 'sha256 of each executable and shared library', publishedAt: '2026-12-23T18:00:00+01:00',
    artifacts: ['shop.exe', 'used.dll'].map((name) => ({ name, algorithm: 'sha256', digest: now[name].digest })),
  });
  const refused = (...args) => tool(...args).then(() => assert.fail('accepted'), (e) => [e.code, e.stderr.split(/\r?\n/)[0]]);
  assert.deepEqual(await refused('--published-at', 'yesterday'), [2, '--published-at needs a time with an offset.']);
  assert.deepEqual(await refused('--colour', 'blue'), [2, 'An option is not known, or has no value.']);
  fs.mkdirSync(path.join(app, 'other'));
  fs.copyFileSync(built('tests/two.dll'), path.join(app, 'other', 'idle.dll'));
  assert.deepEqual(await refused(), [1, 'It cannot be read, or two different files have this name: idle.dll']);
});

test('names that Windows does not allow in ordinary paths', { skip: execFileSync('cmd', ['/c', 'ver']).toString().includes('Wine') }, async (t) => {
  const { app, ask } = await started(t, { before: ({ app: dir }) => fs.copyFileSync(built('tests/two.dll'), `\\\\?\\${dir}\\odd. `) });
  t.after(() => fs.rmSync(`\\\\?\\${app}\\odd. `, { force: true }));
  assert.deepEqual(await ask('look'), { ...fresh, 'odd. ': entry(TWO, false, false) });
});
