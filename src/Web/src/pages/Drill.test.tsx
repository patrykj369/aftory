// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { Drill as Result } from '../api/planner';
import { I18nProvider } from '../i18n/I18nProvider';
import { Drill, type DrillClient } from './Drill';

const tenant = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] } as unknown as Membership;
const site = (id: string, customerName: string, state: string) => ({
  id,
  externalId: `${id}-prod`,
  customerId: customerName,
  customerName,
  productName: 'Desk',
  state,
  reason: 'x',
});
const result: Result = {
  releases: [
    {
      id: 'r1',
      externalId: 'desk-1',
      versionLabel: '1.0',
      productId: 'p',
      productName: 'Desk',
      componentVersions: ['12.0.3'],
      verdict: 'hit',
      installations: 1,
    },
    { id: 'r2', externalId: 'desk-2', versionLabel: '2.0', productId: 'p', productName: 'Desk', componentVersions: [], verdict: 'no_sbom', installations: 0 },
  ],
  installations: [site('north', 'Hospital North', 'affected'), site('south', 'Hospital South', 'unknown'), site('east', 'Hospital East', 'not_affected')],
  totals: { affected: 1, unknown: 1, not_affected: 1 },
  affectedCustomers: 1,
  gaps: [],
  checks: [],
  points: [],
  stepMinutes: 5,
  truncated: false,
  elapsedMs: 84,
  evaluatedAt: '2026-12-25T10:00:00Z',
};
const client = (run: DrillClient['runDrill'] = () => Promise.resolve(result)) => ({
  listDrillComponents: vi.fn<DrillClient['listDrillComponents']>(() =>
    Promise.resolve({ items: [{ ecosystem: 'NuGet', name: 'Newtonsoft.Json', versions: ['12.0.3'], releases: 1, products: 1, ranges: true }] }),
  ),
  runDrill: vi.fn(run),
});
const show = (c: DrillClient) =>
  render(
    <I18nProvider>
      <Drill tenant={tenant} client={c} />
    </I18nProvider>,
  );

beforeEach(() => {
  localStorage.setItem('aftory.lang', 'en');
  window.history.replaceState(null, '', '/drill');
});
afterEach(cleanup);

it('runs nothing before a component is chosen, then says whom the supposed vulnerability would touch and that it is a drill', async () => {
  const c = client();
  show(c);
  fireEvent.click(await screen.findByRole('button', { name: /Newtonsoft.Json/ }));
  expect(c.runDrill).not.toHaveBeenCalled();
  fireEvent.change(screen.getByLabelText('Fixed in version'), { target: { value: '13.0.1' } });
  fireEvent.click(screen.getByRole('button', { name: 'Run the drill for Newtonsoft.Json' }));

  await screen.findByRole('heading', { name: 'Newtonsoft.Json: affected installations 1, customers 1' });
  expect(c.runDrill.mock.calls[0]?.[1]).toMatchObject({ ecosystem: 'NuGet', name: 'Newtonsoft.Json', fixedIn: '13.0.1' });
  expect(window.location.search).toContain('fixedIn=13.0.1');
  expect(screen.getByText('Drill. This vulnerability is made up.')).toBeTruthy();
  expect(screen.getByText('84 ms')).toBeTruthy();
  const sites = within(screen.getByRole('list', { name: 'Installations' })).getAllByRole('link');
  expect(sites.map((l) => l.textContent)).toEqual([
    expect.stringMatching(/North.*Affected/),
    expect.stringMatching(/South.*Unknown/),
    expect.stringMatching(/East.*Not affected/),
  ]);
  expect(screen.getByText('No SBOM, unknown')).toBeTruthy();
});

it('names the field with a version that cannot be compared', async () => {
  window.history.replaceState(null, '', '/drill?ecosystem=NuGet&name=Newtonsoft.Json&fixedIn=x');
  show(client(() => Promise.reject(new ApiError(400, 'Invalid', { fixedIn: ['Not a version.'] }))));
  await waitFor(() => expect(screen.getByLabelText(/Fixed in version/).closest('label')?.textContent).toContain('Not a version that can be compared'));
});

it('does not call it safe when only unknown installations are left', async () => {
  window.history.replaceState(null, '', '/drill?ecosystem=NuGet&name=Newtonsoft.Json');
  show(client(() => Promise.resolve({ ...result, installations: result.installations.slice(1), affectedCustomers: 0 })));
  await screen.findByRole('heading', { name: 'Newtonsoft.Json: nobody can say yet whether any customer is affected' });
});
