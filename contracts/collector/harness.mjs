// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Runs one Collector SDK inside a real process and watches it from outside (PSCP-105, docs/85 §4): a stand-in for
// Aftory that answers as a scenario says, the application's standard output for its status, its standard error for its log.
// Nothing here knows a language; sdks.mjs does.

import { spawn } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { createServer } from 'node:http';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { createInterface } from 'node:readline';
import { setTimeout as sleep } from 'node:timers/promises';

export { sleep };

/** Answers like Aftory would, or not at all. `answer(n, request)` is called for the n-th request, from 1. */
export class FakeAftory {
  requests = [];
  #server;
  #sockets = new Set();
  #answer;

  constructor(answer = () => ({ status: 202 })) {
    this.#answer = answer;
    this.#server = createServer((req, res) => {
      const chunks = [];
      req.on('data', (c) => chunks.push(c));
      req.on('error', () => {});
      req.on('end', async () => {
        const request = { at: Date.now(), method: req.method, url: req.url, headers: req.headers, body: Buffer.concat(chunks).toString('utf8') };
        this.requests.push(request);
        const answer = await this.#answer(this.requests.length, request);
        // No answer: the connection stays open, as with a server that hangs.
        if (!answer || res.destroyed) return;
        const body = answer.body ?? JSON.stringify({ validation: 'accepted' });
        res.writeHead(answer.status, { 'Content-Type': 'application/json', ...answer.headers });
        res.end(body);
      });
    });
    this.#server.on('connection', (s) => {
      this.#sockets.add(s);
      s.on('error', () => {});
      s.on('close', () => this.#sockets.delete(s));
    });
  }

  async listen(port = 0) {
    await new Promise((ok, no) => this.#server.once('error', no).listen(port, '127.0.0.1', ok));
    this.port = this.#server.address().port;
    return this;
  }

  /** Free the port, so that it can be opened again later. */
  async close() {
    for (const s of this.#sockets) s.destroy();
    if (this.#server.listening) await new Promise((ok) => this.#server.close(ok));
  }
}

/** The application with the SDK in it. Speaks one JSON object a line on standard output (docs/85 §4). */
export class App {
  stdout = '';
  stderr = '';
  exitCode = null;
  #child;
  #waiting = [];

  constructor({ command, args, env, cwd }) {
    this.startedAt = Date.now();
    this.#child = spawn(command, args, { cwd, env, stdio: ['pipe', 'pipe', 'pipe'] });
    this.exited = new Promise((ok) => {
      this.#child.once('error', (e) => { this.stderr += `\n${e.message}`; ok(-1); });
      this.#child.once('close', (code, signal) => { this.exitCode = code ?? signal; ok(this.exitCode); });
    });
    this.#child.stdin.on('error', () => {});
    this.#child.stderr.on('data', (d) => { this.stderr += d; });
    createInterface({ input: this.#child.stdout }).on('line', (line) => {
      this.stdout += `${line}\n`;
      let message;
      try { message = JSON.parse(line); } catch { return; }
      this.#waiting.shift()?.(message);
    });
  }

  #next(what, ms) {
    return withTimeout(Promise.race([
      new Promise((ok) => { this.#waiting.push(ok); }),
      this.exited.then((code) => { throw new Error(`the application ended (${code}) instead of answering "${what}": ${this.stderr.slice(-800)}`); }),
    ]), ms, `no answer to "${what}" within ${ms} ms`);
  }

  async ready(ms = 20_000) {
    const message = await this.#next('ready', ms);
    if (message.ready !== true) throw new Error(`expected {"ready":true}, got ${JSON.stringify(message)}`);
    this.readyAfter = Date.now() - this.startedAt;
  }

  async status() {
    const answer = this.#next('status', 5000);
    this.#child.stdin.write('status\n');
    return (await answer).status;
  }

  /** Asks the application to end by itself; returns how long that took. */
  async stop(ms = 10_000) {
    const from = Date.now();
    this.#child.stdin.write('stop\n');
    await withTimeout(this.exited, ms, `the application did not end within ${ms} ms`);
    return Date.now() - from;
  }

  kill() {
    if (this.exitCode === null) this.#child.kill('SIGKILL');
  }
}

function withTimeout(promise, ms, message) {
  let timer;
  return Promise.race([promise, new Promise((_, no) => { timer = setTimeout(() => no(new Error(message)), ms); })]).finally(() => clearTimeout(timer));
}

/** Waits until `check` gives something, and returns it. */
export async function until(check, what, ms = 15_000) {
  const end = Date.now() + ms;
  for (;;) {
    const value = await check();
    if (value) return value;
    if (Date.now() > end) throw new Error(`waited ${ms} ms for ${what}`);
    await sleep(100);
  }
}

/** Never a real credential: made for one run. */
export const newToken = () => `conformance-${randomBytes(18).toString('hex')}`;

/** A few variables a process needs to start; nothing else of the machine reaches the application. */
const baseEnv = () => Object.fromEntries(
  ['PATH', 'HOME', 'TMPDIR', 'TEMP', 'TMP', 'SystemRoot', 'USERPROFILE', 'JAVA_HOME', 'DOTNET_ROOT', 'DOTNET_CLI_HOME', 'LANG']
    .filter((k) => process.env[k]).map((k) => [k, process.env[k]]));

/** Everything one scenario needs, and its clean-up. */
export class Run {
  #cleanup = [];

  constructor(sdk, validateEvent) {
    this.sdk = sdk;
    this.validateEvent = validateEvent;
    this.token = newToken();
    this.canary = `canary-${randomBytes(9).toString('hex')}`;
  }

  async server(answer) {
    const server = await new FakeAftory(answer).listen();
    this.#cleanup.push(() => server.close());
    return server;
  }

  /** Later clean-up runs first. */
  onEnd(action) {
    this.#cleanup.push(action);
  }

  /** `settings` as in docs/85 §2; `before(dir)` may change the application's directory before it starts. */
  async start(settings, { env = {}, before } = {}) {
    this.dir = await mkdtemp(join(tmpdir(), 'aftory-conformance-'));
    this.#cleanup.push(() => rm(this.dir, { recursive: true, force: true, maxRetries: 20, retryDelay: 100 }));
    await this.sdk.install(this.dir);
    await before?.(this.dir);
    const environment = { ...baseEnv(), AFTORY_COLLECTOR_TOKEN: this.token, CONFORMANCE_CANARY: this.canary, ...env };
    for (const [name, value] of Object.entries(environment)) if (value === null) delete environment[name];
    const program = { cwd: this.dir, env: environment, ...await this.sdk.launch(this.dir, settings) };
    let app = null;
    for (let attempt = 1; !app; attempt++) {
      try {
        app = new App(program);
      } catch (e) {
        // A process that another scenario starts at this moment holds the copy that was just written, until it runs its own program.
        if (e.code !== 'ETXTBSY' || attempt === 20) throw e;
        await sleep(50);
      }
    }
    this.app = app;
    this.#cleanup.push(async () => { this.app.kill(); await this.app.exited; });
    await this.app.ready();
    return this.app;
  }

  async end() {
    for (const action of this.#cleanup.reverse()) await action();
  }
}
