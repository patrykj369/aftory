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

/** Runs before the page's own scripts: notes how long these work on every frame and when a picture was drawn last. */
function watch() {
  const ask = window.requestAnimationFrame.bind(window), draw = WebGL2RenderingContext.prototype.bindFramebuffer; let at = 0, sum = 0; window.worked = 0; window.drew = 0;
  WebGL2RenderingContext.prototype.bindFramebuffer = function (to, what) { if (!what) window.drew = at; return draw.call(this, to, what); };
  window.requestAnimationFrame = (f) => ask((now) => { if (now !== at) { at = now; window.worked = sum; sum = 0; } const t = performance.now(); try { f(now); } finally { sum += performance.now() - t; } });
}
/** Runs in the page: scrolls through it at an even pace and notes how long every frame took, how long the page's
 *  scripts worked in it and, where the browser tells it, how long the graphics card did and how much of the
 *  width and height of its picture it drew. */
async function measure() {
  const root = document.documentElement, wait = (ms) => new Promise((r) => setTimeout(r, ms)), t0 = performance.now();
  while (root.dataset.stage === 'wait' && performance.now() - t0 < 30000) await wait(50);
  const ready = Math.round(performance.now()), gl = document.createElement('canvas').getContext('webgl2'), info = gl?.getExtension('WEBGL_debug_renderer_info');
  const stage = () => document.querySelector('.stage'), rows = new Map(), pictures = {}; let drew = 0;
  const note = (name, ms) => { if (window.drew !== drew) { const gap = window.drew - drew; if (drew && gap < 300) (pictures[name] ??= []).push(gap); drew = window.drew; } if (!rows.has(name)) rows.set(name, []); rows.get(name).push([ms, window.worked, Number(stage()?.dataset.ms ?? 0), Number(stage()?.dataset.quality ?? 0), 100 * Number(stage()?.dataset.k ?? 1)]); };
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
  return { mode: root.dataset.stage + (root.dataset.why ? ` (${root.dataset.why})` : ''), ready, card: info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : 'no WebGL', rows: [...rows], pictures };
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
  await ask('Page.addScriptToEvaluateOnNewDocument', { source: `(${watch})()` }, sessionId);
  await ask('Page.navigate', { url: address }, sessionId);
  await new Promise((r) => setTimeout(r, 300));
  const { result, exceptionDetails } = await ask('Runtime.evaluate', { expression: `(${measure})()`, awaitPromise: true, returnByValue: true }, sessionId);
  if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
  const { mode, ready, card, rows, pictures } = result.value;
  console.log(`${address}  ${W}x${H} at ${scale}\n${card}\npictures: ${mode}, ready ${ready} ms after the page was asked for\n\nmilliseconds per frame`);
  console.log('section        frames  middle  95 of 100  longest  over 20 | scripts  95 of 100  longest | card  drawn  quality | pictures  5 of 100  middle  95 of 100  longest');
  for (const [name, all] of rows) {
    const seen = (pictures[name] ?? []).sort((a, b) => a - b), at = (k) => (seen.length ? seen[Math.min(seen.length - 1, Math.floor(seen.length * k))].toFixed(1) : '-');
    const part = (i) => { const s = all.map((x) => x[i]).sort((a, b) => a - b); return (k) => s[Math.min(s.length - 1, Math.floor(s.length * k))].toFixed(1); };
    const [ms, js, gpu, tier, k] = [0, 1, 2, 3, 4].map(part);
    console.log(`${name.padEnd(14)}${String(all.length).padStart(7)}${ms(0.5).padStart(8)}${ms(0.95).padStart(11)}${ms(1).padStart(9)}${String(all.filter((x) => x[0] > 20).length).padStart(9)} |${js(0.5).padStart(8)}${js(0.95).padStart(11)}${js(1).padStart(9)} |${gpu(0.5).padStart(5)}${`${Math.round(k(0.5))}%`.padStart(7)}  ${Math.round(tier(0))}-${Math.round(tier(1))}     |${String(seen.length).padStart(9)}${at(0.05).padStart(10)}${at(0.5).padStart(8)}${at(0.95).padStart(11)}${at(1).padStart(9)}`);
  }
  await ask('Browser.close').catch(() => {});
} finally {
  app.kill(); await Promise.race([over, new Promise((r) => setTimeout(r, 3000))]);
  try { rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }); } catch { console.error(`Left behind: ${profile}`); }
}
