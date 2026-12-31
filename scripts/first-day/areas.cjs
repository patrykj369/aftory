// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The part of walk.cjs about a fault of the product itself (T-HOST-02, docs/114 to docs/116): the same installed base is asked
// who has the fault, who can move to the release with the fix and where to put the fix. The decision starts the campaign.
const releases = { b101: '1.4.0', b102: '1.4.1 (lab-app-b102)', b103: '1.4.1 (lab-app-b103)' };
const installations = { A: 'lab-cust-a-prod', B: 'lab-cust-b-prod', C: 'lab-cust-c-test', D: 'lab-cust-d-prod' };

module.exports = async ({ page, main, button, tab, open, step, shot }) => {
  /** A list to choose from, by the label around it. */
  const choice = (where, name) => where.getByRole('combobox', { name, exact: true });
  const summary = (text) => main.locator('summary', { hasText: text });
  /** What a table says about each of the four customers, in the given column. */
  const results = async (column) => {
    const seen = {};
    for (const [customer, id] of Object.entries(installations)) {
      seen[customer] = (await main.locator('tr', { hasText: id }).first().locator('td').nth(column).innerText()).split('\n')[0].trim();
    }
    return JSON.stringify(seen);
  };
  const expect = (seen, wanted) => {
    if (seen !== JSON.stringify(wanted)) throw new Error(seen);
    return seen;
  };
  const product = async () => {
    await open('/products', 'Products');
    await main.getByRole('link', { name: 'Lab App' }).click();
    await page.getByRole('heading', { level: 1, name: 'Lab App' }).waitFor();
  };

  await step('Known issue', 'described, decided per release and approved in three steps; A out, B and C in, D not known', async () => {
    await open('/known-issues/new', 'Add a known issue');
    await choice(main, 'Product').selectOption({ label: 'Lab App' });
    await main.getByLabel(/^Number/).fill('KI-1');
    await main.getByLabel('Title').fill('Export of a long report never ends');
    await main.getByLabel('Symptoms').fill('The export of a report over 10 MB never ends.');
    await button('Save and continue').click();
    for (const [builds, outcome] of [
      [['lab-app-b101', 'lab-app-b103'], 'Has the fault'],
      [['lab-app-b102'], 'Has the fix'],
    ]) {
      for (const build of builds) await main.getByLabel(`Select release ${build}`).check();
      await main.getByLabel(outcome, { exact: true }).check();
      await main.getByLabel(/^How you know/).fill('Export test with 12 MB');
      await button('Save as a draft').click();
      for (const build of builds) await main.locator('tr', { hasText: build }).getByText(`Draft: ${outcome}`).waitFor();
    }
    await button('Continue to approval').click();
    await button('Approve the issue and the decisions').click();
    await main.getByRole('heading', { level: 2, name: 'Who has it' }).waitFor();
    await main.locator('tr', { hasText: installations.D }).waitFor();
    await shot('8-known-issue');
    return expect(await results(1), { A: 'Out of scope', B: 'Has the fault', C: 'Has the fault', D: 'Not enough data' });
  });
  await step('Channels', 'two channels with their releases, approved by one person', async () => {
    await product();
    await button('Create policy').click();
    for (const [n, name, builds] of [
      [1, 'stable', ['lab-app-b102', 'lab-app-b103']],
      [2, 'long', ['lab-app-b101']],
    ]) {
      if (n > 1) await button('Add channel').click();
      const channel = main.getByRole('group', { name: `Channel ${n}` });
      await channel.getByLabel('Channel name').fill(name);
      for (const build of builds) await channel.getByLabel(new RegExp(build)).check();
    }
    await main.getByRole('group', { name: 'Channel 1' }).getByLabel('Default channel').check();
    await button('Save and approve').click();
    await main.getByText('Revision 1 saved and approved.').waitFor();
  });
  await step('Requirements and transitions', 'two builds of 1.4.1 are told apart; the effect is shown before saving', async () => {
    await tab('Requirements and transitions');
    await button(`Requirements of ${releases.b102}`).click();
    await main.getByLabel('This release has no requirements').check();
    await button('Keep the change').click();
    for (const from of [releases.b101, releases.b103]) {
      const form = main.locator('details', { has: page.locator('summary', { hasText: 'Add a transition' }) });
      if (!(await form.getByLabel('From release').isVisible())) await summary('Add a transition').click();
      await choice(form, 'From release').selectOption({ label: from });
      await choice(form, 'To release').selectOption({ label: releases.b102 });
      await choice(form, 'Way back').selectOption({ label: 'Possible' });
      await form.getByRole('button', { name: 'Add a transition' }).click();
      await main.locator('tr', { hasText: `${from} → ${releases.b102}` }).waitFor();
    }
    const pending = main.getByRole('region', { name: 'Changes not saved yet' });
    await choice(pending, 'Target release').selectOption({ label: releases.b102 });
    await pending.getByRole('button', { name: 'Check the effect' }).click();
    await pending.getByText(/installations? changes? (its|their) result/).waitFor();
    await pending.getByRole('button', { name: 'Save and approve' }).click();
    await main.getByText('Saved as version 1.').waitFor();
  });
  await step('Upgrades', 'A is there, B and C can go, D is not guessed', async () => {
    await open('/installations/upgrades', 'Upgrades');
    await choice(main, 'Product').selectOption({ label: 'Lab App' });
    await choice(main, 'Target release').selectOption({ label: releases.b102 });
    await main.locator('tr', { hasText: installations.D }).waitFor();
    await shot('9-upgrades');
    return expect(await results(1), { A: 'Already runs it', B: 'Can go right away', C: 'Can go right away', D: 'Not enough data' });
  });
  await step('Upgrade plan', 'for one customer, step by step, without a promise that the update succeeds', async () => {
    await main.locator('tr', { hasText: installations.B }).getByRole('link', { name: 'Demo customer B' }).click();
    await choice(main, 'Target release').selectOption({ label: releases.b102 });
    await button('Create the plan').click();
    await page.getByRole('heading', { level: 1, name: /way to/ }).waitFor();
    await main.getByText(`${releases.b101} → ${releases.b102}`).first().waitFor();
    await main
      .getByText(/does not guarantee that the update succeeds/)
      .first()
      .waitFor();
    await shot('10-plan');
  });
  await step('Patch strategies', 'compared and saved; missing hours are named, not counted as zero', async () => {
    await open('/known-issues', 'Known issues');
    await main.getByRole('link', { name: /Export of a long report/ }).click();
    await main.getByRole('link', { name: 'Compare patch strategies' }).click();
    await button('New comparison').click();
    const long = main.getByRole('group', { name: 'long', exact: true });
    await choice(long, 'Can the fix be made here').selectOption({ label: 'Yes' });
    await choice(main, 'Long-support channel').selectOption({ label: 'long' });
    await button('Compare').click();
    await main.getByText('There is not enough data for a recommendation.').waitFor();
    await main.getByText('Some hours are not entered.').waitFor();
    await button('Save the comparison').click();
    await summary('Choose a strategy').waitFor();
    await shot('11-strategies');
  });
  await step('Decision', 'starts the campaign and names the release for B and C', async () => {
    await summary('Choose a strategy').click();
    await choice(main, 'Strategy').selectOption({ label: 'Only the newest channel' });
    await main.getByLabel('Reason', { exact: true }).fill('The fix is in the newest channel already');
    await main.getByLabel(/^Who will lead the campaign/).fill('Alice Admin');
    await button('Choose a strategy').click();
    await page.getByRole('heading', { level: 1, name: /KI-1/ }).waitFor();
    await tab('Installations');
    for (const id of [installations.B, installations.C]) await main.locator('tr', { hasText: id }).getByText('Install lab-app-b102').waitFor();
    await shot('12-campaign');
  });
};
