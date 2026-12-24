// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Goes through every step of every built-in instruction (PSCP-128, docs/97) on the browser demo, as each role, in both
// languages, on a computer and on a phone, with nothing but the "Next" button. Fails when a step does not find its
// section, the section is out of sight or under the guide, a list has no record to open, or a page breaks.
//
// Usage: node scripts/demo.mjs && node scripts/walk-guides.mjs [folder for a picture of every step]
// Needs Playwright with Chromium on this computer.
import { mkdirSync } from 'node:fs';
import { createRequire } from 'node:module';
import { join } from 'node:path';
import { argv } from 'node:process';
import { serveDemo } from './demo.mjs';

const { chromium, devices } = createRequire(import.meta.url)('playwright');
const out = argv[2];
if (out) mkdirSync(out, { recursive: true });

const desk = { viewport: { width: 1440, height: 900 } }, laptop = { viewport: { width: 1180, height: 760 } }, phone = devices['iPhone 14'];
const WALKS = [
  { role: 'administrator', lang: 'pl', name: 'desk', device: desk },
  { role: 'administrator', lang: 'en', name: 'phone', device: phone },
  { role: 'security-manager', lang: 'en', name: 'laptop', device: laptop },
  { role: 'operator', lang: 'pl', name: 'phone', device: phone },
  { role: 'viewer', lang: 'en', name: 'desk', device: desk },
];
const SETTLE_MS = 3000;

const server = await serveDemo(), browser = await chromium.launch();
const problems = [];
await Promise.all(WALKS.map(async ({ role, lang, name, device }) => {
  // The page's own scrolling jumps instead of gliding, so a step can be judged as soon as it is there.
  const context = await browser.newContext({ ...device, reducedMotion: 'reduce' }), page = await context.newPage();
  let where = 'start', steps = 0;
  const problem = (what) => problems.push(`${role} ${lang} ${name}, ${where}: ${what}`);
  page.on('pageerror', (e) => problem(e.message));
  // The recording belongs to an administrator; the role alone is changed, which is what decides about screens and guides.
  await page.route('**/recording*.json', async (route) => {
    const response = await route.fetch(), body = await response.json();
    for (const m of body.get.me.memberships) m.roles = [role];
    await route.fulfill({ response, json: body });
  });
  await page.goto(`${server.url}?lang=${lang}#/guide`);
  await page.waitForSelector('.guide-list__item');
  const count = await page.locator('.guide-list__item').count();
  for (let g = 0; g < count; g++) {
    await page.evaluate(() => { location.hash = '#/guide'; });
    const item = page.locator('.guide-list__item').nth(g);
    const id = (await item.locator('h3').getAttribute('id'))?.replace('guide-', '');
    where = id;
    await item.getByRole('button').click();
    for (let s = 1; await page.locator('.guide__step').count(); s++) {
      where = `${id} step ${s}`;
      steps++;
      const seen = () => page.evaluate(() => {
        const mark = document.querySelector('[data-guide-mark]'), panel = document.querySelector('.guide');
        if (!mark) return 'its section is not on the screen';
        const box = mark.getBoundingClientRect(), card = panel.getBoundingClientRect(), fixed = getComputedStyle(panel).position === 'fixed';
        if (box.top < 0 && box.bottom < 100) return 'its section is above the window';
        const over = document.documentElement.scrollWidth - innerWidth;
        if (over > 0) return `${over} px wider than the window`;
        if (box.top > (fixed && card.width > innerWidth / 2 ? card.top : innerHeight) - 40) return 'its section is below the window or under the guide';
        return null;
      });
      let wrong = 'not looked at';
      // Twice in a row, because a list that is still loading moves the section.
      for (let t = 0, good = 0; t < SETTLE_MS && good < 2; t += 80) {
        await page.waitForTimeout(80);
        wrong = await seen();
        good = wrong ? 0 : good + 1;
      }
      if (wrong) problem(wrong);
      if (out) await page.screenshot({ path: join(out, `${role}-${lang}-${name}-${id}-${s}.png`) });
      const before = await page.locator('.guide__step').innerText();
      await page.locator('.guide__actions .button-primary').click();
      const note = page.locator('.guide__note');
      if ((await page.locator('.guide__step').count()) && (await page.locator('.guide__step').innerText()).startsWith(before)) {
        problem(`cannot go on: ${await note.innerText().catch(() => 'no reason given')}`);
        break;
      }
    }
  }
  console.log(`${role} ${lang} ${name}: ${count} instructions, ${steps} steps`);
  await context.close();
}));
await browser.close();
server.close();
if (problems.length) { console.error(problems.join('\n')); process.exit(1); }
console.log('No problems.');
