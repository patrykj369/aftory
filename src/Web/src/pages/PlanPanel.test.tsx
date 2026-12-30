// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Membership, Role } from '../api/identity';
import type { Plan } from '../api/planner';
import { I18nProvider } from '../i18n/I18nProvider';
import { PlanHistory, type PlanClient } from './PlanPanel';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const ready = (over: Partial<Plan> = {}): Plan => ({
  id: 'p1',
  campaignId: 'c1',
  status: 'ready',
  minutesBudget: 60,
  allowCustomerContact: true,
  allowOfflineReports: false,
  algorithm: 'plan-solver-v1',
  mode: 'optimal',
  heuristicReason: null,
  expectedMinutes: 30,
  coveredGaps: 2,
  totalGaps: 3,
  elapsedMs: 4,
  failure: null,
  stale: false,
  createdAt: '2026-12-02T12:00:00Z',
  computedAt: '2026-12-02T12:00:01Z',
  approvedAt: null,
  snapshot: {
    gaps: [
      {
        id: 'g1',
        installationId: 'i1',
        installationExternalId: 'north-prod',
        nodeExternalId: 'n1',
        reason: 'runtime_observation_missing',
        resolution: 'measure_runtime',
      },
      {
        id: 'g2',
        installationId: 'i2',
        installationExternalId: 'south-prod',
        nodeExternalId: 'n1',
        reason: 'runtime_observation_missing',
        resolution: 'measure_runtime',
      },
      {
        id: 'g3',
        installationId: 'i2',
        installationExternalId: 'south-prod',
        nodeExternalId: null,
        reason: 'topology_unconfirmed',
        resolution: 'confirm_topology',
      },
    ],
    candidates: [],
  },
  result: {
    steps: [
      {
        order: 1,
        candidateId: 'a1',
        actionId: 'a1',
        actionName: 'Monitoring export',
        installationId: null,
        minutes: 30,
        waitHours: null,
        newGapIds: ['g1', 'g2'],
        alternativeCandidateIds: ['a2/i1'],
      },
    ],
    uncovered: [{ gapId: 'g3', reason: 'over_budget', exclusionReasons: ['offline_report_not_allowed'] }],
  },
  ...over,
});

const show = (plans: Plan[]) => {
  const api: PlanClient = {
    listPlans: vi.fn(() => Promise.resolve({ items: plans })),
    getPlan: vi.fn((_t: string, id: string) => Promise.resolve(plans.find((p) => p.id === id) as Plan)),
  };
  render(
    <I18nProvider initialLocale="en">
      <PlanHistory tenant={tenant(['operator'])} client={api} campaignId="c1" />
    </I18nProvider>,
  );
  return api;
};

describe('PlanHistory', () => {
  it('keeps an earlier plan readable: coverage, mode, why each step and why each gap stayed open, without anything to press', async () => {
    show([ready({ approvedAt: '2026-12-02T12:05:00Z' })]);
    expect(await screen.findByText('Optimal')).toBeTruthy();
    expect(screen.getByText('2 / 3')).toBeTruthy();
    expect(screen.getByText('Obtains (2): running version measured.')).toBeTruthy();
    expect(screen.getByText('Other actions that could cover them too: 1.')).toBeTruthy();
    expect(screen.getByText(/Does not fit into the budget together with better choices\. Offline reports are not allowed in this plan\./)).toBeTruthy();
    expect(screen.getByText(/budget 60 min · contact allowed · no offline reports/)).toBeTruthy();
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('lets a person choose among several and shows nothing when there are none', async () => {
    const api = show([ready(), ready({ id: 'p0', mode: 'heuristic', heuristicReason: 'too_many_candidates' })]);
    fireEvent.change(await screen.findByRole('combobox', { name: 'Plan' }), { target: { value: 'p0' } });
    expect(await screen.findByText('Heuristic')).toBeTruthy();
    expect(api.getPlan).toHaveBeenLastCalledWith('t1', 'p0', expect.anything());
    cleanup();
    const none = show([]);
    await waitFor(() => expect(none.listPlans).toHaveBeenCalled());
    expect(screen.queryByRole('heading')).toBeNull();
  });
});
