// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CampaignSummary } from '../api/campaigns';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { CatalogAction, Coverage } from '../api/planner';
import { I18nProvider } from '../i18n/I18nProvider';
import { Planner, type PlannerClient } from './Planner';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
});

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const action = (over: Partial<CatalogAction> = {}): CatalogAction => ({
  id: 'a1',
  name: 'Monitoring export',
  type: 'monitoring_read',
  ownerRef: 'ops',
  resolutions: ['measure_runtime'],
  costMode: 'once',
  expectedMinutes: 30,
  waitHours: null,
  requiresCustomerContact: false,
  offlineReport: false,
  sourceId: null,
  productId: null,
  customerId: null,
  environment: null,
  active: true,
  revision: 2,
  createdAt: '',
  updatedAt: '',
  ...over,
});

const report = action({
  id: 'a2',
  name: 'Customer report',
  type: 'customer_report',
  costMode: 'per_installation',
  expectedMinutes: 60,
  requiresCustomerContact: true,
});

const coverage: Coverage = {
  campaignId: 'c1',
  vulnerabilityId: 'GHSA-1',
  totals: { gaps: 4, coverable: 3, uncovered: 1 },
  gaps: [
    {
      id: 'g1',
      installationId: 'i1',
      installationExternalId: 'north-prod',
      nodeId: 'n1',
      nodeExternalId: 'n1',
      reason: 'runtime_observation_missing',
      resolution: 'measure_runtime',
      coveredBy: ['a1', 'a2/i1'],
    },
    {
      id: 'g4',
      installationId: 'i2',
      installationExternalId: 'south-prod',
      nodeId: null,
      nodeExternalId: null,
      reason: 'topology_unconfirmed',
      resolution: 'confirm_topology',
      coveredBy: [],
    },
  ],
  candidates: [
    {
      id: 'a1',
      action: { id: 'a1', name: 'Monitoring export', type: 'monitoring_read', revision: 2, requiresCustomerContact: false, offlineReport: false },
      installationId: null,
      installationExternalId: null,
      minutes: 30,
      gapIds: ['g1', 'g2'],
    },
    {
      id: 'a2/i1',
      action: { id: 'a2', name: 'Customer report', type: 'customer_report', revision: 1, requiresCustomerContact: true, offlineReport: true },
      installationId: 'i1',
      installationExternalId: 'north-prod',
      minutes: 60,
      gapIds: ['g1', 'g3'],
    },
  ],
  exclusions: [
    {
      action: { id: 'a2', name: 'Customer report', type: 'customer_report', revision: 1, requiresCustomerContact: true, offlineReport: true },
      installationId: 'i2',
      installationExternalId: 'south-prod',
      reason: 'customer_contact_forbidden',
      gapIds: ['g2', 'g4'],
    },
  ],
  uncoveredGapIds: ['g4'],
  policyRevision: 1,
  evaluatedAt: '2026-12-02T12:00:00Z',
};

const summary = { campaign: { id: 'c1', title: 'GHSA-1 in Lab App' }, included: 2, excluded: 0, openTasks: 0 } as CampaignSummary;

function client(over: Partial<PlannerClient> = {}): PlannerClient {
  return {
    listActions: vi.fn(() => Promise.resolve({ items: [action(), report] })),
    createAction: vi.fn(() => Promise.resolve(action({ id: 'a3' }))),
    updateAction: vi.fn(() => Promise.resolve(action({ expectedMinutes: 45, revision: 3 }))),
    listConstraints: vi.fn(() =>
      Promise.resolve({
        items: [
          {
            id: 'k1',
            kind: 'no_customer_contact' as const,
            customerId: 'cs',
            installationId: null,
            actionId: null,
            reason: 'Service desk only',
            validUntil: null,
            inForce: true,
            createdAt: '',
            removedAt: null,
            removalReason: null,
          },
        ],
      }),
    ),
    createConstraint: vi.fn(() => Promise.reject(new Error('unused'))),
    removeConstraint: vi.fn(() => Promise.reject(new Error('unused'))),
    getCoverage: vi.fn(() => Promise.resolve(coverage)),
    listPlans: vi.fn(() => Promise.resolve({ items: [] })),
    getPlan: vi.fn(() => Promise.reject(new Error('unused'))),
    computePlan: vi.fn(() => Promise.reject(new Error('unused'))),
    approvePlan: vi.fn(() => Promise.reject(new Error('unused'))),
    listCampaigns: vi.fn(() => Promise.resolve({ items: [summary], sort: 'newest' as const, exploitSources: { kev: null, epss: null } })),
    listCustomers: vi.fn(() =>
      Promise.resolve({ items: [{ id: 'cs', name: 'Hospital South' }], page: { total: 1, nextCursor: null } }),
    ) as unknown as PlannerClient['listCustomers'],
    ...over,
  };
}

const renderPage = (roles: Role[], api = client()) => {
  render(
    <I18nProvider initialLocale="en">
      <Planner tenant={tenant(roles)} client={api} />
    </I18nProvider>,
  );
  return api;
};

describe('Planner', () => {
  it('shows coverage of the chosen campaign: candidates with cost, exclusions with reasons, uncovered missing', async () => {
    window.history.replaceState(null, '', '/planner?campaignId=c1');
    renderPage(['viewer']);

    expect(await screen.findByText('Missing data: 4. With an available action: 3, without one: 1.')).toBeTruthy();
    const candidates = screen.getByRole('heading', { name: 'Available actions' }).parentElement as HTMLElement;
    const bulk = within(candidates).getByText('All matching installations').closest('tr') as HTMLElement;
    expect(within(bulk).getByText('30 min')).toBeTruthy();
    const excluded = screen.getByRole('heading', { name: 'Excluded' }).parentElement as HTMLElement;
    expect(within(excluded).getByText(/The customer must not be contacted\./)).toBeTruthy();
    const uncovered = screen.getByRole('heading', { name: 'Missing data without an available action' }).parentElement as HTMLElement;
    expect(within(uncovered).getByRole('link', { name: 'south-prod' })).toBeTruthy();
    expect(await screen.findByText('Hospital South')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Save' })).toBeNull();
  });

  it('saves a cost change at the shown revision and rejects a negative cost', async () => {
    const api = renderPage(['operator']);
    const item = (await screen.findByText('Monitoring export')).closest('li') as HTMLElement;
    const input = within(item).getByLabelText(/Cost/);

    fireEvent.change(input, { target: { value: '-5' } });
    expect((within(item).getByRole('button', { name: 'Save' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(input, { target: { value: '45' } });
    fireEvent.click(within(item).getByRole('button', { name: 'Save' }));

    await vi.waitFor(() => expect(api.updateAction).toHaveBeenCalledWith('t1', 'a1', 2, { expectedMinutes: 45 }));
    await vi.waitFor(() => expect(api.listActions).toHaveBeenCalledTimes(2));
  });

  it('reloads when the action changed meanwhile', async () => {
    renderPage(['operator'], client({ updateAction: vi.fn(() => Promise.reject(new ApiError(409, 'stale'))) }));
    const item = (await screen.findByText('Monitoring export')).closest('li') as HTMLElement;
    fireEvent.click(within(item).getByRole('button', { name: 'Deactivate' }));

    expect((await screen.findByRole('alert')).textContent).toBe('Someone changed this action meanwhile. The list is refreshed; try again.');
  });

  it('suggests what a new action resolves from its type', async () => {
    const api = renderPage(['security-manager']);
    const form = await screen.findByRole('form', { name: 'Add action' });
    fireEvent.change(within(form).getByLabelText('Name'), { target: { value: 'Site visit report' } });
    fireEvent.change(within(form).getByLabelText('Type'), { target: { value: 'customer_report' } });
    fireEvent.change(within(form).getByLabelText('Owner'), { target: { value: 'field-team' } });
    fireEvent.change(within(form).getByLabelText('Minutes of work'), { target: { value: '90' } });
    expect((within(form).getByLabelText('Needs customer contact') as HTMLInputElement).checked).toBe(true);
    fireEvent.click(within(form).getByRole('button', { name: 'Add' }));

    await vi.waitFor(() =>
      expect(api.createAction).toHaveBeenCalledWith('t1', {
        name: 'Site visit report',
        type: 'customer_report',
        ownerRef: 'field-team',
        resolutions: ['measure_runtime', 'confirm_topology'],
        costMode: 'per_installation',
        expectedMinutes: 90,
        requiresCustomerContact: true,
      }),
    );
  });
});
