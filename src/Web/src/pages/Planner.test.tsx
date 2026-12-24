// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CampaignSummary } from '../api/campaigns';
import type { Membership, Role } from '../api/identity';
import type { Coverage } from '../api/planner';
import { I18nProvider } from '../i18n/I18nProvider';
import { Planner, type PlannerClient } from './Planner';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
});

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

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
    getCoverage: vi.fn(() => Promise.resolve(coverage)),
    listPlans: vi.fn(() => Promise.resolve({ items: [] })),
    getPlan: vi.fn(() => Promise.reject(new Error('unused'))),
    computePlan: vi.fn(() => Promise.reject(new Error('unused'))),
    approvePlan: vi.fn(() => Promise.reject(new Error('unused'))),
    listCampaigns: vi.fn(() => Promise.resolve({ items: [summary], sort: 'newest' as const, exploitSources: { kev: null, epss: null } })),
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
  it('shows coverage of the chosen campaign: candidates with cost, exclusions with reasons, uncovered gaps', async () => {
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
    expect(within(uncovered).getByRole('link', { name: 'Action catalogue' }).getAttribute('href')).toBe('/settings/actions');
  });
});
