// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Writes the rendered text of both pages into dist/*.html after `vite build`, so
// crawlers and readers without JavaScript get the content (English, the
// default language). In the browser the prerendered markup stays invisible
// (a rule in the page head) and main.tsx renders the live page over it, so the
// intro animations run exactly as without prerendering.
// Usage: vite build && vite build --ssr src/prerender.tsx --outDir .ssr && node scripts/prerender.mjs
import { readFileSync, writeFileSync, rmSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('..', import.meta.url));
// the few browser globals that modules read when they load; nothing renders from them
const noop = () => {};
const storage = { getItem: () => null, setItem: noop, removeItem: noop };
globalThis.window = {
  location: { href: 'https://aftory.invalid/', search: '', hash: '' },
  localStorage: storage, sessionStorage: storage,
  matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
  addEventListener: noop, removeEventListener: noop, devicePixelRatio: 1, innerWidth: 1440, innerHeight: 900,
};
globalThis.localStorage = storage;
globalThis.sessionStorage = storage;

const mod = await import(new URL('../.ssr/prerender.js', import.meta.url).href);
const HIDE = '<style>#root[data-pre]{visibility:hidden}</style><noscript><style>#root[data-pre]{visibility:visible}</style></noscript>';
for (const [file, render] of [['dist/index.html', mod.renderHome], ['dist/license.html', mod.renderLicense]]) {
  const path = `${root}${file}`;
  const html = readFileSync(path, 'utf8');
  // text only: pictures and video are left to the live page, so nothing loads twice
  const body = render().replace(/<(img|source)\b[^>]*>/g, '').replace(/<video\b[\s\S]*?<\/video>/g, '')
    .replace(/https:\/\/aftory\.invalid\//g, './');
  if (!html.includes('<div id="root"></div>')) throw new Error(`${file}: empty root not found`);
  const out = html.replace('</head>', `  ${HIDE}\n  </head>`).replace('<div id="root"></div>', `<div id="root" data-pre>${body}</div>`);
  writeFileSync(path, out);
  console.log(`prerendered ${file}: ${(body.length / 1024).toFixed(0)} kB of markup`);
}
rmSync(`${root}.ssr`, { recursive: true, force: true });
