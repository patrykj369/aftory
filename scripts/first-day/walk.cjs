// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The browser part of T-HOST-02 (run.sh): what INSTALL.md §7 tells a new customer to do, done through the interface only,
// then the work on one vulnerability up to its closure, and the work on a fault of the product (areas.cjs).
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
  // The parts of a record are tabs, each a link with its own address.
  const tab = async (name) => {
    const link = main.locator('.section-tabs').getByRole('link', { name });
    await link.click();
    await main.locator('.section-tabs a[aria-current="page"]', { hasText: name }).waitFor();
  };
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
    await button('Change access').click();
    await page.getByRole('group', { name: 'Roles of Alice Admin' }).getByLabel('Security manager').check();
    await shot('2-roles');
    await button('Save access').click();
    await page.getByText(/Access saved/).waitFor();
  });
  await step('Product', 'lab-app registered', async () => {
    await open('/products', 'Products');
    await main.locator('summary').getByText('Add product').click();
    // Within the form: the search field above the list is called "Name or identifier".
    const form = main.locator('form', { hasText: 'Identifier' });
    await form.getByLabel('Name').fill('Lab App');
    await form.getByLabel('Identifier').fill('lab-app');
    await form.locator('button[type=submit]').click();
    await page.getByRole('heading', { level: 1, name: 'Lab App' }).waitFor();
  });
  await step('Installed base', '13 new records from three CSV files', async () => {
    await open('/installations/import', 'Import from a file');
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
    ['Demo collector', 'Collector', 'Running version'],
  ]) {
    await step(`Source ${name}`, 'scope of three installations, active, token shown once', async () => {
      await open('/integrations', 'Integrations');
      await main.locator('summary').getByText('Add a source').click();
      const form = main.locator('form').first();
      await form.getByLabel('Name').fill(name);
      await form.getByLabel('Type').selectOption({ label: type });
      for (const box of await form.locator('input[type=checkbox]').all()) await box.uncheck();
      await form.getByLabel(kind, { exact: true }).check();
      await form.locator('button[type=submit]').click();
      await page.getByRole('heading', { level: 1, name }).waitFor();
      if (type === 'Collector') await shot('3-source');
      await tab('Scope');
      for (const id of ['lab-cust-a-prod', 'lab-cust-b-prod', 'lab-cust-c-test']) await main.getByLabel(new RegExp(id)).check();
      await button('Save scope').click();
      await page.getByText('Saved.').waitFor();
      await tab('Status');
      await button('Activate').click();
      await button('Suspend').waitFor();
      await tab('Connection');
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
      await button('Import a scanner report').click();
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
    await page.getByRole('heading', { name: 'Versions at customers' }).waitFor();
    await page.waitForLoadState('networkidle');
    if ((await page.getByText('First steps').count()) + (await page.getByText('No data yet').count()) > 0) throw new Error('still shown');
    await shot('5-overview');
  });
  const campaign = async () => {
    await open('/campaigns', 'Campaigns');
    await main.getByRole('link', { name: `${vulnerability} in Lab App` }).click();
    await page.getByRole('heading', { level: 1, name: `${vulnerability} in Lab App` }).waitFor();
  };
  await step('Campaign', 'starts from the vulnerability, only the fixed release can be the target', async () => {
    await open(`/vulnerabilities?vulnerabilityId=${vulnerability}`, 'Vulnerabilities');
    await main.getByRole('link', { name: 'Start a campaign' }).click();
    await main.locator('option', { hasText: 'Lab App' }).waitFor({ state: 'attached' });
    await main.locator('select').first().selectOption({ label: 'Lab App' });
    await page.getByLabel('Lead').fill('Alice Admin');
    await button('Start campaign').click();
    await button('Choose').click();
    const target = main.locator('.campaign-target select');
    await target.waitFor();
    const offered = await target.locator('option').allInnerTexts();
    if (offered.join() !== 'Not chosen yet,lab-app-b102 (1.4.1)') throw new Error(offered.join());
    await target.selectOption({ index: 1 });
    await button('Save target').click();
    await main.locator('.campaign-facts').getByRole('link', { name: 'lab-app-b102' }).waitFor();
    return offered.slice(1).join();
  });
  await step('Gap planner', 'one action covers the missing measurement of D, approval makes one task', async () => {
    await open('/settings/actions', 'Action catalogue');
    await main.locator('summary', { hasText: 'Add action' }).click();
    const form = main.locator('form', { hasText: 'Minutes of work' });
    await form.getByLabel('Name').fill('Read the collector on the server');
    await form.getByLabel('Type').selectOption('runtime_measurement');
    await form.getByLabel('Owner').fill('Operations');
    await form.getByLabel('Minutes of work').fill('15');
    await form.getByRole('button', { name: 'Add' }).click();
    await main.locator('.catalog__item', { hasText: 'Read the collector' }).waitFor();
    await campaign();
    await tab('Gap planner');
    await main.locator('section', { hasText: 'Checks, those that close most first' }).getByRole('cell', { name: 'Read the collector on the server' }).waitFor();
    await button('Approve and create tasks (1)').click();
    await main.getByRole('link', { name: 'Open the campaign tasks' }).click();
    await main.getByText('Read the collector on the server · lab-cust-d-prod').waitFor();
  });
  await step('Customer notice', 'says who it cannot reach, tells the two builds of 1.4.1 apart, one person approves', async () => {
    await tab('Communication');
    await button('Prepare a customer notice').click();
    await page.getByText(/no included customer has a current contact/).waitFor();
    const notice = page.url();
    await tab('Recipients');
    await main.locator('tr', { hasText: 'lab-cust-c' }).getByRole('link', { name: 'Customer contacts' }).click();
    await main.locator('summary', { hasText: 'Add contact' }).click();
    const form = main.locator('form', { hasText: 'Email address' });
    await form.getByLabel('Name').fill('Security desk');
    await form.getByLabel('Email address').fill('security@customer-c.example');
    await form.getByRole('button', { name: 'Add contact' }).click();
    await main.locator('tr', { hasText: 'Security desk' }).getByRole('button', { name: 'Confirm' }).click();
    await page.getByLabel(/^How was Security desk confirmed/).fill('Phone call with the customer');
    await main.locator('form', { hasText: 'How was Security desk confirmed' }).getByRole('button', { name: 'Confirm' }).click();
    await main.getByText(/^Confirmed by/).waitFor();
    await page.goto(notice);
    await button('Refresh recipients').click();
    // The new contact makes a new revision; until the page shows it, the server refuses to submit the old one.
    await button(/^Submit revision 2\b/).waitFor();
    const body = await main.getByLabel('Body').inputValue();
    for (const part of ['affected: 1.4.0, 1.4.1 (lab-app-b103)', 'update to version 1.4.1 (lab-app-b102).']) {
      if (!body.includes(part)) throw new Error(`missing in the text: ${part}`);
    }
    await button(/^Submit revision/).click();
    await button(/^Approve revision/).click();
    await main.getByText('Approved', { exact: true }).first().waitFor();
    await shot('6-notice');
    return '1.4.1 (lab-app-b103) affected, 1.4.1 (lab-app-b102) fixed';
  });
  await step('Closure', 'three dated exceptions, closed with exceptions, never as verified', async () => {
    await campaign();
    await tab('Exceptions');
    for (const id of ['lab-cust-b-prod', 'lab-cust-c-test', 'lab-cust-d-prod']) {
      const form = main.locator('form', { hasText: 'Accepted risk and why' });
      if (!(await form.isVisible())) await main.locator('summary', { hasText: 'Grant exception' }).click();
      await form.getByLabel('Installation').selectOption({ label: id });
      await form.getByLabel('Accepted risk and why').fill('Update window agreed with the customer');
      await form.getByLabel('Ends on').fill(new Date(Date.now() + 30 * 86_400_000).toISOString().slice(0, 10));
      await form.getByRole('button', { name: 'Grant exception' }).click();
      await main.locator('.catalog__item', { hasText: 'Update window agreed' }).filter({ hasText: id }).waitFor();
    }
    await button('Close campaign').click();
    await page.getByLabel('Why it can be closed').fill('The rest is covered until the update window');
    await button('Close with exceptions').click();
    await main.locator('.campaign-facts').getByText('Closed with exceptions').waitFor();
    // The proposed steps are read again after the closure.
    await tab('Tasks');
    await main.getByText('Review the campaign for closing').waitFor({ state: 'detached' });
    await shot('7-campaign');
  });
  await step('Evidence pack for the customer', 'in Polish, in words, with the affected installation', async () => {
    await open('/installations', 'Installations');
    await main.getByRole('link', { name: 'Demo customer C' }).first().click();
    await tab('Contacts and documents');
    await button('Create evidence pack').click();
    await main.getByRole('group', { name: 'Language of the printed version' }).getByRole('button', { name: 'Polish' }).click();
    const save = async (name) => {
      const [download] = await Promise.all([page.waitForEvent('download'), button(name).click()]);
      const file = path.join(out, download.suggestedFilename());
      await download.saveAs(file);
      return file;
    };
    const text = fs.readFileSync(await save('Print view (HTML)'), 'utf8');
    if (!/<td data-label="Stan"><div>Podatna</.test(text) || />\s*[a-z]+(_[a-z]+)+\s*</.test(text)) throw new Error('codes or English words in the pack');
    const pdf = await save('PDF');
    if (!fs.readFileSync(pdf, 'latin1').startsWith('%PDF-1.7')) throw new Error('no PDF');
    return path.basename(pdf);
  });
  await require('./areas.cjs')({ page, main, button, tab, open, step, shot });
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
