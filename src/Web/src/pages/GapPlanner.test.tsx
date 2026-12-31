// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { CompanyPlanner } from '../api/planner';
import { I18nProvider } from '../i18n/I18nProvider';
import { duration } from '../components/PlanBoard';
import { GapPlanner, type CompanyClient } from './GapPlanner';

const tenant = (role: Membership['roles'][number]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] }) as Membership;
const gap = (id: string, campaignId: string, installation: string, coverable = true, exclusionReasons: string[] = []) => ({
  id,
  campaignId,
  installationId: installation,
  installationExternalId: `${installation}-prod`,
  nodeExternalId: 'n1',
  reason: 'runtime_missing',
  resolution: 'measure_runtime' as const,
  coverable,
  exclusionReasons,
});
const check = (id: string, installation: string, minutes: number, gapIds: string[]) => ({
  id,
  actionId: 'measure',
  actionName: 'Measure on the server',
  actionType: 'runtime_measurement' as const,
  ownerRef: 'field-team',
  installationId: installation,
  installationExternalId: `${installation}-prod`,
  campaignId: null,
  minutes,
  waitHours: null,
  requiresCustomerContact: false,
  gapIds,
});
// North answers both campaigns with one visit; south waits for a customer nobody may call.
const view: CompanyPlanner = {
  campaigns: [
    {
      id: 'c1',
      title: 'Log4j in Desk',
      vulnerabilityIdentifier: 'CVE-2021-44228',
      subject: { kind: 'vulnerability', id: 'v1', identifier: 'CVE-2021-44228', title: null },
      productId: 'p',
      productName: 'Desk',
      dueAt: '2027-01-10T00:00:00Z',
      gaps: 2,
    },
    {
      id: 'c2',
      title: 'Json in Desk',
      vulnerabilityIdentifier: 'CVE-2024-21907',
      subject: { kind: 'vulnerability', id: 'v1', identifier: 'CVE-2024-21907', title: null },
      productId: 'p',
      productName: 'Desk',
      dueAt: null,
      gaps: 2,
    },
  ],
  gaps: [gap('g1', 'c1', 'north'), gap('g2', 'c2', 'north'), gap('g3', 'c1', 'east'), gap('g4', 'c2', 'south', false, ['customer_contact_not_allowed'])],
  checks: [check('m:north', 'north', 45, ['g1', 'g2']), check('m:east', 'east', 45, ['g3'])],
  points: [
    { budgetMinutes: 0, minutes: 0, covered: 0, mode: 'optimal', checkIds: [] },
    { budgetMinutes: 45, minutes: 45, covered: 2, mode: 'optimal', checkIds: ['m:north'] },
    { budgetMinutes: 90, minutes: 90, covered: 3, mode: 'optimal', checkIds: ['m:north', 'm:east'] },
  ],
  stepMinutes: 45,
  inputDigest: 'd1',
  moreCampaigns: 0,
  evaluatedAt: '2026-12-25T18:00:00Z',
};

const show = (client: CompanyClient, role: Membership['roles'][number] = 'operator') =>
  render(
    <I18nProvider initialLocale="en">
      <GapPlanner tenant={tenant(role)} client={client} />
    </I18nProvider>,
  );
const client = (over: Partial<CompanyClient> = {}): CompanyClient => ({
  getCompanyPlanner: vi.fn(() => Promise.resolve(view)),
  approveCompanyPlan: vi.fn(() => Promise.resolve({ planId: 'x', tasks: [{ id: 't', campaignId: 'c1' }], created: 1, reused: 0 })),
  ...over,
});

beforeEach(() => window.history.replaceState(null, '', '/planner'));
afterEach(cleanup);

it('writes time the way people say it', () => {
  expect([0, 45, 60, 135].map(duration)).toEqual(['0 min', '45 min', '1 h', '2 h 15 min']);
});

it('shows what the chosen time buys, what the next step adds and which vulnerabilities one check answers', async () => {
  show(client());
  const slider = await screen.findByRole('slider', { name: 'Time the team has' });
  expect(slider.getAttribute('aria-valuetext')).toBe('1 h 30 min. Gaps it can close: 3 / 4');
  expect(screen.getByText(/everything that can be closed/)).toBeTruthy();

  fireEvent.change(slider, { target: { value: '45' } });
  expect(screen.getByText('45 min more closes 1 more.')).toBeTruthy();
  const steps = screen.getByRole('region', { name: /Checks, those/ });
  expect(within(steps).getAllByRole('row')).toHaveLength(2);
  expect(within(steps).getByText('CVE-2021-44228, CVE-2024-21907')).toBeTruthy();
  // Every gap outside the plan stays on the page with its reason.
  const left = screen.getByRole('region', { name: 'What the plan does not obtain' });
  expect(left.textContent).toContain('1 · Does not fit in this time.');
  expect(left.textContent).toContain('1 · Customer contact is not allowed in this plan.');
  await waitFor(() => expect(window.location.search).toBe('?minutes=45'));
});

it('approves the plan on the screen and leads to the tasks', async () => {
  const api = client();
  show(api);
  fireEvent.click(await screen.findByRole('button', { name: 'Approve and create tasks (2)' }));
  expect((await screen.findByText(/Tasks created: 1/)).querySelector('a')?.getAttribute('href')).toBe('/campaigns/c1?tab=tasks');
  expect(api.approveCompanyPlan).toHaveBeenCalledWith('t1', { minutesBudget: 90, allowCustomerContact: true, allowOfflineReports: true, inputDigest: 'd1' });
});

it('reads the plan again when something changed since it was opened', async () => {
  const api = client({ approveCompanyPlan: vi.fn(() => Promise.reject(new ApiError(409, 'conflict'))) });
  show(api);
  fireEvent.click(await screen.findByRole('button', { name: /Approve/ }));
  expect((await screen.findByRole('alert')).textContent).toContain('nothing was created');
  await waitFor(() => expect(api.getCompanyPlanner).toHaveBeenCalledTimes(2));
});

it('asks the server again with other settings and lets a viewer only look', async () => {
  const api = client();
  show(api, 'viewer');
  fireEvent.click(await screen.findByRole('checkbox', { name: 'Customer contact allowed' }));
  await waitFor(() =>
    expect(api.getCompanyPlanner).toHaveBeenLastCalledWith('t1', { allowCustomerContact: false, allowOfflineReports: true }, expect.anything()),
  );
  expect(window.location.search).toBe('?contact=no');
  expect(screen.queryByRole('button', { name: /Approve/ })).toBeNull();
});

it.each([
  [{ ...view, campaigns: [], gaps: [], checks: [], points: view.points.slice(0, 1) }, 'No open campaign'],
  [{ ...view, gaps: [], checks: [], points: view.points.slice(0, 1) }, /No gaps/],
])('says it in words when there is nothing to plan', async (empty, heading) => {
  show(client({ getCompanyPlanner: () => Promise.resolve(empty) }));
  expect(await screen.findByRole('heading', { name: heading })).toBeTruthy();
});
