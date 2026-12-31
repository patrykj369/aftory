// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Takes the screenshots of the Product page from the browser demo, so they always show the real interface: one per
// screen, theme, language and shape (a wide window and a phone), in public/product/, and the addresses of the screens in the
// demo, in src/screens.json. Run it again after a new recording (scripts/demo-recording.sh) or a change of the interface.
//
// Usage: node scripts/demo.mjs, then node scripts/screens.mjs           every picture
//        node scripts/screens.mjs close                                the panels of the Features page only
//        node scripts/screens.mjs scan alert                           only these
// Needs Playwright with Chromium and ffmpeg with libaom on this computer; the site itself does not depend on them.
import { execFile } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { serveDemo } from './demo.mjs';

const { chromium } = createRequire(import.meta.url)('playwright');
const run = promisify(execFile);
const at = (p) => fileURLToPath(new URL(p, import.meta.url));
const out = at('../public/product/'), tmp = mkdtempSync(join(tmpdir(), 'screens-'));

const { get } = JSON.parse(readFileSync(at('../../../src/Web/src/demo/recording.json'), 'utf8'));
const one = (list, test) => {
  const found = get[list].items.find(test);
  if (!found) throw new Error(`${list}: the recording has no such item`);
  return found;
};
const desk = one('products', (p) => p.externalId === 'desk').id;
const campaign = one('campaigns', (c) => c.campaign.productId === desk && c.campaign.vulnerabilityId).campaign;
const cve = campaign.vulnerabilityId;
const screens = {
  overview: '/',
  alert: `/security-alerts/${one('security-alerts?state=new,acknowledged,resolved&limit=200', (a) => a.state === 'new').id}`,
  impact: `/vulnerabilities?vulnerabilityId=${cve}`,
  installation: `/installations/${one('installations', (i) => i.externalId === 'brennik-prod').id}`,
  planner: '/planner',
  teams: '/teams',
  flows: '/flows',
  drill: '/drill?ecosystem=Maven&name=org.apache.logging.log4j:log4j-core',
  scan: `/customer-scans/${one('customer-scans', (s) => s.customer.name === 'Corvane Insurance').id}`,
  notice: `/customer-notices/${one('customer-notices', (n) => n.notice.state === 'sent').notice.id}`,
  customer: `/customers/${one('customers', (c) => c.externalId === 'brennik').id}/customer-view`,
  cra: `/cra/${one('cra-cases', () => true).id}`,
};
const release = one('products/' + desk + '/releases', () => true).id;
/** one panel of a screen, for the Features page: its address and what the panel is labelled by */
const panels = {
  releases: [`/releases/${release}/technical-file`, 'techfile-list'],
  installations: ['/installations', 'dash-state'],
  evidence: [screens.installation, 'nodes-title'],
  vulnerabilities: [screens.impact, 'impact-result-title'],
  alerting: [screens.alert, 'alert-facts'],
  fixing: [`/campaigns/${one('campaigns', (c) => c.campaign.productId !== desk && c.campaign.vulnerabilityId && c.campaign.status === 'open').campaign.id}`, 'campaign-scope'],
  customers: [screens.scan, 'scan-answers-title'],
  cra: [screens.cra, 'cra-clocks'],
  running: ['/administration/audit', 'audit-title'],
};
const labels = {};
for (const [name, [address, label]] of Object.entries(panels)) { screens[`close-${name}`] = address; labels[`close-${name}`] = label; }
writeFileSync(at('../src/screens.json'), `${JSON.stringify(screens, null, 2)}\n`);
const want = process.argv.slice(2), names = Object.keys(screens).filter((n) => !want.length || want.includes(n) || (want.includes('close') && labels[n]));

const SHAPES = { wide: { width: 1200, height: 1500, scale: 1.6 }, tall: { width: 390, height: 1240, scale: 2 } };
/** a panel is drawn in a narrower window, so its text stays readable in half a page */
const PANELS = { wide: { width: 1000, height: 1100, scale: 2, high: 720 }, tall: { width: 390, height: 1240, scale: 2, high: 500 } };
const server = await serveDemo(), browser = await chromium.launch();
mkdirSync(join(out, 'light'), { recursive: true });
for (const theme of ['dark', 'light']) await Promise.all(['en', 'pl'].flatMap((lang) => Object.entries(SHAPES).map(async ([shape, s]) => {
  const page = await browser.newPage({ viewport: { width: s.width, height: s.height }, deviceScaleFactor: s.scale, locale: lang });
  for (const name of names) {
    const address = screens[name], label = labels[name], panel = PANELS[shape];
    await page.setViewportSize(label ? { width: panel.width, height: panel.height } : { width: s.width, height: s.height });
    await page.goto(`${server.url}?lang=${lang}&theme=${theme}#${address}`);
    await page.reload();
    await page.waitForSelector('main .panel, main table');
    // the page around the picture says that the data are invented, so the demo's own bar is not repeated in each;
    // the guide's invitation is for a first visit, not for a picture
    await page.addStyleTag({ content: '.demo { --demo-bar-h: 0px !important; } .demo-bar, .guide-welcome { display: none !important; }' });
    await page.waitForTimeout(400);
    const png = join(tmp, `${theme}-${name}-${lang}-${shape}.png`);
    if (label) {
      const box = await page.locator(`main [aria-labelledby="${label}"]`).first().boundingBox();
      await page.screenshot({ path: png, fullPage: true, clip: { x: box.x, y: box.y, width: box.width, height: panel.high } });
    } else await page.screenshot({ path: png });
    await run('ffmpeg', ['-v', 'error', '-y', '-i', png, '-c:v', 'libaom-av1', '-still-picture', '1', '-crf', '30', '-cpu-used', '6', '-pix_fmt', 'yuv444p', join(out, theme === 'light' ? 'light' : '', `${name}-${lang}-${shape}.avif`)]);
  }
  await page.close();
})));
await browser.close();
server.close();
rmSync(tmp, { recursive: true });
