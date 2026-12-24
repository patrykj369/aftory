// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The browser part of T-HOST-02 (run.sh): what INSTALL.md §7 tells a new customer to do, done through the interface only.
const { spawnSync } = require('node:child_process');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require('playwright');

const { FIRST_DAY_INSTALL: install, FIRST_DAY_WORK: work, FIRST_DAY_OUT: out, FIRST_DAY_PASSWORD: password } = process.env;
const site = 'https://localhost:28443';
const vulnerability = 'GHSA-5crp-9r3c-p9vr';
const results = [];
const check = (name, expected, actual, ok) => {
  results.push(`| ${name} | ${expected} | ${ok ? 'PASS' : 'FAIL'} | ${String(actual).replaceAll('|', '/')} |`);
  console.log(`[${ok ? 'PASS' : 'FAIL'}] ${name}: ${actual}`);
  if (!ok) process.exitCode = 1;
};

async function main() {
  const browser = await chromium.launch({ args: ['--host-resolver-rules=MAP idp.firstday 127.0.0.1', '--no-proxy-server'] });
  const context = await browser.newContext({ ignoreHTTPSErrors: true, locale: 'en-GB', viewport: { width: 1360, height: 900 }, deviceScaleFactor: 2 });
  const page = await context.newPage();
  page.setDefaultTimeout(15_000);
  const main = page.locator('main');
  const button = (name) => page.getByRole('button', { name, exact: typeof name === 'string' });
  const shot = (name) => page.screenshot({ path: path.join(out, `${name}.png`), fullPage: true });
  const open = async (where, heading) => {
    await page.goto(site + where);
    await page.getByRole('heading', { level: 1, name: heading }).waitFor();
  };
  const step = async (name, expected, work_) => {
    try {
      const actual = await work_();
      check(name, expected, actual ?? 'done', true);
    } catch (e) {
      await shot(`failed-${results.length + 1}`).catch(() => undefined);
      check(name, expected, String(e.message).split('\n')[0], false);
      throw e;
    }
  };

  await step('Invitation', 'the command prints the whole address and no log lines', async () => {
    const text = fs.readFileSync(path.join(work, 'invitation.txt'), 'utf8');
    const link = text.match(/https:\/\/localhost:28443\/invite#token=\S+/)?.[0];
    if (!link || /LogLevel|^Error/m.test(text)) throw new Error('no complete link, or log lines around it');
    await page.goto(link);
    await button('Sign in').click();
  });
  await step('Sign-in through Keycloak behind a private authority', 'the invited person joins as administrator', async () => {
    await page.waitForURL(/idp\.firstday/);
    await page.fill('#username', 'alice');
    await page.fill('#password', password);
    await page.click('#kc-login');
    await page.getByText('You joined Demo.').waitFor();
  });
  await step('First steps', 'the overview lists six open steps', async () => {
    await open('/', 'Overview');
    await page.getByText(/^6 of 6 still open/).waitFor();
    await shot('1-first-steps');
  });
  await step('Roles', 'the administrator also becomes security manager', async () => {
    await page.getByRole('link', { name: 'Choose who approves' }).click();
    await button('Change roles').click();
    await page.getByRole('group', { name: 'Roles of Alice Admin' }).getByLabel('Security manager').check();
    await shot('2-roles');
    await button('Save roles').click();
    await page.getByText(/Roles saved/).waitFor();
  });
  await step('Product', 'lab-app registered', async () => {
    await open('/products', 'Products');
    await main.locator('summary').getByText('Add product').click();
    await page.getByLabel('Name').fill('Lab App');
    await page.getByLabel('Identifier').fill('lab-app');
    await main.locator('form button[type=submit]').click();
    await page.getByRole('heading', { level: 1, name: 'Lab App' }).waitFor();
  });
  await step('Installed base', '13 new records from three CSV files', async () => {
    await open('/installations/import', 'Import from CSV');
    const files = page.locator('input[type=file]');
    for (const [i, name] of ['customers', 'installations', 'nodes'].entries()) await files.nth(i).setInputFiles(path.join(work, 'demo-out', `${name}.csv`));
    await button('Check files').click();
    await button('Import changes').click();
    await page.getByText('The changes are in the installed base.').waitFor();
    await page.getByText('13 new, 0 changed, 0 rejected').first().waitFor();
  });

  const tokens = {};
  for (const [name, type, kind] of [
    ['Demo pipeline', 'Pipeline', 'Pipeline'],
    ['Demo collector', 'Collector', 'Runtime'],
  ]) {
    await step(`Source ${name}`, 'scope of three installations, active, token shown once', async () => {
      await open('/integrations', 'Integrations and evidence sources');
      await main.locator('summary').getByText('Register source').click();
      const form = main.locator('form').first();
      await form.getByLabel('Name').fill(name);
      await form.getByLabel('Type').selectOption({ label: type });
      for (const box of await form.locator('input[type=checkbox]').all()) await box.uncheck();
      await form.getByLabel(kind, { exact: true }).check();
      await form.locator('button[type=submit]').click();
      await page.getByRole('heading', { level: 1, name }).waitFor();
      if (type === 'Collector') await shot('3-source');
      for (const id of ['lab-cust-a-prod', 'lab-cust-b-prod', 'lab-cust-c-test']) await main.getByLabel(new RegExp(id)).check();
      await button('Save scope').click();
      await page.getByText('3 nodes').or(page.getByText('Saved')).first().waitFor();
      await button('Activate').click();
      await button('Suspend').waitFor();
      await button('Issue credential').click();
      await page.waitForFunction(() => [...document.querySelectorAll('input[readonly]')].some((i) => i.value.length > 30));
      tokens[type] = await page.evaluate(() => [...document.querySelectorAll('input[readonly]')].map((i) => i.value).find((v) => v.length > 30));
    });
  }
  await step('Demo data', 'three releases, three SBOMs, four deployments, four observations accepted', async () => {
    const sent = spawnSync('./aftoryctl', ['demo', 'send'], {
      cwd: install,
      encoding: 'utf8',
      env: { ...process.env, AFTORY_DEMO_CACERT: path.join(work, 'ca.crt'), AFTORY_DEMO_PIPELINE_TOKEN: tokens.Pipeline, AFTORY_DEMO_COLLECTOR_TOKEN: tokens.Collector },
    });
    const accepted = (sent.stdout.match(/: accepted$/gm) ?? []).length;
    if (sent.status !== 0 || accepted !== 14) throw new Error(`exit ${sent.status}, ${accepted} accepted`);
    return `${accepted} accepted`;
  });

  const release = async (name) => {
    await open('/products', 'Products');
    await main.getByRole('link', { name: 'Lab App' }).click();
    await main.getByRole('link', { name }).first().click();
    await page.getByRole('heading', { level: 1, name }).waitFor();
  };
  const decide = async (outcome, reason, evidence) => {
    await page.getByLabel(outcome, { exact: true }).check();
    await page.getByLabel(/^Reason/).fill(reason);
    if (evidence) await page.getByLabel(/^Evidence references/).fill(evidence);
    await button(/^Save as draft/).click();
    await button(/^Approve revision/).click();
    await page.getByText('Approved. The decision is in force.').waitFor();
  };
  for (const build of ['lab-app-b101', 'lab-app-b103']) {
    await step(`Assessment of ${build}`, 'the finding appears without a reload, one person drafts and approves "affected"', async () => {
      await release(build);
      await page.getByLabel(/^Report file/).setInputFiles(path.join(install, 'demo', 'findings', `${build}.json`));
      await button('Import findings').click();
      await button('Decide').click();
      await decide('Affected', 'Ships Newtonsoft.Json 12.0.3, below the fixed 13.0.1');
    });
  }
  await step('Assessment of lab-app-b102', 'no finding, assessed by identifier as "fixed" with evidence', async () => {
    await release('lab-app-b102');
    await page.getByLabel('Assess a vulnerability not on the list').fill(vulnerability);
    await button('Open').click();
    await decide('Fixed', 'Ships Newtonsoft.Json 13.0.1, the fixed version', 'SBOM revision 1, Newtonsoft.Json 13.0.1');
  });
  await step('Result', 'A fixed, B and C affected, D unknown', async () => {
    await open('/vulnerabilities', 'Vulnerabilities');
    await page.getByLabel('Vulnerability', { exact: true }).fill(vulnerability);
    await button('Check').click();
    const states = {};
    for (const [customer, id] of Object.entries({ A: 'lab-cust-a-prod', B: 'lab-cust-b-prod', C: 'lab-cust-c-test', D: 'lab-cust-d-prod' })) {
      states[customer] = (await main.locator('tr', { hasText: id }).first().locator('td').nth(1).innerText()).split('\n')[0].trim();
    }
    await shot('4-result');
    const seen = JSON.stringify(states);
    if (seen !== JSON.stringify({ A: 'Fixed', B: 'Affected', C: 'Affected', D: 'Unknown' })) throw new Error(seen);
    return seen;
  });
  await step('Overview afterwards', 'no first steps, no "No data yet", the fleet is there', async () => {
    await open('/', 'Overview');
    await page.getByRole('heading', { name: 'Fleet' }).waitFor();
    await page.waitForLoadState('networkidle');
    if ((await page.getByText('First steps').count()) + (await page.getByText('No data yet').count()) > 0) throw new Error('still shown');
    await shot('5-overview');
  });
  await step('Sign-out', 'the session ends and data needs a new sign-in', async () => {
    await page.locator('.account__button').click();
    await Promise.all([page.waitForResponse((r) => r.url().endsWith('/api/v1/auth/logout')), button('Sign out').click()]);
    await page.waitForURL((u) => u.host !== 'localhost:28443' || u.pathname === '/');
    const status = (await context.request.get(`${site}/api/v1/me`)).status();
    if (status !== 401) throw new Error(`HTTP ${status}`);
    return '401';
  });
  await browser.close();
}

main()
  .catch((e) => {
    console.error(String(e.message).split('\n')[0]);
    process.exitCode = 1;
  })
  .finally(() => {
    fs.writeFileSync(path.join(out, 'results.md'), `| Step | Expected | Result | Seen |\n|---|---|---|---|\n${results.join('\n')}\n`);
    console.log(`Results: ${path.join(out, 'results.md')}`);
    process.exit();
  });
