// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// A small collector that exists to test the conformance kit (PSCP-105, docs/85 §4), not to be used: it does everything
// right, or the one thing wrong that its second argument names. It is not the Collector SDK for Node.js (PSCP-107).

import { createHash } from 'node:crypto';
import { readFileSync, readdirSync, statSync } from 'node:fs';
import { hostname } from 'node:os';
import { dirname, join } from 'node:path';
import { createInterface } from 'node:readline';
import { setTimeout as sleep } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';

const fault = process.argv[3];
const app = join(dirname(fileURLToPath(import.meta.url)));
const settings = { heartbeatSeconds: 900, maxQueuedEvents: 10, requestTimeoutSeconds: 10, maxRetryDelaySeconds: 300, ...JSON.parse(readFileSync(process.argv[2], 'utf8')) };
const token = process.env.AFTORY_COLLECTOR_TOKEN;
const started = new Date(Date.now() - process.uptime() * 1000).toISOString();
const log = (text) => console.error(`collector: ${text}`);
const loaded = new Set(['app.mjs', 'library.mjs']);

const status = {
  enabled: false, disabledReason: null, lastObservedAt: null, lastDeliveredAt: null, lastFailure: null, lastFailureAt: null, consecutiveFailures: 0, queued: 0, dropped: 0,
};

function offReason() {
  if (fault !== 'ignores-opt-out' && ['1', 'true', 'yes'].includes(process.env.AFTORY_COLLECTOR_DISABLED?.trim().toLowerCase())) return 'opted_out';
  if (!settings.enabled) return 'not_enabled';
  const url = URL.canParse(settings.endpoint ?? '') ? new URL(settings.endpoint) : null;
  const local = ['127.0.0.1', 'localhost', '[::1]'].includes(url?.hostname);
  if (!url || url.username || url.password || (url.protocol !== 'https:' && !local && fault !== 'allows-plain-http')) return 'endpoint_invalid';
  if (!token) return 'token_missing';
  if (!settings.installationExternalId) return 'identity_invalid';
  if (settings.heartbeatSeconds < 10 || settings.heartbeatSeconds > 86_400) return 'heartbeat_invalid';
  return null;
}

const look = (name) => {
  const { size, mtimeMs, ino } = statSync(join(app, name));
  return { stamp: `${size}-${mtimeMs}-${ino}`, digest: createHash('sha256').update(readFileSync(join(app, name))).digest('hex') };
};
const atStart = new Map(readdirSync(app).filter((n) => n.endsWith('.mjs')).map((n) => [n, look(n)]));

function observe() {
  const observedAt = new Date().toISOString();
  const node = settings.nodeExternalId ?? hostname().toLowerCase();
  const artifacts = [...atStart].map(([name, was]) => {
    const now = look(name);
    return {
      name, algorithm: 'sha256', digest: fault === 'reports-the-disk' ? now.digest : was.digest, diskChangedSinceStartup: now.stamp !== was.stamp,
      ...(loaded.has(name) ? {} : { loaded: false }),
    };
  });
  const event = {
    schemaVersion: 1, eventId: `sample-${node}-${Date.parse(started)}-${fault === 'one-id-per-process' ? 0 : Date.parse(observedAt)}`, kind: 'runtime',
    installationExternalId: settings.installationExternalId, nodeExternalId: node, observedAt, processStartedAt: started, method: 'conformance-sample-v1',
    runtime: fault === 'sends-the-environment' ? `node ${process.env.CONFORMANCE_CANARY}` : `node ${process.version}`,
    claimedReleaseExternalId: settings.claimedReleaseExternalId, artifacts,
  };
  status.lastObservedAt = observedAt;
  const body = JSON.stringify(event);
  if (Buffer.byteLength(body) > 1024 * 1024 && fault !== 'no-size-limit') return void fail('too_large');
  while (queue.length >= settings.maxQueuedEvents && fault !== 'unbounded-queue') {
    queue.shift();
    status.dropped++;
  }
  queue.push(body);
}

function fail(code) {
  status.lastFailure = code;
  status.lastFailureAt = new Date().toISOString();
  status.consecutiveFailures++;
  log(code);
}

const queue = [];
const backoff = () => (fault === 'no-backoff' ? 100 : Math.min(2 ** status.consecutiveFailures, settings.maxRetryDelaySeconds) * 1000 * (0.8 + Math.random() * 0.4));

/** Null when done with this event, otherwise how long to wait before the next attempt. */
async function send(body) {
  let answer;
  try {
    answer = await fetch(`${settings.endpoint.replace(/\/$/, '')}/api/v1/ingest/events`, {
      method: 'POST', body: fault === 'changes-the-retry' ? body.replace('sample-', `sample-${status.consecutiveFailures}-`) : body,
      redirect: fault === 'follows-redirects' ? 'follow' : 'manual', signal: AbortSignal.timeout(settings.requestTimeoutSeconds * 1000),
      headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json', 'User-Agent': 'aftory-collector-sample/0.1' },
    });
  } catch (e) {
    fail(e.name === 'TimeoutError' ? 'timeout' : 'unreachable');
    if (fault === 'logs-the-token') log(`request failed, Authorization: Bearer ${token}`);
    return backoff();
  }
  if ([200, 201, 202].includes(answer.status)) {
    const receipt = await answer.json().catch(() => ({}));
    if (receipt.validation === 'quarantined' && fault !== 'hides-quarantine') log(`quarantined: ${receipt.validationReasons}`);
    Object.assign(status, { lastDeliveredAt: new Date().toISOString(), lastFailure: null, consecutiveFailures: 0 });
    return null;
  }
  if (answer.status === 429) {
    fail('rate_limited');
    const asked = Number(answer.headers.get('Retry-After')) * 1000;
    if (fault === 'ignores-retry-after') return 100;
    return fault === 'obeys-any-retry-after' ? asked : Math.min(asked, settings.maxRetryDelaySeconds * 1000);
  }
  if (answer.status >= 500) {
    fail('server_error');
    return backoff();
  }
  fail(answer.status === 401 ? 'unauthorized' : answer.status === 403 ? 'forbidden' : 'rejected');
  if (fault === 'retries-refusals') return 1000;
  status.dropped++;
  return null;
}

async function run() {
  let nextObservation = Date.now();
  for (;;) {
    if (Date.now() >= nextObservation) {
      nextObservation = Date.now() + settings.heartbeatSeconds * 1000;
      observe();
    }
    let wait = nextObservation - Date.now();
    while (queue.length) {
      const [body] = queue;
      const retry = await send(body);
      if (retry !== null) {
        wait = Math.min(wait, retry);
        break;
      }
      queue.shift();
    }
    await sleep(Math.max(0, wait));
  }
}

status.disabledReason = offReason();
status.enabled = status.disabledReason === null;
if (status.enabled) {
  const running = run();
  // The fault: the application waits for the first delivery.
  if (fault === 'blocks-the-start') await Promise.race([running, (async () => { while (!status.lastDeliveredAt) await sleep(50); })()]);
}
console.log('{"ready":true}');
for await (const command of createInterface({ input: process.stdin })) {
  if (command === 'status') console.log(JSON.stringify({ status: { ...status, queued: queue.length } }));
  if (command === 'stop') process.exit(0);
}
