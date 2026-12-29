// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Who reports among several processes, and what is in the event. Delivery itself is tested by contracts/collector.
'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const { createServer } = require('node:http');
const path = require('node:path');
const { test } = require('node:test');
const { Collector, METHOD } = require('../lib/collector.js');
const { startTimes } = require('../lib/process.js');
const { Turn } = require('../lib/turn.js');
const { describe, folder, run, write } = require('./support.js');

const SETTINGS = {
  enabled: true, disabledReason: null, ingestUrl: 'http://127.0.0.1:9/', origin: 'http://127.0.0.1:9', token: 'test-token', installation: 'north-prod', node: 'web-1',
  claimedRelease: 'shop-1', directory: '/srv/app', heartbeat: 900, timeout: 1, maxRetryDelay: 300, maxQueued: 10, maxEventBytes: 1024 * 1024,
};
const artifact = (name, more = {}) => ({ name, digest: 'a'.repeat(64), changed: false, loaded: true, ...more });
const RELEASE = [artifact('tree:app'), artifact('tree:lib@1.0.0', { loaded: false })];
const CHANGED = [artifact('tree:app', { changed: true }), RELEASE[1]];
const STARTED = { own: 1_766_000_000_250, application: 1_766_000_000_250, key: '1/2' };

function collector(t, artifacts, { locks, pid, log, started = STARTED, stale = 60_000 } = {}) {
  const turn = new Turn(stale, locks ?? path.join(folder(t), 'locks'), pid);
  const observer = { notes: [], observe: async () => artifacts() };
  return { turn, c: new Collector(SETTINGS, { observer, turn, started, log }) };
}

/** The event as it goes out: a server that answers like Aftory. */
async function sent(t, make) {
  const events = [];
  const server = createServer((request, response) => {
    let body = '';
    request.on('data', (d) => { body += d; }).on('end', () => {
      events.push(JSON.parse(body));
      response.writeHead(202).end('{}');
    });
  });
  await new Promise((r) => { server.listen(0, '127.0.0.1', r); });
  t.after(() => server.close());
  await make(`http://127.0.0.1:${server.address().port}`, events);
  return events;
}

test('event', async (t) => {
  const events = await sent(t, async (origin) => {
    const turn = new Turn(60_000, path.join(folder(t), 'locks'));
    const c = new Collector({ ...SETTINGS, ingestUrl: `${origin}/x` }, { observer: { notes: [], observe: async () => RELEASE }, turn, started: STARTED });
    assert.equal(await c.observe(), true);
    await c.deliver();
    assert.equal(c.status.lastFailure, null);
  });
  const [{ eventId, observedAt, ...event }] = events;
  assert.match(eventId, /^node-web-1-1766000000250-\d+-\d+$/);
  assert.ok(Math.abs(Date.parse(observedAt) - Date.now()) < 10_000);
  assert.deepEqual(event, {
    schemaVersion: 1, kind: 'runtime', installationExternalId: 'north-prod', nodeExternalId: 'web-1', claimedReleaseExternalId: 'shop-1',
    processStartedAt: '2025-12-17T19:33:20.250Z', method: METHOD, runtime: `Node.js ${process.versions.node}`,
    artifacts: [{ name: 'tree:app', algorithm: 'sha256', digest: 'a'.repeat(64), diskChangedSinceStartup: false },
      { name: 'tree:lib@1.0.0', algorithm: 'sha256', digest: 'a'.repeat(64), diskChangedSinceStartup: false, loaded: false }],
  });
});

test('one of the same reports, and everyone who differs', async (t) => {
  const locks = path.join(folder(t), 'locks');
  let now = RELEASE;
  // What is loaded differs from worker to worker; the release does not.
  const [first, second, other] = [
    collector(t, () => now, { locks }), collector(t, () => now.map((a) => ({ ...a, loaded: true })), { locks }), collector(t, () => CHANGED, { locks }),
  ];
  assert.deepEqual([await first.c.observe(), await second.c.observe(), await other.c.observe()], [true, false, true]);
  assert.deepEqual([first, second, other].map((x) => x.c.status.standby), [false, true, false]);
  assert.equal(await first.c.observe(), true, 'the reporter stays the reporter');
  await first.turn.giveUp();
  assert.equal(await second.c.observe(), true, 'somebody goes on when the first one ends');
  assert.equal(await first.c.observe(), false);
  await other.turn.giveUp();
  now = CHANGED;
  assert.deepEqual([await second.c.observe(), await first.c.observe()], [true, false], 'one reports the change');
});

test('what only another worker has loaded is reported too', async (t) => {
  // docs/108 §4: the reporter alone would leave the library "not seen" for ever.
  const locks = path.join(folder(t), 'locks');
  let validation = 'quarantined';
  const server = createServer((q, r) => { q.resume(); q.on('end', () => r.writeHead(202).end(JSON.stringify({ validation }))); });
  await new Promise((r) => { server.listen(0, '127.0.0.1', r); });
  t.after(() => server.close());
  const make = (artifacts) => {
    const turn = new Turn(60_000, locks);
    t.after(() => turn.giveUp());
    const settings = { ...SETTINGS, ingestUrl: `http://127.0.0.1:${server.address().port}/x` };
    return new Collector(settings, { observer: { notes: [], observe: async () => artifacts }, turn, started: STARTED, log: { info: () => {}, warn: () => {} } });
  };
  const [first, second] = [make(RELEASE), make(RELEASE.map((a) => ({ ...a, loaded: true })))];
  assert.deepEqual([await first.observe(), await second.observe()], [true, false], 'the reporter first');
  await first.deliver();
  assert.equal(await second.observe(), false, 'what is quarantined does not count');
  validation = 'accepted';
  await first.observe();
  await first.deliver();
  assert.equal(await second.observe(), true);
  assert.equal(second.status.standby, true);
  assert.equal(await second.observe(), true, 'until it has arrived');
  await second.deliver();
  assert.equal(await second.observe(), false, 'once is enough');
  assert.equal(await first.observe(), true);
});

test('a reporter that ended without a word, or hangs', async (t) => {
  const locks = path.join(folder(t), 'locks');
  const { spawnSync } = require('node:child_process');
  const { pid } = spawnSync(process.execPath, ['-e', '']);
  assert.equal(await collector(t, () => RELEASE, { locks, pid }).c.observe(), true);
  const second = collector(t, () => RELEASE, { locks });
  assert.equal(await second.c.observe(), true, 'its process is gone');
  const [file] = fs.readdirSync(locks);
  fs.utimesSync(path.join(locks, file), 1e9, 1e9);
  assert.equal(await collector(t, () => RELEASE, { locks }).c.observe(), true, 'it did not renew the file');
  assert.equal(await second.c.observe(), false);
});

test('a directory of somebody else is not used', { skip: process.platform === 'win32' }, async (t) => {
  const locks = path.join(folder(t), 'locks');
  fs.mkdirSync(locks);
  fs.chmodSync(locks, 0o777);
  assert.deepEqual([await collector(t, () => RELEASE, { locks }).c.observe(), await collector(t, () => RELEASE, { locks }).c.observe()], [true, true]);
  assert.deepEqual(fs.readdirSync(locks), []);
});

test('an observation that fails sends nothing and names no path', async (t) => {
  const lines = [];
  const log = { info: (l) => lines.push(l), warn: (l) => lines.push(l) };
  const { c } = collector(t, () => { throw Object.assign(new Error('/srv/secret/path'), { code: 'EACCES' }); }, { log });
  assert.equal(await c.observe(), false);
  assert.deepEqual([c.status.lastFailure, c.status.queued], ['not_observed', 0]);
  assert.ok(!lines.join().includes('secret'));
});

test('a worker reports the start of its primary', { skip: process.platform !== 'linux' }, () => {
  const alone = startTimes(false);
  assert.ok(Math.abs(alone.application - (Date.now() - process.uptime() * 1000)) < 100);
  const worker = startTimes(true, process.ppid);
  assert.ok(worker.application <= worker.own);
  assert.equal(startTimes(true, 2 ** 30).application, null, 'unknown is not this process');
});

test('a real cluster: one report for all workers, with the start of the primary', { skip: process.platform !== 'linux' }, async (t) => {
  const root = folder(t);
  write(root, {
    'package.json': describe('shop', '1.0.0'),
    'main.cjs': `
const cluster = require('node:cluster');
if (cluster.isPrimary) {
  console.log(JSON.stringify(Date.now() - process.uptime() * 1000));
  setTimeout(() => { for (let i = 0; i < 3; i++) cluster.fork(); }, 1500);
  let done = 0;
  cluster.on('message', (_, m) => { console.log(JSON.stringify(m)); if (++done === 3) process.exit(); });
} else {
  const { start } = require(process.env.SDK);
  const c = start({ enabled: true, endpoint: process.env.AFTORY, installationExternalId: 'n', nodeExternalId: 'w', applicationDirectory: __dirname });
  const timer = setInterval(() => { if (c.status.lastDeliveredAt || c.status.standby) { clearInterval(timer); process.send(c.status); } }, 50);
}`,
  });
  let started, statuses;
  const events = await sent(t, async (origin) => {
    [started, ...statuses] = await run(path.join(root, 'main.cjs'), { env: { AFTORY: origin, AFTORY_COLLECTOR_TOKEN: 'test-token', TMPDIR: root } });
  });
  assert.equal(events.length, 1);
  assert.deepEqual(statuses.map((s) => s.standby).sort(), [false, true, true]);
  assert.ok(Math.abs(Date.parse(events[0].processStartedAt) - started) < 200, 'the workers are 1.5 s younger');
});
