// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The PHP collector on real processes (docs/89): node --test src/CollectorPhp/tests. AFTORY_PHP and AFTORY_PHP_FPM name
// other binaries. PHP knows the times of a file in whole seconds, so the tests wait between writing and starting.

import assert from 'node:assert/strict';
import { execFileSync, spawn } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, renameSync, rmSync, statSync, symlinkSync, utimesSync, writeFileSync, chmodSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { createInterface } from 'node:readline';
import { describe, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { FakeAftory, sleep, until } from '../../../contracts/collector/harness.mjs';
import { startServer } from '../conformance/fastcgi.mjs';

const here = dirname(fileURLToPath(import.meta.url));
const root = join(here, '..');
const PHP = process.env.AFTORY_PHP ?? 'php';
const OLD = new Date('2026-01-01T00:00:00Z');
const TOKEN = 'test-token';
const LIBRARY = 'tree:conformance+library@1.0.0';

const library = (answer) => `<?php\nnamespace Conformance;\n\nfinal class Library\n{\n    public static function ready(): mixed\n    {\n        return '${answer}';\n    }\n}\n`;
const AUTOLOAD = `<?php
spl_autoload_register(static function (string $class): void {
    foreach (['Aftory\\\\Collector\\\\' => 'aftory/collector/src/', 'Conformance\\\\' => 'conformance/library/src/'] as $prefix => $place) {
        if (str_starts_with($class, $prefix)) {
            require __DIR__ . '/' . $place . str_replace('\\\\', '/', substr($class, strlen($prefix))) . '.php';
        }
    }
});
`;

/** Puts a file in place the way an update does: another file under the same name. */
function put(path, text, date) {
  mkdirSync(dirname(path), { recursive: true });
  writeFileSync(`${path}.new`, text);
  if (date) utimesSync(`${path}.new`, date, date);
  renameSync(`${path}.new`, path);
}

function installed(app, packages) {
  put(join(app, 'vendor/composer/installed.json'), JSON.stringify({ packages: [{ name: 'aftory/collector', version: '0.1.0', 'install-path': '../aftory/collector' }, ...packages] }));
}
const libraryPackage = (version = '1.0.0') => ({ name: 'conformance/library', version, 'install-path': '../conformance/library' });

function application(t) {
  const dir = mkdtempSync(join(tmpdir(), 'aftory-php-'));
  chmodSync(dir, 0o755);
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  const app = join(dir, 'app');
  for (const file of ['look.php', 'worker.php', 'visit.php']) put(join(app, file), readFileSync(join(here, file)), OLD);
  cpSync(join(root, 'src'), join(app, 'vendor/aftory/collector/src'), { recursive: true });
  put(join(app, 'vendor/autoload.php'), AUTOLOAD, OLD);
  put(join(app, 'vendor/conformance/library/src/Library.php'), library('one'), OLD);
  put(join(app, 'vendor/conformance/library/src/Idle.php'), '<?php\n', OLD);
  put(join(app, 'extra.php'), "<?php\nconst EXTRA = 1;\n", OLD);
  installed(app, [libraryPackage()]);
  return { dir, app, library: join(app, 'vendor/conformance/library/src/Library.php') };
}

function manifest(app, ...more) {
  const text = execFileSync(PHP, [join(root, 'bin/aftory-collector'), 'manifest', '--release', 'r1', '--version', '1', '--application-directory', app, ...more], { encoding: 'utf8', stdio: 'pipe' });
  return Object.fromEntries(JSON.parse(text).artifacts.map((a) => [a.name, a.digest]));
}

async function fpm(t, a, settings = {}) {
  await sleep(2100);
  const server = await startServer(a.dir, { settings: { 'opcache.file_update_protection': 0, 'opcache.revalidate_freq': 0, ...settings }, env: { ...process.env, AFTORY_COLLECTOR_TOKEN: TOKEN } });
  t.after(() => server.stop());
  mkdirSync(join(a.dir, 'memory'), { recursive: true });
  chmodSync(join(a.dir, 'memory'), 0o777);
  server.look = async (options = {}, run = '') => {
    const { body } = await server.get(join(a.app, 'look.php'), { OPTIONS: JSON.stringify(options), MEMORY: join(a.dir, 'memory/state.json'), RUN: run });
    try {
      return JSON.parse(body);
    } catch {
      throw new Error(body);
    }
  };
  return server;
}

const digests = (look) => Object.fromEntries(Object.entries(look.trees).map(([k, v]) => [k, v.digest]));

describe('PHP-FPM', { concurrency: 4 }, () => {
  test('what runs is what ships: the same trees as in the manifest', async (t) => {
    const a = application(t);
    put(join(a.app, 'readme.txt'), 'no code');
    put(join(a.app, 'vendor/conformance/library/style.css'), 'a {}', OLD);
    installed(a.app, [libraryPackage(), { name: 'p/meta', version: '1.0.0', type: 'metapackage', 'install-path': null }]);
    const release = manifest(a.app);
    assert.deepEqual(Object.keys(release), ['tree:app', LIBRARY], 'neither the collector nor a package without files');
    const server = await fpm(t, a);
    // Symfony's error page includes its style sheets.
    const look = await server.look({}, 'vendor/conformance/library/style.css');
    assert.deepEqual(digests(look), release);
    assert.ok(Object.values(look.trees).every((x) => x.loaded && !x.changed));
    assert.deepEqual(look.notes, []);
  });

  test('a file with another date runs at the next request, and that is what is reported', async (t) => {
    const a = application(t);
    const server = await fpm(t, a);
    await server.look();
    put(a.library, library('two'), new Date('2026-02-02T00:00:00Z'));
    await sleep(1100);
    const look = await server.look();
    assert.equal(look.library, 'two');
    assert.deepEqual(digests(look), manifest(a.app));
    assert.equal(look.trees[LIBRARY].changed, false);
  });

  test('a file with the same date goes on running as it was: the digest of what runs, until the reload', async (t) => {
    const a = application(t);
    const server = await fpm(t, a);
    const before = manifest(a.app);
    await server.look();
    put(a.library, library('two'), OLD);
    await sleep(1100);
    for (let i = 0; i < 2; i++) {
      const look = await server.look();
      assert.equal(look.library, 'one', 'this is PHP, not the collector');
      assert.equal(look.trees[LIBRARY].digest, before[LIBRARY]);
      assert.equal(look.trees[LIBRARY].changed, true);
      assert.equal(look.trees['tree:app'].changed, false);
    }
    await sleep(1100);
    await server.reload();
    const after = await server.look();
    assert.equal(after.library, 'two');
    assert.deepEqual(digests(after), manifest(a.app));
    assert.equal(after.trees[LIBRARY].changed, false);
  });

  test('the same before the first look: nobody can tell, and nobody guesses', async (t) => {
    const a = application(t);
    const server = await fpm(t, a);
    await server.look({ skip: true });
    await sleep(2100);
    put(a.library, library('two'), OLD);
    for (let i = 0; i < 2; i++) {
      const look = await server.look();
      assert.equal(look.library, 'one');
      assert.equal(look.trees[LIBRARY].digest, null);
      assert.match(look.notes[0], /reload PHP-FPM/);
    }
    put(a.library, library('three'), new Date('2026-03-03T00:00:00Z'));
    await sleep(1100);
    assert.deepEqual(digests(await server.look()), manifest(a.app), 'a new date makes PHP compile it, so it is known again');
  });

  test('an update of a package under a cache that never looks: the old package runs', async (t) => {
    const a = application(t);
    const server = await fpm(t, a, { 'opcache.validate_timestamps': 0 });
    const before = manifest(a.app);
    await server.look();
    put(a.library, library('two'));
    installed(a.app, [libraryPackage('2.0.0')]);
    await sleep(1100);
    const look = await server.look();
    assert.equal(look.library, 'one');
    assert.deepEqual(Object.keys(look.trees).sort(), ['tree:app', LIBRARY]);
    assert.deepEqual(look.trees[LIBRARY], { digest: before[LIBRARY], changed: true, loaded: true });
    await sleep(1100);
    await server.reload();
    assert.deepEqual(digests(await server.look()), manifest(a.app));
  });

  test('a removed file that is still in the cache', async (t) => {
    const a = application(t);
    const server = await fpm(t, a, { 'opcache.validate_timestamps': 0 });
    const before = await server.look({}, 'extra.php');
    rmSync(join(a.app, 'extra.php'));
    const look = await server.look();
    assert.deepEqual(look.trees['tree:app'], { digest: before.trees['tree:app'].digest, changed: true, loaded: true });
  });

  test('preloaded code stays, although the cache looks at the other files', async (t) => {
    const a = application(t);
    const server = await fpm(t, a, { 'opcache.preload': a.library, 'opcache.preload_user': 'nobody' });
    const before = manifest(a.app);
    await server.look();
    put(a.library, library('two'));
    await sleep(1100);
    const look = await server.look();
    assert.equal(look.library, 'one');
    assert.deepEqual(look.trees[LIBRARY], { digest: before[LIBRARY], changed: true, loaded: true });
  });

  test('code with an ending of its own has to be named', async (t) => {
    const a = application(t);
    put(join(a.app, 'page.html'), '<?php echo 1;', OLD);
    const server = await fpm(t, a);
    const look = await server.look({}, 'page.html');
    assert.equal(look.trees['tree:app'].digest, null);
    assert.match(look.notes[0], /extensions/);
    const named = await server.look({ extensions: ['html'] }, 'page.html');
    assert.deepEqual(digests(named), manifest(a.app, '--extension', 'html'));
  });

  test('what the application writes for itself is left out, on both sides', async (t) => {
    const a = application(t);
    const release = manifest(a.app, '--exclude', 'var/cache');
    put(join(a.app, 'var/cache/container.php'), '<?php\n', OLD);
    assert.deepEqual(manifest(a.app, '--exclude', 'var/cache/'), release);
    assert.notDeepEqual(manifest(a.app), release);
    const server = await fpm(t, a);
    const look = await server.look({ exclude: ['var/cache'] }, 'var/cache/container.php');
    assert.deepEqual(digests(look), release);
    assert.deepEqual(look.notes, []);
  });

  test('without OPcache every request reads the files', async (t) => {
    const a = application(t);
    const server = await fpm(t, a, { 'opcache.enable': 0 });
    await server.look();
    put(a.library, library('two'), OLD);
    const look = await server.look();
    assert.equal(look.library, 'two');
    assert.deepEqual(digests(look), manifest(a.app));
  });

  test('a cache that hides or outlives a restart is not trusted', async (t) => {
    const a = application(t);
    const hidden = await fpm(t, a, { 'opcache.restrict_api': '/nowhere' });
    assert.match((await hidden.look()).problem, /restrict_api/);
    await hidden.stop();
    rmSync(hidden.socket, { force: true });
    mkdirSync(join(a.dir, 'cache'));
    chmodSync(join(a.dir, 'cache'), 0o777);
    const kept = await fpm(t, a, { 'opcache.file_cache': join(a.dir, 'cache') });
    assert.match((await kept.look()).problem, /file_cache/);
  });

  test('a linked package counts with its real files, and two different copies have no digest', async (t) => {
    const a = application(t);
    const outside = join(a.dir, 'packages/linked');
    put(join(outside, 'a.php'), '<?php\n', OLD);
    mkdirSync(join(a.app, 'vendor/p'), { recursive: true });
    symlinkSync(outside, join(a.app, 'vendor/p/linked'));
    put(join(a.app, 'plugin/vendor/conformance/library/src/Library.php'), library('other'), OLD);
    put(join(a.app, 'plugin/vendor/composer/installed.json'), JSON.stringify({ packages: [libraryPackage()] }));
    installed(a.app, [libraryPackage(), { name: 'p/linked', version: '1.0.0', 'install-path': '../p/linked' }]);
    const server = await fpm(t, a);
    const look = await server.look({}, 'vendor/p/linked/a.php');
    assert.equal(look.trees[LIBRARY].digest, null);
    assert.equal(look.trees['tree:p+linked@1.0.0'].loaded, true);
    assert.ok(look.trees['tree:p+linked@1.0.0'].digest);
    assert.throws(() => manifest(a.app), /copies of one package differ/);
  });
});

/** An application that reports, with a visitor. */
async function reporting(t, answer, settings = {}, options = {}) {
  const a = application(t);
  const aftory = await new FakeAftory(answer).listen();
  t.after(() => aftory.close());
  const server = await fpm(t, a, { 'session.save_path': join(a.dir, 'tmp'), ...settings });
  const started = JSON.stringify({
    enabled: true, endpoint: `http://127.0.0.1:${aftory.port}`, installationExternalId: 'i1', nodeExternalId: 'n1', applicationDirectory: a.app, ...options,
  });
  const visit = async (extra = {}) => {
    const from = performance.now();
    const { body, errors } = await server.get(join(a.app, 'visit.php'), { SETTINGS: started, ...extra });
    const [first, ...lines] = body.split('\n');
    return { took: performance.now() - from, status: JSON.parse(first), lines, errors };
  };
  return { ...a, aftory, server, visit };
}

describe('reports from requests', { concurrency: 4 }, () => {
  test('a reload in the second of the start is a reload, although PHP tells the same start', async (t) => {
    const r = await reporting(t, undefined, {}, { heartbeatInterval: 10 });
    const page = readFileSync(join(r.app, 'visit.php'), 'utf8');
    const next = async (what) => {
      const sent = r.aftory.requests.length;
      await until(async () => {
        await r.visit().catch(() => {});
        return r.aftory.requests.length > sent;
      }, what);
      return JSON.parse(r.aftory.requests.at(-1).body);
    };
    await next('the first report');
    for (let i = 0; i < 8; i++) {
      await sleep(1000 - (Date.now() % 1000));
      r.server.child.kill('SIGUSR2');
      const before = await next('a report after the reload');
      put(join(r.app, 'visit.php'), `${page}// ${i}\n`, OLD);
      r.server.child.kill('SIGUSR2');
      const after = await next('a report after the second reload');
      if (after.processStartedAt === before.processStartedAt) {
        const app = after.artifacts.find((x) => x.name === 'tree:app');
        assert.equal(app.digest, manifest(r.app)['tree:app'], 'the page that runs, not the one before');
        assert.ok(!app.diskChangedSinceStartup);
        return;
      }
    }
    assert.fail('never two starts in one second');
  });

  test('many requests, one report; the visitor never waits for Aftory', async (t) => {
    const r = await reporting(t, () => null, {}, { requestTimeout: 3 });
    const first = await r.visit({ HTTP_COOKIE: 'PHPSESSID=abc' });
    assert.ok(first.took < 1500, `the first visitor waited ${first.took} ms`);
    assert.deepEqual(first.lines, ['later shutdown function'], 'output of the application at its very end arrives');
    await until(() => r.aftory.requests.length === 1, 'the report');
    const others = await Promise.all(Array.from({ length: 10 }, () => r.visit({ HTTP_COOKIE: 'PHPSESSID=abc' })));
    assert.ok(others.every((o) => o.took < 1500), 'neither do others, also those of the same session');
    assert.equal(r.aftory.requests.length, 1);
    await until(async () => (await r.visit()).status.lastFailure === 'timeout', 'the time limit');
  });

  test('messages reach the log although the report comes after the end of the request', async (t) => {
    const r = await reporting(t, () => ({ status: 202, body: '{"validation":"quarantined","validationReasons":["node_unknown"]}' }));
    await r.visit();
    await until(() => r.aftory.requests.length === 1, 'the report');
    await sleep(300);
    for (let i = 0; i < 5; i++) await r.visit();
    await sleep(500);
    assert.equal(r.server.stderr.split('node_unknown').length, 2, 'once');
    assert.ok(!r.server.stderr.includes(TOKEN));
  });

  test('a new server start is a new observation at once', async (t) => {
    const r = await reporting(t);
    await r.visit();
    await until(() => r.aftory.requests.length === 1, 'the report');
    await sleep(1100);
    await r.server.reload();
    await r.visit();
    await until(() => r.aftory.requests.length === 2, 'the report after the reload');
    const [a, b] = r.aftory.requests.map((q) => JSON.parse(q.body));
    assert.ok(Date.parse(b.processStartedAt) > Date.parse(a.observedAt) - 1000);
    assert.notEqual(b.eventId, a.eventId);
  });

  test('its files are private, and somebody else\'s directory is not used', async (t) => {
    const r = await reporting(t);
    await r.visit();
    await until(() => r.aftory.requests.length === 1, 'the report');
    await until(async () => (await r.visit()).status.lastDeliveredAt, 'the state');
    const [folder] = readdirSync(join(r.dir, 'tmp')).filter((f) => f.startsWith('aftory-collector-'));
    assert.equal(statSync(join(r.dir, 'tmp', folder)).mode & 0o777, 0o700);
    for (const file of readdirSync(join(r.dir, 'tmp', folder)).filter((f) => f.endsWith('.json'))) {
      assert.equal(statSync(join(r.dir, 'tmp', folder, file)).mode & 0o077, 0, file);
      assert.ok(!readFileSync(join(r.dir, 'tmp', folder, file), 'utf8').includes(TOKEN), 'no token in it');
    }
    chmodSync(join(r.dir, 'tmp', folder), 0o777);
    const { status } = await r.visit();
    assert.equal(status.lastFailure, 'state_unavailable');
  });

  test('broken settings, an error handler that throws and a second start leave the page alone', async (t) => {
    const r = await reporting(t);
    for (const wrong of ['{"enabled":true}', '{"enabled":true,"endpoint":["x"]}', '{"enabled":true,"unknown":1}', '{}']) {
      const { status } = await r.visit({ SETTINGS: wrong });
      assert.equal(status.enabled, false);
      assert.ok(status.disabledReason);
    }
    assert.equal(r.aftory.requests.length, 0);
  });
});

async function worker(t, a, options = {}, args = []) {
  await sleep(2100);
  const settings = JSON.stringify({ enabled: true, endpoint: 'http://127.0.0.1:9', installationExternalId: 'i1', nodeExternalId: 'n1', applicationDirectory: a.app, ...options });
  const child = spawn(PHP, [...args, join(a.app, 'worker.php'), settings], { env: { ...process.env, AFTORY_COLLECTOR_TOKEN: TOKEN }, stdio: ['pipe', 'pipe', 'inherit'] });
  t.after(() => child.kill());
  const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
  return async (command) => {
    child.stdin.write(`${command}\n`);
    return JSON.parse((await lines.next()).value);
  };
}

describe('long-lived processes', { concurrency: 4 }, () => {
  test('keep what they loaded; what is loaded after a swap is unknown', async (t) => {
    const a = application(t);
    const release = manifest(a.app);
    const ask = await worker(t, a);
    const first = await ask('look');
    assert.deepEqual(digests(first), release);
    put(a.library, library('one'));
    assert.equal((await ask('look')).trees[LIBRARY].changed, false, 'the same content under a new date is no change');
    put(a.library, library('two'), OLD);
    const swapped = await ask('look');
    assert.deepEqual(swapped.trees[LIBRARY], { digest: release[LIBRARY], changed: true, loaded: true });
    assert.equal(swapped.trees['tree:app'].changed, false);
    put(join(a.app, 'extra.php'), "<?php\nconst EXTRA = 2;\n", OLD);
    await sleep(1100);
    await ask('include extra.php');
    assert.equal((await ask('look')).trees['tree:app'].digest, null);
  });

  test('files that changed between the start and the first look', async (t) => {
    const a = application(t);
    const ask = await worker(t, a);
    await sleep(2100);
    put(a.library, library('two'), OLD);
    const look = await ask('look');
    assert.deepEqual(look.trees[LIBRARY], { digest: null, changed: true, loaded: true });
    assert.ok(look.trees['tree:app'].digest);
  });

  test('a link to the current release that is switched', async (t) => {
    const a = application(t);
    const link = join(a.dir, 'current');
    symlinkSync(a.app, link);
    const ask = await worker(t, a, { applicationDirectory: link });
    const release = digests(await ask('look'));
    cpSync(a.app, join(a.dir, 'next'), { recursive: true });
    symlinkSync(join(a.dir, 'next'), `${link}.new`);
    renameSync(`${link}.new`, link);
    const look = await ask('look');
    assert.deepEqual(digests(look), release);
    assert.ok(Object.values(look.trees).every((x) => x.changed));
  });

  test('a forked child reports the start of its parent', async (t) => {
    const a = application(t);
    const ask = await worker(t, a);
    await sleep(2100);
    const child = await ask('fork');
    assert.equal(child.application, child.parent);
    assert.equal(child.sameId, true);
    assert.ok(child.own >= child.parent + 2);
  });

  test('workers with the same code: one reports, and the next one when it ends', async (t) => {
    const a = application(t);
    const aftory = await new FakeAftory().listen();
    t.after(() => aftory.close());
    put(join(a.app, 'loop.php'), `<?php
require __DIR__ . '/vendor/autoload.php';
Aftory\\Collector\\Collector::start(json_decode($argv[1], true));
$children = [];
for ($i = 0; $i < 2; $i++) {
    if (($child = pcntl_fork()) === 0) {
        while (true) { Aftory\\Collector\\Collector::tick(); usleep(20000); }
    }
    $children[] = $child;
}
echo json_encode($children), "\\n";
foreach ($children as $child) { pcntl_waitpid($child, $status); }
`, OLD);
    await sleep(2100);
    const settings = JSON.stringify({ enabled: true, endpoint: `http://127.0.0.1:${aftory.port}`, installationExternalId: 'i1', nodeExternalId: 'n1', applicationDirectory: a.app, heartbeatInterval: 10 });
    const env = { ...process.env, AFTORY_COLLECTOR_TOKEN: TOKEN, TMPDIR: a.dir };
    const child = spawn(PHP, [join(a.app, 'loop.php'), settings], { env, stdio: ['ignore', 'pipe', 'inherit'] });
    const children = JSON.parse((await createInterface({ input: child.stdout })[Symbol.asyncIterator]().next()).value);
    t.after(() => { for (const pid of children) try { process.kill(pid, 'SIGKILL'); } catch { /* it ended already */ } });
    await until(() => aftory.requests.length === 1, 'the first report', 20_000);
    await sleep(1500);
    assert.equal(aftory.requests.length, 1, 'two workers, one report');
    const reporter = Number(JSON.parse(aftory.requests[0].body).eventId.split('-').at(-1));
    assert.ok(children.includes(reporter));
    process.kill(reporter, 'SIGKILL');
    await until(() => aftory.requests.length === 2, 'the report of the other one', 20_000);
    assert.notEqual(JSON.parse(aftory.requests[1].body).eventId.split('-').at(-1), String(reporter));
  });

  test('what only another worker has loaded is reported too', async (t) => {
    // docs/108 §4: the reporter alone would leave the library "not seen" for ever.
    const a = application(t);
    const aftory = await new FakeAftory().listen();
    t.after(() => aftory.close());
    put(join(a.app, 'loop.php'), `<?php
require __DIR__ . '/vendor/autoload.php';
Aftory\\Collector\\Collector::start(json_decode($argv[1], true));
$children = [];
for ($i = 0; $i < 2; $i++) {
    if (($child = pcntl_fork()) === 0) {
        if ($i === 1) { Conformance\\Library::ready(); sleep(3); }
        while (true) { Aftory\\Collector\\Collector::tick(); usleep(20000); }
    }
    $children[] = $child;
}
echo json_encode($children), "\\n";
foreach ($children as $child) { pcntl_waitpid($child, $status); }
`, OLD);
    await sleep(2100);
    const settings = JSON.stringify({ enabled: true, endpoint: `http://127.0.0.1:${aftory.port}`, installationExternalId: 'i1', nodeExternalId: 'n1', applicationDirectory: a.app, heartbeatInterval: 60 });
    const child = spawn(PHP, [join(a.app, 'loop.php'), settings], { env: { ...process.env, AFTORY_COLLECTOR_TOKEN: TOKEN, TMPDIR: a.dir }, stdio: ['ignore', 'pipe', 'inherit'] });
    const children = JSON.parse((await createInterface({ input: child.stdout })[Symbol.asyncIterator]().next()).value);
    t.after(() => { for (const pid of children) try { process.kill(pid, 'SIGKILL'); } catch { /* it ended already */ } });
    await until(() => aftory.requests.length === 2, 'a report of each', 30_000);
    const events = aftory.requests.map((r) => JSON.parse(r.body));
    assert.deepEqual(events.map((e) => Number(e.eventId.split('-').at(-1))), children);
    assert.deepEqual(events.map((e) => e.artifacts.find((x) => x.name === LIBRARY).loaded), [false, true]);
  });
});

test('the tree digest has the values every collector has to give', () => {
  const { cases, refused } = JSON.parse(readFileSync(join(root, '../../contracts/collector/tree-digest.v1.json'), 'utf8'));
  const lists = [
    ...cases.map((c) => [c.name, c.digest, c.files.map((f) => [f.path, f.content])]),
    ...refused.filter((c) => new Set(c.files.map((f) => f.path)).size === c.files.length).map((c) => [c.name, null, c.files.map((f) => [f.path, f.content ?? null, f.sha256 ?? null])]),
  ];
  const code = `require $argv[1]; foreach (json_decode(stream_get_contents(STDIN), true) as [$name, $digest, $files]) {
    $list = []; foreach ($files as $f) { $list[$f[0]] = isset($f[1]) ? hash('sha256', $f[1]) : ($f[2] ?? null); }
    if (Aftory\\Collector\\Release::treeDigest($list) !== $digest) { echo $name, "\\n"; } }`;
  assert.equal(execFileSync(PHP, ['-r', code, join(root, 'src/Release.php')], { input: JSON.stringify(lists), encoding: 'utf8' }), '');
});

test('the token is not in what PHP prints of the settings', () => {
  const code = `require $argv[1]; $s = Aftory\\Collector\\Settings::read(json_decode($argv[2], true)); var_dump($s); print_r($s); if ($s->disabledReason !== null) { exit(1); }`;
  const settings = JSON.stringify({ enabled: true, endpoint: 'https://aftory.example', installationExternalId: 'i1', nodeExternalId: 'n1', applicationDirectory: here });
  const out = execFileSync(PHP, ['-r', code, join(root, 'src/Settings.php'), settings], { encoding: 'utf8', env: { ...process.env, AFTORY_COLLECTOR_TOKEN: TOKEN } });
  assert.ok(!out.includes(TOKEN));
  assert.ok(existsSync(join(root, 'composer.json')));
});
