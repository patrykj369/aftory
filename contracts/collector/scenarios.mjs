// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// What every Collector SDK does, whatever its language (PSCP-105, docs/85 §2 and §3). Each scenario starts a real
// process and looks at it from outside. Times are checked from below exactly and from above with room for a busy machine.

import assert from 'node:assert/strict';
import { hostname } from 'node:os';
import { FakeAftory, sleep, until } from './harness.mjs';

const LONG = 3600;
const INSTALLATION = 'conformance-prod';
const NODE = 'conformance-01';
const CLAIMED = 'conformance-app-1';
const MAX_EVENT = 1024 * 1024;

const base = (server, more = {}) => ({
  enabled: true, endpoint: `http://127.0.0.1:${server.port}`, installationExternalId: INSTALLATION, nodeExternalId: NODE, heartbeatSeconds: LONG, ...more,
});
const eventOf = (request) => JSON.parse(request.body);
const accepted = () => ({ status: 202 });
const always = (status, headers) => () => ({ status, headers, body: '{"title":"refused"}' });
const identity = (e) => e.artifacts.map((a) => [a.name, a.mvid ?? null, a.digest ?? null]);

/** Off, for this reason, and nobody was called. */
const staysOff = (reason, change, env) => async (run) => {
  const server = await run.server(accepted);
  const app = await run.start({ ...base(server), ...change }, { env });
  // Settings are read next to the application, not before it, so the reason may come a moment after the start.
  await sleep(2000);
  const status = await app.status();
  assert.equal(status.enabled, false);
  assert.equal(status.disabledReason, run.sdk.known(run.id, reason));
  assert.equal(server.requests.length, 0, 'a collector that is off must not call anybody');
};

/** Refused for good: one request, one lost event, no retry. */
const refused = (status, failure) => async (run) => {
  const server = await run.server(always(status));
  const app = await run.start(base(server));
  const after = await until(async () => {
    const s = await app.status();
    return s.dropped > 0 && s;
  }, 'the event to be dropped');
  assert.equal(after.lastFailure, failure);
  assert.equal(after.queued, 0);
  await sleep(4000);
  assert.equal(server.requests.length, 1, `an event refused with ${status} is not sent again`);
};

export const scenarios = {
  // --- Consent and settings (docs/85 §2) ---
  'off-by-default': staysOff('not_enabled', { enabled: undefined }),
  'opt-out-1': staysOff('opted_out', {}, { AFTORY_COLLECTOR_DISABLED: '1' }),
  'opt-out-true': staysOff('opted_out', {}, { AFTORY_COLLECTOR_DISABLED: ' TRUE ' }),
  'opt-out-yes': staysOff('opted_out', {}, { AFTORY_COLLECTOR_DISABLED: 'yes' }),
  'endpoint-missing': staysOff('endpoint_invalid', { endpoint: undefined }),
  'endpoint-plain-http': staysOff('endpoint_invalid', { endpoint: 'http://aftory.example' }),
  'endpoint-with-credentials': staysOff('endpoint_invalid', { endpoint: 'https://user:secret@aftory.example' }),
  'token-missing': staysOff('token_missing', {}, { AFTORY_COLLECTOR_TOKEN: null }),
  'installation-missing': staysOff('identity_invalid', { installationExternalId: undefined }),
  'heartbeat-too-short': staysOff('heartbeat_invalid', { heartbeatSeconds: 9 }),
  'heartbeat-too-long': staysOff('heartbeat_invalid', { heartbeatSeconds: 86_401 }),

  // --- The event (docs/85 §3.1) ---
  'first-observation': async (run) => {
    const server = await run.server(accepted);
    // An address with a path: Aftory may stand behind one.
    const settings = base(server, { claimedReleaseExternalId: CLAIMED });
    const app = await run.start({ ...settings, endpoint: `${settings.endpoint}/aftory/` });
    const status = await until(async () => {
      const s = await app.status();
      return s.lastDeliveredAt && s;
    }, 'the first delivery');
    const [request] = server.requests;
    assert.equal(request.method, 'POST');
    assert.equal(request.url, '/aftory/api/v1/ingest/events');
    assert.equal(request.headers.authorization, `Bearer ${run.token}`);
    assert.match(request.headers['content-type'], /^application\/json\b/);
    assert.match(request.headers['user-agent'], /^aftory-collector(-[a-z]+)?\/\d/);
    assert.equal(request.headers.cookie, undefined);
    const event = eventOf(request);
    assert.equal(event.kind, 'runtime');
    assert.equal(event.installationExternalId, INSTALLATION);
    assert.equal(event.nodeExternalId, NODE);
    assert.equal(event.claimedReleaseExternalId, CLAIMED);
    assert.ok(event.artifacts.some((a) => a.loaded !== false && a.digest), 'at least one loaded artifact with a digest');
    assert.ok(Date.parse(event.processStartedAt) <= Date.parse(event.observedAt), 'the process started before it was observed');
    assert.ok(Math.abs(Date.parse(event.processStartedAt) - app.startedAt) < 5000, 'the start time is the one of this process');
    assert.deepEqual({ ...status, lastObservedAt: null, lastDeliveredAt: null, lastFailureAt: null }, {
      enabled: true, disabledReason: null, lastObservedAt: null, lastDeliveredAt: null, lastFailure: null, lastFailureAt: null, consecutiveFailures: 0, queued: 0, dropped: 0,
    });
  },
  'default-node-name': async (run) => {
    const server = await run.server(accepted);
    await run.start(base(server, { nodeExternalId: undefined }));
    await until(() => server.requests.length, 'the first event');
    assert.equal(eventOf(server.requests[0]).nodeExternalId, hostname().toLowerCase());
  },
  'opt-out-other-value': async (run) => {
    const server = await run.server(accepted);
    await run.start(base(server), { env: { AFTORY_COLLECTOR_DISABLED: 'false' } });
    await until(() => server.requests.length, 'the first event');
  },
  heartbeat: async (run) => {
    const server = await run.server(accepted);
    await run.start(base(server, { heartbeatSeconds: 10 }));
    await until(() => server.requests.length === 2, 'the second observation', 25_000);
    const [first, second] = server.requests.map(eventOf);
    assert.notEqual(second.eventId, first.eventId, 'every observation is an event of its own');
    assert.equal(second.processStartedAt, first.processStartedAt);
    const apart = Date.parse(second.observedAt) - Date.parse(first.observedAt);
    assert.ok(apart >= 9500, `observed again after ${apart} ms`);
    assert.deepEqual(identity(second), identity(first), 'the same process has the same identity');
  },
  'file-replaced-without-restart': async (run) => {
    const server = await run.server(accepted);
    await run.start(base(server, { heartbeatSeconds: 10 }));
    await until(() => server.requests.length, 'the first event');
    const { name, newDigest } = await run.sdk.replaceLoadedFile(run.dir);
    await until(() => server.requests.length === 2, 'the second observation', 25_000);
    const [before, after] = server.requests.map((r) => eventOf(r).artifacts.find((a) => a.name === name));
    assert.ok(before.digest && !before.diskChangedSinceStartup && before.loaded !== false, `${name} is loaded and unchanged at first`);
    assert.equal(after.diskChangedSinceStartup, true, 'the change is reported');
    assert.notEqual(after.digest, newDigest, 'the new file is not what the process runs');
    assert.ok(after.digest === null || after.digest === undefined || after.digest === before.digest);
    assert.equal(after.mvid, before.mvid);
  },
  'event-too-large': async (run) => {
    const server = await run.server(accepted);
    const app = await run.start(base(server), { before: (dir) => run.sdk.fill(dir, MAX_EVENT) });
    const status = await until(async () => {
      const s = await app.status();
      return s.lastFailure && s;
    }, 'the observation to be refused', 30_000);
    assert.equal(status.lastFailure, 'too_large');
    assert.equal(status.queued, 0);
    assert.equal(server.requests.length, 0);
  },

  // --- Delivery (docs/85 §3.2) ---
  'server-error-is-retried': async (run) => {
    const server = await run.server((n) => ({ status: n <= 2 ? 503 : 202 }));
    const app = await run.start(base(server));
    await until(() => server.requests.length === 3, 'the third attempt', 25_000);
    const [a, b, c] = server.requests;
    assert.equal(b.body, a.body, 'a retry is the same event, byte for byte');
    assert.equal(c.body, a.body);
    assert.ok(b.at - a.at >= 1550, `first retry after ${b.at - a.at} ms, expected 2 s less 20%`);
    assert.ok(c.at - b.at >= 3150, `second retry after ${c.at - b.at} ms, expected 4 s less 20%`);
    const status = await until(async () => {
      const s = await app.status();
      return s.queued === 0 && s.lastDeliveredAt && s;
    }, 'the delivery');
    assert.equal(status.consecutiveFailures, 0);
    assert.equal(status.lastFailure, null);
    assert.equal(status.dropped, 0);
  },
  'retry-after': async (run) => {
    const server = await run.server((n) => (n === 1 ? { status: 429, headers: { 'Retry-After': '4' } } : { status: 202 }));
    const app = await run.start(base(server));
    await until(() => server.requests.length === 1, 'the first attempt');
    await until(async () => (await app.status()).lastFailure === 'rate_limited', 'the status to say so', 3000);
    await until(() => server.requests.length === 2, 'the second attempt');
    const wait = server.requests[1].at - server.requests[0].at;
    assert.ok(wait >= 3950, `tried again after ${wait} ms, Aftory asked for 4 s`);
  },
  'retry-after-is-capped': async (run) => {
    const server = await run.server((n) => (n === 1 ? { status: 429, headers: { 'Retry-After': '86400' } } : { status: 202 }));
    await run.start(base(server, { maxRetryDelaySeconds: 2 }));
    await until(() => server.requests.length === 2, 'the second attempt', 10_000);
  },
  'unauthorised-is-dropped': refused(401, 'unauthorized'),
  'forbidden-is-dropped': refused(403, 'forbidden'),
  'bad-request-is-dropped': refused(400, 'rejected'),
  'conflict-is-dropped': refused(409, 'rejected'),
  'too-large-answer-is-dropped': refused(413, 'rejected'),
  'heartbeat-after-refusal': async (run) => {
    const server = await run.server((n) => ({ status: n === 1 ? 401 : 202 }));
    const app = await run.start(base(server, { heartbeatSeconds: 10 }));
    await until(async () => (await app.status()).lastDeliveredAt, 'the next heartbeat to try again', 25_000);
    assert.equal(server.requests.length, 2);
    assert.notEqual(server.requests[1].body, server.requests[0].body, 'a new observation, not the refused one');
  },
  'redirect-is-not-followed': async (run) => {
    const other = await run.server(accepted);
    const server = await run.server(always(307, { Location: `http://127.0.0.1:${other.port}/api/v1/ingest/events` }));
    const app = await run.start(base(server));
    await until(async () => (await app.status()).dropped > 0, 'the event to be dropped');
    await sleep(500);
    assert.equal(other.requests.length, 0, 'the token must not follow a redirect');
    assert.equal(server.requests.length, 1);
  },
  timeout: async (run) => {
    const server = await run.server((n) => (n === 1 ? null : { status: 202 }));
    const app = await run.start(base(server, { requestTimeoutSeconds: 1 }));
    await until(async () => (await app.status()).lastFailure === 'timeout', 'the time limit', 8000);
    await until(async () => (await app.status()).lastDeliveredAt, 'the delivery after it');
    assert.equal(server.requests[1].body, server.requests[0].body);
  },
  'unreachable-then-back': async (run) => {
    const reserved = await new FakeAftory().listen();
    await reserved.close();
    const app = await run.start(base(reserved));
    await until(async () => (await app.status()).lastFailure === 'unreachable', 'the failure');
    const server = await new FakeAftory(accepted).listen(reserved.port);
    run.onEnd(() => server.close());
    await until(async () => (await app.status()).lastDeliveredAt, 'the delivery', 25_000);
    assert.equal(server.requests.length, 1);
  },
  'queue-drops-the-oldest': async (run) => {
    const seen = new Set();
    const server = await run.server((n, request) => {
      seen.add(request.body);
      return { status: seen.size < 2 ? 503 : 202 };
    });
    const app = await run.start(base(server, { heartbeatSeconds: 10, maxQueuedEvents: 1, maxRetryDelaySeconds: 2 }));
    const status = await until(async () => {
      const s = await app.status();
      return s.lastDeliveredAt && s;
    }, 'the second observation to arrive', 25_000);
    assert.equal(status.dropped, 1);
    assert.equal(status.queued, 0);
    assert.equal(seen.size, 2, 'the first observation was replaced by the second');
  },
  'quarantine-is-logged': async (run) => {
    const server = await run.server(() => ({ status: 202, body: '{"validation":"quarantined","validationReasons":["node_unknown"]}' }));
    const app = await run.start(base(server));
    await until(async () => (await app.status()).lastDeliveredAt, 'the delivery');
    await until(() => app.stderr.includes('node_unknown'), 'the reason in the log', 5000);
  },
  'unreadable-receipt': async (run) => {
    const server = await run.server(() => ({ status: 202, headers: { 'Content-Type': 'text/html' }, body: `<html>${'x'.repeat(300_000)}` }));
    const app = await run.start(base(server));
    await until(async () => (await app.status()).lastDeliveredAt, 'the delivery');
    await sleep(3000);
    assert.equal(server.requests.length, 1, 'delivered is delivered, whatever the answer says');
  },

  // --- The application comes first (docs/85 §3.3) ---
  'hanging-server-holds-nobody': async (run) => {
    const server = await run.server(() => null);
    const app = await run.start(base(server, { requestTimeoutSeconds: 60 }));
    await until(() => server.requests.length, 'the first event');
    const took = await app.stop();
    assert.ok(took < 5000, `the application needed ${took} ms to end`);
  },
};

/** What holds in every scenario: valid events only, and the token in one place only. */
export function checkAlways(run, servers) {
  const { app, token, canary, sdk } = run;
  assert.ok(!app.stderr.includes(token), 'the token is in the log');
  assert.ok(!app.stdout.includes(token), 'the token is in the status');
  for (const request of servers.flatMap((s) => s.requests)) {
    assert.ok(!request.body.includes(token), 'the token is in the event');
    assert.ok(!request.url.includes(token), 'the token is in the address');
    assert.ok(!request.body.includes(canary), 'an environment variable is in the event');
    assert.ok(Buffer.byteLength(request.body) <= MAX_EVENT);
    const event = eventOf(request);
    assert.equal(run.validateEvent(event), null);
    assert.equal(event.method, sdk.method);
    const names = event.artifacts.map((a) => a.name.toLowerCase());
    assert.equal(new Set(names).size, names.length, 'two artifacts have one name');
  }
}
