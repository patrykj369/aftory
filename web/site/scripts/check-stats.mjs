// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Visits the built site like a visitor and checks consent and counting in a real browser (docs/109):
//   STATS_URL=http://127.0.0.1:4199/stats STATS_ID=<uuid> npm run build && node scripts/check-stats.mjs
// With UMAMI=http://127.0.0.1:8095 the visits are also passed on to that Umami; SHOTS=<dir> keeps pictures of the window.
// Needs Playwright with Chromium on this computer.
import { createServer } from 'node:http';
import { existsSync, readFileSync, statSync } from 'node:fs';
import { extname, normalize } from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const { chromium, devices } = createRequire(import.meta.url)('playwright');
const dist = fileURLToPath(new URL('../dist/', import.meta.url)), PORT = 4199, SITE = `http://127.0.0.1:${PORT}`;
const TYPES = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.webp': 'image/webp', '.avif': 'image/avif', '.png': 'image/png', '.woff2': 'font/woff2', '.json': 'application/json' };
let got = [];
const server = createServer(async (req, res) => {
  const path = decodeURI(req.url.split('?')[0]);
  if (path === '/stats/api/send') {
    let body = '';
    for await (const part of req) body += part;
    got.push({ ...JSON.parse(body).payload, cookie: req.headers.cookie });
    // the address of a visitor in Warsaw's network, so that Umami has a place to work out
    const answer = process.env.UMAMI ? await fetch(`${process.env.UMAMI}/api/send`, { method: 'POST', headers: { 'Content-Type': 'application/json', 'User-Agent': req.headers['user-agent'], 'X-Forwarded-For': '212.77.98.9' }, body }) : null;
    if (answer && !answer.ok) problem(`Umami answered ${answer.status}: ${await answer.text()}`);
    return void res.writeHead(200, { 'Content-Type': 'application/json' }).end('{}');
  }
  let file = dist + normalize(path).slice(1);
  if (existsSync(file) && statSync(file).isDirectory()) file += '/index.html';
  if (!existsSync(file)) return void res.writeHead(404).end();
  res.writeHead(200, { 'Content-Type': TYPES[extname(file)] ?? 'application/octet-stream' }).end(readFileSync(file));
}).listen(PORT, '127.0.0.1');

const problems = [];
const problem = (p) => problems.push(p);
const check = (ok, what) => { console.log(`${ok ? 'ok ' : 'NOT'} ${what}`); if (!ok) problem(what); };
const browser = await chromium.launch();
const ua = (d) => ({ userAgent: (d.userAgent ?? 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.0.0 Safari/537.36') });
const open = async (opts = {}) => {
  // reduced motion shows still pictures: no 3D is drawn in software
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, locale: 'pl-PL', reducedMotion: 'reduce', ...opts, ...ua(opts) });
  const page = await context.newPage();
  page.on('pageerror', (e) => problem(e.message));
  page.on('request', (r) => { if (!r.url().startsWith(SITE) && !/^(data|blob):/.test(r.url())) problem(`request to ${r.url()}`); });
  return page;
};
const names = () => got.map((g) => g.name ?? 'visit');
const wait = (page, name) => page.waitForTimeout(0).then(async () => { for (let i = 0; i < 40 && !names().includes(name); i++) await page.waitForTimeout(100); return names().includes(name); });
const shot = (page, name) => process.env.SHOTS && page.screenshot({ path: `${process.env.SHOTS}/${name}.png` });

// a Polish visitor from another site who agrees
let page = await open();
await page.goto(`${SITE}/?utm_source=newsletter&utm_campaign=start`, { referer: 'https://news.example/post' });
await page.waitForSelector('.consent');
check(page.url().startsWith(`${SITE}/pl/?utm_source=newsletter`) && !page.url().includes('from='), 'moved to Polish with the campaign, without the helper in the address');
await page.locator('.hero .btn').first().click();
await page.waitForTimeout(300);
check(got.length === 0 && await page.evaluate(() => localStorage.length) === 0, 'nothing sent or stored before the answer');
check((await page.locator('.consent').evaluate((e) => { const [a, b] = [...e.querySelectorAll('.consent__go .btn')].map((x) => ({ w: x.offsetHeight, c: getComputedStyle(x).backgroundColor })); return a.w === b.w && a.c === b.c; })), 'both answers look the same');
await page.getByRole('button', { name: 'Zgadzam się', exact: true }).click();
check(await wait(page, 'visit') && got[0].referrer === 'https://news.example' && got[0].url === '/pl/?utm_source=newsletter&utm_campaign=start', 'the visit has its source and campaign');
await page.locator('#pricing').scrollIntoViewIfNeeded();
await page.locator('#pricing input[type=range]').fill('60');
check(await wait(page, 'pricing'), 'pricing slider');
await page.locator('#faq summary').first().click();
check(await wait(page, 'question'), 'question in the FAQ');
check(await wait(page, 'section'), 'section read');
await page.locator('.install__more button').click();
check(await wait(page, 'install-copy'), 'install commands copied');
await page.locator('.cafi__btn').click();
check(await wait(page, 'contact-open'), 'contact window');
await page.keyboard.press('Escape');
await page.locator('.hero__demo').click();
check(await wait(page, 'demo'), 'demo opened, also while leaving the page');
got = [];
await page.goto(`${SITE}/pl/blog/`);
check(await wait(page, 'visit') && await page.locator('.consent').count() === 0, 'the next page counts without asking again');
await page.getByRole('button', { name: 'Zmień zgodę' }).click();
await shot(page, 'zmiana-zgody');
await page.getByRole('button', { name: 'Nie zgadzam się' }).click();
got = [];
await page.reload();
await page.waitForTimeout(500);
check(got.length === 0 && await page.locator('.consent').count() === 0, 'nothing after the consent is withdrawn');
check((await page.context().cookies()).length === 0, 'no cookies');

// the signal of the browser
page = await open();
await page.addInitScript(() => Object.defineProperty(navigator, 'globalPrivacyControl', { value: true }));
await page.goto(`${SITE}/pl/blog/`);
await page.waitForTimeout(500);
check(await page.locator('.consent').count() === 0 && got.length === 0, 'Global Privacy Control is a no');

// the window on small screens, in both languages and themes
for (const [name, opts, path] of [['telefon-pl', devices['iPhone 14'], 'pl/'], ['telefon-en', { viewport: { width: 320, height: 640 }, locale: 'en-GB', colorScheme: 'light' }, ''], ['komputer-pl', { colorScheme: 'dark' }, 'pl/'], ['maly-laptop-pl', { viewport: { width: 1024, height: 680 } }, 'pl/'], ['komputer-jasny-en', { locale: 'en-GB', colorScheme: 'light' }, 'privacy.html']]) {
  page = await open(opts);
  await page.goto(`${SITE}/${path}`);
  await page.waitForSelector('.consent');
  const fits = await page.locator('.consent').evaluate((e) => { const r = e.getBoundingClientRect(); return r.left >= 0 && r.right <= innerWidth && r.bottom <= innerHeight && r.top > 0 && e.scrollHeight <= e.clientHeight + 1 && document.documentElement.scrollWidth <= innerWidth; });
  check(fits, `the window fits: ${name}`);
  const covered = await page.evaluate(() => { const c = document.querySelector('.consent').getBoundingClientRect(); return [...document.querySelectorAll('.hero .btn')].filter((b) => b.offsetWidth).some((b) => { const r = b.getBoundingClientRect(); return r.right > c.left && r.left < c.right && r.bottom > c.top && r.top < c.bottom; }); });
  check(!covered, `the buttons of the opening stay free: ${name}`);
  await shot(page, name);
}
await browser.close();
server.close();
console.log(problems.length ? `\n${problems.length} problems:\n${[...new Set(problems)].join('\n')}` : '\nno problems');
process.exit(problems.length ? 1 : 0);
