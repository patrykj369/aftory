// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Buys on the built site like a visitor, from a shop in test mode (docs/110 §4):
//   SHOP_URL=http://127.0.0.1:8097 npm run build && node scripts/check-shop.mjs
// The shop must run at SHOP (default http://127.0.0.1:8097) with SHOP_SITE_URL=http://127.0.0.1:4199. SHOTS=<dir> keeps pictures.
// Needs Playwright with Chromium on this computer.
import { createServer } from 'node:http';
import { existsSync, readFileSync, statSync } from 'node:fs';
import { extname, normalize } from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const { chromium, devices } = createRequire(import.meta.url)('playwright');
const SHOP = process.env.SHOP ?? 'http://127.0.0.1:8097', PORT = 4199, SITE = `http://127.0.0.1:${PORT}`;
const dist = fileURLToPath(new URL('../dist/', import.meta.url));
const TYPES = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.webp': 'image/webp', '.avif': 'image/avif', '.png': 'image/png', '.woff2': 'font/woff2', '.json': 'application/json' };
const server = createServer((req, res) => {
  let file = dist + normalize(decodeURI(req.url.split('?')[0])).slice(1);
  if (existsSync(file) && statSync(file).isDirectory()) file += '/index.html';
  if (!existsSync(file)) return void res.writeHead(404).end();
  res.writeHead(200, { 'Content-Type': TYPES[extname(file)] ?? 'application/octet-stream' }).end(readFileSync(file));
}).listen(PORT, '127.0.0.1');

const problems = [];
const check = (ok, what) => { console.log(`${ok ? 'ok ' : 'NOT'} ${what}`); if (!ok) problems.push(what); };
const browser = await chromium.launch();
const open = async (opts = {}) => {
  const context = await browser.newContext({ viewport: { width: 1440, height: 1000 }, deviceScaleFactor: 2, locale: 'pl-PL', reducedMotion: 'reduce', ...opts });
  await context.grantPermissions(['clipboard-read', 'clipboard-write'], { origin: SITE });
  const page = await context.newPage();
  page.on('pageerror', (e) => problems.push(e.message));
  page.on('request', (r) => { if (![SITE, SHOP].some((s) => r.url().startsWith(s)) && !/^(data|blob):/.test(r.url())) problems.push(`request to ${r.url()}`); });
  return page;
};
const shot = async (page, name, fullPage = true) => {
  if (!process.env.SHOTS) return;
  if (fullPage) { await page.evaluate(() => { document.activeElement?.blur(); window.scrollTo(0, 0); }); await page.waitForTimeout(700); }
  await page.screenshot({ path: `${process.env.SHOTS}/${name}.png`, fullPage });
};
const fits = async (page, name) => check(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), `nothing sticks out: ${name}`);
const fill = async (page, data) => { for (const [label, value] of Object.entries(data)) await page.getByLabel(label, { exact: true }).fill(value); };
const FIRMA = { 'Nazwa firmy': 'Przykładowa Firma sp. z o.o.', NIP: '526-000-12-46', 'Ulica i numer': 'ul. Długa 5/12', 'Kod pocztowy': '00-238', 'Miejscowość': 'Warszawa', 'E-mail do klucza i faktur': 'it@firma.example' };

// from the price list to the key
let page = await open();
await page.goto(`${SITE}/pl/`);
await page.locator('#pricing input[type=range]').fill('60');
await page.locator('#pricing .pcalc__bill button').nth(1).click();
await page.locator('#pricing').scrollIntoViewIfNeeded();
await page.waitForTimeout(400);
await shot(page, 'cennik', false);
const wanted = await page.locator('#pricing .pricing__cta .btn--primary').getAttribute('href');
await page.locator('#pricing .pricing__cta .btn--primary').click();
await page.waitForSelector('form.buy');
check(new URL(page.url()).pathname === '/pl/kup.html' && wanted.endsWith(new URL(page.url()).search), 'the button opens the purchase with the plan');
const total = () => page.locator('.buy__total dd').innerText();
check((await total()).replace(/\s/g, ' ') === '7670,40 zł', `the yearly price of the plan: ${await total()}`);
await page.getByRole('button', { name: 'Miesięcznie' }).click();
await page.locator('.buy__plans label').first().click();
check((await total()).replace(/\s/g, ' ').startsWith('299'), 'another plan changes the sum');
await page.getByRole('button', { name: 'Zamawiam i płacę' }).click();
check(await page.locator('.buy__field small').count() === 6 && await page.evaluate(() => document.activeElement.getAttribute('aria-invalid')) === 'true', 'an empty form names every field and goes to the first');
await shot(page, 'braki');
await fill(page, { ...FIRMA, NIP: '1234567890' });
await page.locator('.buy__agree input').check();
await page.getByRole('button', { name: 'Zamawiam i płacę' }).click();
await page.getByText('Wpisz poprawny numer').waitFor();
check(await page.locator('.buy__field small').count() === 1, 'the shop refuses a wrong NIP');
await fill(page, FIRMA);
check(await page.locator('.buy__error').count() === 0, 'the message goes away with the last correction');
await shot(page, 'zakup');
await page.getByRole('button', { name: 'Zamawiam i płacę' }).click();
await page.waitForURL(`${SHOP}/test-pay/*`);
await page.getByRole('link').click();
await page.waitForSelector('form.buy');
check((await total()).replace(/\s/g, ' ').startsWith('299'), 'going back without paying keeps the plan');
await fill(page, FIRMA);
await page.locator('.buy__agree input').check();
await page.getByRole('button', { name: 'Zamawiam i płacę' }).click();
await page.waitForURL(`${SHOP}/test-pay/*`);
await shot(page, 'platnosc-probna', false);
await page.getByRole('button').click();
await page.waitForSelector('.buy__key');
const key = await page.locator('.buy__key').innerText();
check(key.startsWith('aftory-license-v1.'), 'the key is on the page');
await page.getByRole('button', { name: 'Skopiuj klucz' }).click();
check(await page.evaluate(() => navigator.clipboard.readText()) === key, 'the key is copied');
await shot(page, 'klucz');
await fits(page, 'key');
check((await page.context().cookies()).length === 0, 'no cookies');
const link = page.url();
await page.locator('.lang').first().click();
await page.waitForSelector('.buy__key');
check(new URL(page.url()).pathname === '/buy.html' && await page.locator('.buy__key').innerText() === key, 'the order stays open in the other language');

// the order opened again from the e-mail, light, on a phone
page = await open({ ...devices['iPhone 14'], colorScheme: 'light', reducedMotion: 'reduce' });
await page.goto(link);
await page.waitForSelector('.buy__key');
await fits(page, 'key on a phone');
await shot(page, 'telefon-klucz');

// a payment that is confirmed late, then a year that ends soon and is extended; the shop's answers are changed on the way
page = await open();
let asked = 0, sent = null;
await page.route(`${SHOP}/orders/*`, async (r) => { const answer = await r.fetch(); await r.fulfill({ response: answer, json: { ...await answer.json(), yearly: true, canRenew: true, canManage: false, paid: ++asked > 1 } }); });
await page.route(`${SHOP}/orders`, (r) => { sent = r.request().postDataJSON(); return r.fulfill({ status: 409, headers: { 'Access-Control-Allow-Origin': SITE }, json: { error: 'not_renewable' } }); });
await page.goto(link);
await page.getByText('Czekamy na potwierdzenie').waitFor();
await page.waitForSelector('.buy__key');
check(asked === 2, 'the page waits for the payment and then shows the key');
await page.getByRole('button', { name: 'Przedłuż na kolejny okres' }).click();
check(await page.getByLabel('Nazwa firmy').inputValue() === FIRMA['Nazwa firmy'] && await page.getByText('Przedłuża licencję AFT-').isVisible(), 'extending keeps the company and names the license');
await page.locator('.buy__agree input').check();
await page.getByRole('button', { name: 'Zamawiam i płacę' }).click();
await page.getByText('nie można jeszcze przedłużyć').waitFor();
check(sent.renews === link.split('=')[1] && sent.yearly && sent.total === 287040, 'the order says what it extends');

// an unknown order and a shop that is down
page = await open({ ...devices['iPhone 14'], reducedMotion: 'reduce' });
await page.goto(`${SITE}/pl/kup.html#order=${'0'.repeat(32)}`);
await page.reload();
await page.getByText('Nie znajdujemy tego zamówienia').waitFor();
check(true, 'an unknown order is said to be one');
await page.route(`${SHOP}/**`, (r) => r.abort());
await page.goto(`${SITE}/pl/kup.html`);
await page.getByText('Zakup online teraz nie działa').waitFor();
await page.locator('.buy__error button').click();
check(await page.locator('.cafi__form textarea').isVisible(), 'when the shop is down the visitor can write');

for (const [name, opts, path] of [['telefon', devices['iPhone 14'], 'pl/kup.html?plan=200&period=year'], ['maly-telefon-en', { viewport: { width: 320, height: 640 }, locale: 'en-GB', colorScheme: 'light' }, 'buy.html'], ['komputer-jasny-en', { locale: 'en-GB', colorScheme: 'light' }, 'buy.html?plan=1000&period=year'], ['komputer-ciemny', { colorScheme: 'dark' }, 'pl/kup.html?plan=200'], ['tablet', { viewport: { width: 820, height: 1100 } }, 'pl/kup.html'], ['regulamin', {}, 'pl/regulamin.html']]) {
  page = await open({ ...opts });
  await page.goto(`${SITE}/${path}`);
  await page.waitForSelector(name === 'regulamin' ? '.prose' : 'form.buy');
  await fits(page, name);
  await shot(page, name);
}
await browser.close();
server.close();
console.log(problems.length ? `\n${problems.length} problems:\n${[...new Set(problems)].join('\n')}` : '\nno problems');
process.exit(problems.length ? 1 : 0);
