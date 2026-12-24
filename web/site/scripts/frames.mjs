// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// How smoothly the front page scrolls on this computer, section by section,
// measured in an installed Chrome or Edge. Nothing to install: Node talks to
// the browser itself, in a profile of its own that is deleted afterwards.
//   npm run build && npm run preview -- --port 4173   (in another window)
//   node scripts/frames.mjs [address]                 (default http://localhost:4173/pl/)
// env: CHROME (path of the browser), SIZE (1920x1080), SCALE (pixels per CSS pixel, 1), SHOW=1 (a visible window)
import { spawn } from 'node:child_process';
import { existsSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const address = process.argv[2] ?? 'http://localhost:4173/pl/';
const [W, H] = (process.env.SIZE ?? '1920x1080').split('x').map(Number), scale = Number(process.env.SCALE ?? 1);
const under = (dir) => (dir ? [join(dir, 'Google/Chrome/Application/chrome.exe'), join(dir, 'Microsoft/Edge/Application/msedge.exe')] : []);
const browser = [
  process.env.CHROME, ...under(process.env.PROGRAMFILES), ...under(process.env['PROGRAMFILES(X86)']), ...under(process.env.LOCALAPPDATA),
  '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome', '/usr/bin/google-chrome', '/usr/bin/chromium',
].find((p) => p && existsSync(p));
if (!browser) { console.error('No Chrome or Edge found: give its path in CHROME.'); process.exit(1); }

/** Runs in the page: scrolls through it at an even pace and notes how long every frame took. */
async function measure() {
  const root = document.documentElement, wait = (ms) => new Promise((r) => setTimeout(r, ms)), t0 = performance.now();
  while (root.dataset.stage === 'wait' && performance.now() - t0 < 30000) await wait(50);
  const ready = Math.round(performance.now()), gl = document.createElement('canvas').getContext('webgl2'), info = gl?.getExtension('WEBGL_debug_renderer_info');
  const rows = new Map(), note = (name, ms) => { if (!rows.has(name)) rows.set(name, []); rows.get(name).push(ms); };
  const run = (each) => new Promise((done) => { let last = 0; const f = (now) => { const go = each(now, last ? now - last : 0); last = now; if (go) requestAnimationFrame(f); else done(); }; requestAnimationFrame(f); });
  let start = 0;
  await run((now, ms) => { start ||= now; if (ms) note('opening', ms); return now - start < 5000; });
  root.style.scrollBehavior = 'auto';
  const sections = [...document.querySelectorAll('main > section')], end = root.scrollHeight - innerHeight; let y = 0;
  await run((_now, ms) => {
    y += (Math.min(ms, 100) / 1000) * innerHeight * 1.1; window.scrollTo(0, y);
    const mid = innerHeight / 2, s = sections.find((x) => x.getBoundingClientRect().bottom > mid);
    if (ms) note(s?.id || s?.className.split(' ')[0] || 'footer', ms);
    return y < end;
  });
  const stage = document.querySelector('.stage');
  return { mode: root.dataset.stage, quality: stage?.dataset.quality, ready, card: info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : 'no WebGL', rows: [...rows] };
}

const profile = mkdtempSync(join(tmpdir(), 'aftory-frames-'));
const app = spawn(browser, [...(process.env.SHOW ? [] : ['--headless=new']), '--remote-debugging-port=0', `--user-data-dir=${profile}`, `--window-size=${W},${H}`, `--force-device-scale-factor=${scale}`, '--no-first-run', '--no-default-browser-check', '--hide-scrollbars', ...(process.env.CHROME_FLAGS?.split(' ') ?? []), 'about:blank'], { stdio: ['ignore', 'ignore', 'pipe'] });
const over = new Promise((r) => app.once('exit', r));
try {
  const socket = await new Promise((resolve, reject) => {
    let said = '';
    app.stderr.on('data', (d) => { said += d; const m = said.match(/DevTools listening on (ws:\S+)/); if (m) resolve(m[1]); });
    app.once('error', reject); setTimeout(() => reject(new Error('The browser did not start.')), 20000);
  });
  const ws = new WebSocket(socket), open = new Map(); let id = 0;
  await new Promise((resolve, reject) => { ws.onopen = resolve; ws.onerror = () => reject(new Error('No connection to the browser.')); });
  ws.onmessage = ({ data }) => { const m = JSON.parse(data), f = open.get(m.id); if (!f) return; open.delete(m.id); if (m.error) f[1](new Error(m.error.message)); else f[0](m.result); };
  const ask = (method, params = {}, sessionId) => new Promise((resolve, reject) => { open.set(++id, [resolve, reject]); ws.send(JSON.stringify({ id, method, params, sessionId })); });
  const { targetId } = await ask('Target.createTarget', { url: 'about:blank' });
  const { sessionId } = await ask('Target.attachToTarget', { targetId, flatten: true });
  await ask('Emulation.setDeviceMetricsOverride', { width: W, height: H, deviceScaleFactor: scale, mobile: false }, sessionId);
  await ask('Page.enable', {}, sessionId);
  await ask('Page.navigate', { url: address }, sessionId);
  await new Promise((r) => setTimeout(r, 300));
  const { result, exceptionDetails } = await ask('Runtime.evaluate', { expression: `(${measure})()`, awaitPromise: true, returnByValue: true }, sessionId);
  if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
  const { mode, quality, ready, card, rows } = result.value;
  console.log(`${address}  ${W}x${H} at ${scale}\n${card}\npictures: ${mode}${quality ? `, quality ${quality} of 3` : ''}, ready ${ready} ms after the page was asked for\n`);
  console.log('section        frames  middle  95 of 100  longest  over 20 ms');
  for (const [name, ms] of rows) {
    const s = [...ms].sort((a, b) => a - b), at = (k) => s[Math.min(s.length - 1, Math.floor(s.length * k))].toFixed(1).padStart(6);
    console.log(`${name.padEnd(14)}${String(s.length).padStart(7)}  ${at(0.5)}  ${at(0.95).padStart(9)}  ${at(1).padStart(7)}  ${String(s.filter((x) => x > 20).length).padStart(10)}`);
  }
  await ask('Browser.close').catch(() => {});
} finally {
  app.kill(); await Promise.race([over, new Promise((r) => setTimeout(r, 3000))]);
  try { rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { console.error(`Left behind: ${profile}`); }
}
