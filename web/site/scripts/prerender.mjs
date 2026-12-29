// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// After `vite build` this writes one HTML file per page and language into dist/,
// from the two built templates (index.html for the front page, text.html for the
// rest), plus security.txt, robots.txt and, when SITE_URL is set, the sitemap
// and the feeds.
// Text pages are complete HTML that the browser shows at once. The front page keeps
// its text for crawlers and readers without JavaScript, invisible until main.tsx
// draws the live page over it, so its intro runs exactly as without this step.
// Usage: vite build && vite build --ssr src/prerender.tsx --outDir .ssr && node scripts/prerender.mjs
import { mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const site = (process.env.SITE_URL ?? '').replace(/\/+$/, '');
const root = fileURLToPath(new URL('..', import.meta.url));
const dist = `${root}dist/`;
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
const templates = { home: readFileSync(`${dist}index.html`, 'utf8'), text: readFileSync(`${dist}text.html`, 'utf8') };
rmSync(`${dist}text.html`);

const put = (file, text) => { mkdirSync(dirname(dist + file), { recursive: true }); writeFileSync(dist + file, text); };
const swap = (html, from, to) => {
  if (!html.includes(from)) throw new Error(`template without ${from}`);
  return html.replace(from, () => to);
};

for (const r of mod.routes) {
  const home = r.page === 'home';
  // the page for a missing address opens at any depth, so its links start at the site root
  const base = r.page === 'missing' ? (site ? new URL(`${site}/`).pathname : '/') : r.root;
  const page = { ...r, root: base };
  let body = mod.render(page);
  // the front page keeps text only: pictures and video are left to the live page, so nothing loads twice
  if (home) body = body.replace(/<(img|source)\b[^>]*>/g, '').replace(/<video\b[\s\S]*?<\/video>/g, '').replace(/--sheet:url\([^)]*\);?/g, '');
  if (body.includes('aftory.invalid')) throw new Error(`${r.file}: an address of the build is left in the page`);
  let html = (home ? templates.home : templates.text).replace(/(src|href)="\.\//g, (_, a) => `${a}="${base}`);
  html = swap(html, '<html lang="en">', `<html lang="${r.lang}" data-page="${r.page}" data-root="${base}" data-other="${r.other}">`);
  html = swap(html, '<!--head-->', mod.headTags(page, site) + (home ? `\n    ${HIDE}` : ''));
  html = swap(html, '<div id="root"></div>', `<div id="root"${home ? ' data-pre' : ''}>${body}</div>`);
  put(r.file, html);
  console.log(`${r.file}: ${(html.length / 1024).toFixed(0)} kB`);
}
put('robots.txt', mod.robots(site));
put('.well-known/security.txt', mod.securityTxt(site, new Date()));
if (site) {
  put('sitemap.xml', mod.sitemap(site));
  put('blog/feed.xml', mod.feed('en', site));
  put('pl/blog/feed.xml', mod.feed('pl', site));
} else console.log('SITE_URL is not set: no canonical addresses, sitemap or feeds in this build');
if (!process.env.STATS_URL) console.log('STATS_URL is not set: this build counts no visits and shows no consent window (docs/109)');
if (!process.env.SHOP_URL) console.log('SHOP_URL is not set: this build sells nothing and has no purchase page (docs/110)');
rmSync(`${root}.ssr`, { recursive: true, force: true });
