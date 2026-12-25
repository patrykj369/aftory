// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Makes the pictures that stand in for the live 3D stage (reduced motion, no
// graphics card, saved data): the same scenes, drawn by the same code in the
// real page, one file per scene, theme, window shape and language, in public/stage/;
// and the picture shown where the address is shared, public/og-image.png.
// Run it again after a change to a scene, its camera or a text on a screen.
//
// Usage: npm run dev, then in another terminal
//   node scripts/stills.mjs                    every picture
//   node scripts/stills.mjs hero day2 share    only these
//   LANGS=pl SHAPES=wide THEMES=light node scripts/stills.mjs
// Needs Playwright with Chromium and ffmpeg with libaom and libwebp on this
// computer; the site itself does not depend on them. SITE is the dev server's address.
import { mkdirSync, mkdtempSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { execFile } from 'node:child_process';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

const { chromium } = createRequire(import.meta.url)('playwright');
const run = promisify(execFile);
const site = process.env.SITE ?? 'http://localhost:5173/', out = fileURLToPath(new URL('../public/stage/', import.meta.url)), tmp = mkdtempSync(join(tmpdir(), 'stills-'));

/** part of the stage, place on its timeline; `card`: shown beside its text, so the picture needs no room for it; `mute`: nothing is written on it */
const SCENES = {
  hero: { part: 'story', u: 0, mute: true }, verdict: { part: 'verdict', u: 0.5 }, fleet: { part: 'fleet', u: 0.6 }, orbit: { part: 'orbit', u: 0.4 }, install: { part: 'install', u: 0.35, mute: true }, zero: { part: 'zero', u: 0.45, mute: true }, finale: { part: 'finale', u: 0.6 },
  ...Object.fromEntries([0.27, 0.375, 0.62, 0.775, 0.89].map((u, i) => [`day${i}`, { part: 'story', u, card: true }])),
  ...Object.fromEntries([0.2, 0.445, 0.69, 0.96].map((u, i) => [`chapter${i}`, { part: 'features', u, card: true }])),
};
/** window drawn for, width of the file */
const SHAPES = { page: { wide: [1600, 900, 1920], tall: [390, 844, 780] }, card: { wide: [1280, 720, 1440], tall: [800, 600, 960] } };
const want = process.argv.slice(2), names = Object.keys(SCENES).filter((n) => !want.length || want.includes(n));
// a picture without writing serves both languages: it leaves room for the longer, Polish text
const themes = (process.env.THEMES ?? 'dark,light').split(','), langs = (process.env.LANGS ?? 'pl,en').split(','), shapes = (process.env.SHAPES ?? 'wide,tall').split(',');

const browser = await chromium.launch();
async function open(lang, w, h, theme = 'dark') {
  const p = await browser.newPage({ colorScheme: theme, viewport: { width: w, height: h }, hasTouch: w < 500, isMobile: w < 500 });
  p.on('pageerror', (e) => console.error(e.message));
  // a browser without a window draws in software: the page would show the stills we are about to make
  await p.addInitScript(() => {
    window.stageTier = 3;
    const get = HTMLCanvasElement.prototype.getContext;
    HTMLCanvasElement.prototype.getContext = function (type, o) { return get.call(this, type, o?.failIfMajorPerformanceCaveat ? { ...o, failIfMajorPerformanceCaveat: false } : o); };
  });
  await p.goto(site + (lang === 'pl' ? 'pl/' : ''));
  await p.waitForFunction(() => window.stage?.slots.length, null, { timeout: 120000 });
  await p.evaluate(async () => { cancelAnimationFrame(window.stage.raf); window.stage.wake = () => {}; window.stage.frame = () => {}; window.stage.awaited = true; await document.fonts.ready; });
  await p.waitForFunction(() => window.stage.parts.finale, null, { timeout: 120000 });
  return p;
}
/** `k`: pixels of the file for one of the window */
const shoot = (p, s, k) => p.evaluate(async ({ part: name, u, card, k }) => {
  const stage = window.stage, { track } = await import('/src/stage/shots.ts'), { e } = stage, part = stage.parts[name], update = part.update;
  e.resize(e.w, e.h, k); stage.at.name = name; stage.intro = 99; stage.t = 12.3; stage.rest = 0; stage.measure(); stage.path.clear();
  const plain = (r) => (card ? { fade: 0, shade: [0, 0, 0, 0] } : r);
  if (card) stage.path.set(name, track(part.shots.map((x) => ({ ...x, text: false })), { w: e.w, h: e.h }));
  // Afi takes a moment to look and to feel, the result and the installation a few seconds to be told; the flight of a seal does not
  for (let i = 0; i < 220; i++) update(u, { t: 9.3 + i * 0.05, dt: 0.05, intro: 99, pointer: [0, 0], tall: e.h > e.w });
  part.update = (...a) => plain(update(...a));
  // one picture is gathered from several frames, as on the page; here they all show the same moment
  e.cut(); for (let i = 0; i < 16; i++) { if (i) await new Promise((go) => setTimeout(go)); stage.draw(part, u); }
  const url = stage.e.r.domElement.toDataURL('image/png');
  part.update = update; stage.path.clear();
  return url;
}, { ...s, k });

async function encode(png, file, w, h) {
  mkdirSync(join(out, file, '..'), { recursive: true });
  const scale = `scale=${w}:${h}:flags=lanczos`, quiet = ['-hide_banner', '-loglevel', 'error', '-y', '-i', png];
  await run('ffmpeg', [...quiet, '-vf', `${scale}:out_color_matrix=bt709:out_range=full,format=yuv420p10le`, '-color_primaries', 'bt709', '-color_trc', 'iec61966-2-1', '-colorspace', 'bt709', '-color_range', 'pc',
    '-c:v', 'libaom-av1', '-still-picture', '1', '-crf', '27', '-cpu-used', '4', '-f', 'avif', `${out}${file}.avif`]);
  await run('ffmpeg', [...quiet, '-vf', scale, '-c:v', 'libwebp', '-quality', '74', '-compression_level', '6', `${out}${file}.webp`]);
  console.log(file, `${w}x${h}`, ['avif', 'webp'].map((x) => `${x} ${(statSync(`${out}${file}.${x}`).size / 1024).toFixed(0)} kB`).join(', '));
}

const jobs = themes.flatMap((theme) => langs.flatMap((lang) => shapes.flatMap((shape) => ['page', 'card'].map((kind) => ({ theme, lang, shape, kind, list: names.filter((n) => !SCENES[n].card === (kind === 'page') && !(SCENES[n].mute && lang !== langs[0])) }))))).filter((j) => j.list.length);
/** the opening of the English page with its title and nothing else */
async function share() {
  const p = await open('en', 1200, 630);
  await p.addStyleTag({ content: '.topbar { background: none !important; border: 0 !important } .topbar :is(nav, .topbar__end), .hero__lead, .cta, .hero__status, .cafi, .stage__tags, .cdot { display: none !important } .hero__title { font-size: 70px !important } * { animation: none !important; transition: none !important } .stage { opacity: 1 !important }' });
  const url = await shoot(p, SCENES.hero, 1);
  await p.evaluate(async (src) => { const i = new Image(); i.src = src; i.style.cssText = 'position:absolute;inset:0;width:100%;height:100%'; await i.decode(); document.querySelector('.stage canvas').replaceWith(i); }, url);
  const png = join(tmp, 'share.png');
  await p.screenshot({ path: png });
  await p.close();
  // 256 colours with a fine dither: a third of the size, the same to the eye
  await run('ffmpeg', ['-hide_banner', '-loglevel', 'error', '-y', '-i', png, '-vf', 'split[a][b];[a]palettegen=max_colors=256:stats_mode=full[p];[b][p]paletteuse=dither=sierra2_4a', `${out}../og-image.png`]);
  console.log('og-image', `${(statSync(`${out}../og-image.png`).size / 1024).toFixed(0)} kB`);
}

const files = !want.length || want.includes('share') ? [share()] : [];
await Promise.all([0, 1, 2].map(async () => {
  for (let j; (j = jobs.shift());) {
    const [w, h, width] = SHAPES[j.kind][j.shape], p = await open(j.lang, w, h, j.theme);
    for (const n of j.list) {
      const s = SCENES[n], file = `${j.theme === 'light' ? 'light/' : ''}${s.mute ? 'any' : j.lang}/${n}-${j.shape}`, png = join(tmp, `${file.replaceAll('/', '-')}.png`);
      writeFileSync(png, Buffer.from((await shoot(p, s, width / w)).split(',')[1], 'base64'));
      files.push(encode(png, file, width, Math.round((width * h) / w)));
    }
    await p.close();
  }
}));
await Promise.all(files);
await browser.close();
rmSync(tmp, { recursive: true });
