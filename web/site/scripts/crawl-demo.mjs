// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Walks through every screen of the built browser demo that a link leads to, in both languages, on a computer and on a
// phone. Fails when the recording lacks an answer, a page breaks or is wider than the window, a request leaves the demo,
// or something is stored in the browser. Run it after a new recording: node scripts/demo.mjs && node scripts/crawl-demo.mjs
// Needs Playwright with Chromium on this computer.
import { createRequire } from 'node:module';
import { serveDemo } from './demo.mjs';

const { chromium, devices } = createRequire(import.meta.url)('playwright');
const ID = /[0-9a-f]{8}-[0-9a-f-]{27}/g;
/** enough of one kind of screen: 25 installations look alike, their data do not */
const PER_KIND = 30, SETTLE_MS = 130;

const server = await serveDemo(), browser = await chromium.launch();
const problems = new Set();
await Promise.all(['en', 'pl'].flatMap((lang) => [{ viewport: { width: 1440, height: 900 } }, devices['iPhone 14']].map(async (device, phone) => {
  const context = await browser.newContext(device), page = await context.newPage();
  const seen = new Set(['#/']), queue = ['#/'], kinds = new Map();
  let where = '#/', screens = 0;
  const problem = (what) => problems.add(`${lang}${phone ? ' phone' : ''} ${where.replace(ID, 'ID')}: ${what}`);
  page.on('console', (m) => ['warning', 'error'].includes(m.type()) && problem(m.text()));
  page.on('pageerror', (e) => problem(e.message));
  page.on('request', (r) => !r.url().startsWith(server.url) && !r.url().startsWith('data:') && problem(`request to ${r.url()}`));
  await page.goto(`${server.url}?lang=${lang}#/`);
  await page.waitForSelector('.shell');
  for (let next = queue.shift(); next; next = queue.shift()) {
    const kind = next.replace(ID, 'ID');
    kinds.set(kind, (kinds.get(kind) ?? 0) + 1);
    if (kinds.get(kind) > PER_KIND) continue;
    where = next;
    screens++;
    await page.evaluate((h) => { location.hash = h; }, next);
    await page.waitForTimeout(SETTLE_MS);
    const found = await page.evaluate(() => ({
      links: [...document.querySelectorAll('a[href^="#/"]')].map((a) => a.getAttribute('href')),
      over: document.documentElement.scrollWidth - innerWidth,
      missing: !!document.querySelector('#missing-title'),
    }));
    if (found.over > 0) problem(`${found.over} px wider than the window`);
    if (found.missing) problem('no such page');
    for (const l of found.links) if (!seen.has(l)) { seen.add(l); queue.push(l); }
  }
  const stored = await page.evaluate(() => localStorage.length + sessionStorage.length + document.cookie.length);
  if (stored) problem('something is stored in the browser');
  console.log(`${lang}${phone ? ' phone' : ''}: ${screens} screens of ${kinds.size} kinds`);
  await context.close();
})));
await browser.close();
server.close();
if (problems.size) { console.error([...problems].join('\n')); process.exit(1); }
console.log('No problems.');
