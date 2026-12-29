// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Observes on a heartbeat and delivers (docs/85 §3). Nothing here keeps the process alive, and every error is caught,
// counted and logged.
'use strict';

const { createHash } = require('node:crypto');
const { setTimeout: sleep } = require('node:timers/promises');
const { debuglog } = require('node:util');
const { ScanError } = require('./trees.js');
const settingsOf = require('./settings.js');

const METHOD = 'collector-sdk-node-v1';
const USER_AGENT = 'aftory-collector-node/0.1';
const debug = debuglog('aftory-collector');

/** Problems the operator has to see go to stderr; the rest only with NODE_DEBUG=aftory-collector. */
const LOG = { info: (text) => debug('%s', text), warn: (text) => process.stderr.write(`Aftory collector: ${text}\n`) };

class Collector {
  #settings;
  #observer;
  #turn;
  #started;
  #log;
  #queue = [];
  #noted = 0;
  #stopped = new AbortController();
  #state = { lastObservedAt: null, lastDeliveredAt: null, lastFailure: null, lastFailureAt: null, consecutiveFailures: 0, dropped: 0, standby: false };

  constructor(settings, { observer, turn, started, log = LOG } = {}) {
    this.#settings = settings;
    this.#observer = observer;
    this.#turn = turn;
    this.#started = started;
    this.#log = log;
  }

  get status() {
    const { lastObservedAt, lastDeliveredAt, lastFailure, lastFailureAt, consecutiveFailures, dropped, standby } = this.#state;
    return {
      enabled: this.#settings.enabled, disabledReason: this.#settings.disabledReason, lastObservedAt, lastDeliveredAt, lastFailure, lastFailureAt,
      consecutiveFailures, queued: this.#queue.length, dropped, standby,
    };
  }

  stop() {
    this.#stopped.abort();
    this.#turn?.giveUp().catch(() => {});
  }

  async run() {
    const s = this.#settings;
    this.#log.info(`reports node ${s.node} of installation ${s.installation} to ${s.origin} every ${s.heartbeat} s`);
    let next = performance.now();
    while (!this.#stopped.signal.aborted) {
      try {
        if (performance.now() >= next) {
          next = performance.now() + s.heartbeat * 1000;
          await this.observe();
        }
        const retry = await this.deliver();
        await this.#wait(Math.max(0, Math.min(next - performance.now(), retry ?? Infinity)));
      } catch (e) {
        this.#fail('internal', `unexpected error: ${e?.name}`);
        await this.#wait(30_000);
      }
    }
  }

  #wait(ms) {
    return sleep(Math.ceil(ms), undefined, { ref: false, signal: this.#stopped.signal }).catch(() => {});
  }

  /** Looks at the process once and queues the event. False when there is nothing to send, or another process sends it. */
  async observe() {
    let artifacts;
    try {
      artifacts = await this.#observer.observe();
    } catch (e) {
      // No event: Aftory keeps what it knew and freshness shows the gap.
      this.#fail('not_observed', `the process could not be observed: ${e instanceof ScanError ? e.message : (e?.code ?? e?.name)}`);
      return false;
    }
    for (const note of this.#observer.notes.slice(this.#noted)) this.#log.warn(note);
    this.#noted = this.#observer.notes.length;
    const now = Date.now();
    const key = this.#key(artifacts);
    const names = artifacts.filter((a) => a.loaded).map((a) => a.name);
    const mine = await this.#turn.take(key);
    this.#state.lastObservedAt = new Date(now).toISOString();
    this.#state.standby = !mine;
    if (!mine && !(await this.#turn.news(key, names))) return false;
    const body = Buffer.from(JSON.stringify(this.#event(artifacts, now)));
    if (body.length > this.#settings.maxEventBytes) {
      this.#fail('too_large', 'the observation is larger than the event limit and was not sent');
      return false;
    }
    while (this.#queue.length >= this.#settings.maxQueued) {
      this.#queue.shift();
      this.#state.dropped++;
    }
    this.#queue.push({ body, key, names });
    return true;
  }

  /** The same for processes that would say the same. Which files are loaded differs from worker to worker and does not count. */
  #key(artifacts) {
    const s = this.#settings;
    const same = [s.ingestUrl, s.installation, s.node, s.directory, s.claimedRelease, this.#started.key, artifacts.map((a) => [a.name, a.digest, a.changed])];
    return createHash('sha256').update(JSON.stringify(same)).digest('hex').slice(0, 32);
  }

  #event(artifacts, now) {
    const s = this.#settings;
    const started = this.#started.application === null ? null : Math.trunc(this.#started.application);
    let eventId = `node-${s.node}-${started ?? 0}-${now}-${process.pid}`;
    if (eventId.length > 128) eventId = `node-${createHash('sha256').update(eventId).digest('hex').slice(0, 40)}`;
    return {
      schemaVersion: 1, eventId, kind: 'runtime', installationExternalId: s.installation, nodeExternalId: s.node, observedAt: new Date(now).toISOString(),
      ...(started === null ? {} : { processStartedAt: new Date(started).toISOString() }), method: METHOD, runtime: `Node.js ${process.versions.node}`,
      ...(s.claimedRelease ? { claimedReleaseExternalId: s.claimedRelease } : {}),
      artifacts: artifacts.map((a) => ({
        name: a.name, algorithm: 'sha256', digest: a.digest, diskChangedSinceStartup: a.changed, ...(a.loaded ? {} : { loaded: false }),
      })),
    };
  }

  /** Sends what is queued, oldest first. How long to wait before trying again (ms); null when there is nothing to retry. */
  async deliver() {
    while (this.#queue.length > 0 && !this.#stopped.signal.aborted) {
      const { body, key, names } = this.#queue[0];
      const { delivered, counts, retry } = await this.#send(body);
      if (retry !== undefined) return retry;
      this.#queue.shift();
      if (counts) await this.#turn.told(key, names);
      if (!delivered) this.#state.dropped++;
    }
    return null;
  }

  async #send(body) {
    let answer;
    try {
      answer = await this.#post(body);
    } catch (e) {
      if (e?.code === 'AFTORY_TIMEOUT') this.#fail('timeout', 'Aftory did not answer in time');
      else this.#fail('unreachable', `Aftory could not be reached: ${e?.code ?? e?.name}`);
      return { retry: this.#backoff() };
    }
    const { status, retryAfter, text } = answer;
    if (status === 200 || status === 201 || status === 202) {
      const counts = this.#readReceipt(text);
      Object.assign(this.#state, { lastDeliveredAt: new Date().toISOString(), lastFailure: null, consecutiveFailures: 0 });
      return { delivered: true, counts };
    }
    if (status === 429) {
      this.#fail('rate_limited', 'Aftory asked to slow down');
      return { retry: /^\d{1,9}$/.test(retryAfter ?? '') ? Math.min(Number(retryAfter), this.#settings.maxRetryDelay) * 1000 : this.#backoff() };
    }
    if (status >= 500) {
      this.#fail('server_error', `Aftory answered ${status}`);
      return { retry: this.#backoff() };
    }
    this.#fail({ 401: 'unauthorized', 403: 'forbidden' }[status] ?? 'rejected', `Aftory refused the observation (${status}); it is not sent again`, true);
    return { delivered: false };
  }

  /** node:http follows no redirect, so the token goes nowhere else. The socket never keeps the application alive. */
  #post(body) {
    const s = this.#settings;
    // Loaded here: an application whose collector is off does not pay for it.
    const { request } = s.ingestUrl.startsWith('https:') ? require('node:https') : require('node:http');
    return new Promise((resolve, reject) => {
      const call = request(s.ingestUrl, {
        method: 'POST', agent: false,
        headers: { 'Content-Type': 'application/json', 'Content-Length': body.length, 'User-Agent': USER_AGENT, Authorization: `Bearer ${s.token}` },
      });
      const timer = setTimeout(() => call.destroy(Object.assign(new Error('timeout'), { code: 'AFTORY_TIMEOUT' })), s.timeout * 1000).unref();
      const done = (settle, value) => {
        clearTimeout(timer);
        settle(value);
      };
      call.on('socket', (socket) => socket.unref());
      call.on('error', (e) => done(reject, e));
      call.on('response', (response) => {
        const chunks = [];
        let size = 0;
        const finish = () => {
          done(resolve, { status: response.statusCode, retryAfter: response.headers['retry-after'], text: Buffer.concat(chunks).toString() });
          response.destroy();
        };
        response.on('data', (chunk) => {
          chunks.push(chunk);
          if ((size += chunk.length) > 64 * 1024) finish();
        });
        response.on('end', finish);
        response.on('error', finish);
      });
      call.end(body);
    });
  }

  /** Whether the observation counts. A quarantined one does not: the log says why, so that the vendor can fix the identity. */
  #readReceipt(text) {
    let receipt;
    try {
      receipt = JSON.parse(text);
    } catch {
      return true;
    }
    if (receipt?.validation !== 'quarantined') return true;
    const reasons = Array.isArray(receipt.validationReasons) ? receipt.validationReasons.slice(0, 10).map((r) => String(r).replace(/[^\w.:-]/g, '?').slice(0, 100)) : [];
    this.#log.warn(`Aftory quarantined the observation of node ${this.#settings.node}: ${reasons.join(', ')}`);
    return false;
  }

  /** 2 s, 4 s, 8 s ... up to the maximum, give or take 20%. */
  #backoff() {
    return Math.min(2 ** Math.min(Math.max(this.#state.consecutiveFailures, 1), 30), this.#settings.maxRetryDelay) * 1000 * (0.8 + Math.random() * 0.4);
  }

  #fail(code, message, warn = false) {
    Object.assign(this.#state, { lastFailure: code, lastFailureAt: new Date().toISOString(), consecutiveFailures: this.#state.consecutiveFailures + 1 });
    this.#log[warn ? 'warn' : 'info'](`${message} [${code}]`);
  }
}

let current = null;

function start(options = {}) {
  if (current) return current;
  let settings;
  try {
    settings = settingsOf.read(options);
  } catch {
    settings = { enabled: false, disabledReason: 'setting_invalid' };
  }
  if (!settings.enabled) {
    current = new Collector(settings);
    // Not asking for it, or asking it not to run, is no problem to report.
    LOG[['not_enabled', 'opted_out'].includes(settings.disabledReason) ? 'info' : 'warn'](`off (${settings.disabledReason})`);
    return current;
  }
  const { Observer } = require('./observer.js');
  const { Turn } = require('./turn.js');
  const { startTimes } = require('./process.js');
  const started = startTimes();
  current = new Collector(settings, { observer: new Observer(settings.directory, started.own), turn: new Turn((2 * settings.heartbeat + 60) * 1000), started });
  void current.run();
  return current;
}

module.exports = { Collector, METHOD, USER_AGENT, start, current: () => current };
