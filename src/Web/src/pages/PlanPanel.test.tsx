// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { Plan } from '../api/planner';
import { I18nProvider } from '../i18n/I18nProvider';
import { PlanPanel, type PlanClient } from './PlanPanel';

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

function client(over: Partial<PlanClient> = {}): PlanClient {
  return {
    listPlans: vi.fn(() => Promise.resolve({ items: [ready()] })),
    getPlan: vi.fn(() => Promise.resolve(ready())),
    computePlan: vi.fn(() => Promise.resolve({ plan: ready({ id: 'p2', status: 'computing', result: null, snapshot: null }) })),
    approvePlan: vi.fn(() => Promise.resolve({ plan: ready({ approvedAt: '2026-12-02T12:05:00Z' }), tasks: [{ id: 't1' }], created: 1, reused: 0 })),
    ...over,
  };
}

const renderPanel = (roles: Role[], api = client()) =>
  render(
    <I18nProvider initialLocale="en">
      <PlanPanel tenant={tenant(roles)} client={api} campaignId="c1" canEdit={roles.some((r) => r !== 'viewer')} />
    </I18nProvider>,
  );

describe('PlanPanel', () => {
  it('explains the plan: coverage, mode, why each step and why each gap stays open, then approves once', async () => {
    const api = client();
    renderPanel(['operator'], api);

    expect(await screen.findByText('Optimal')).toBeTruthy();
    expect(screen.getByText('2 / 3')).toBeTruthy();
    expect(screen.getByText('Obtains (2): running version measured.')).toBeTruthy();
    expect(screen.getByText('Other actions that could cover them too: 1.')).toBeTruthy();
    expect(screen.getByText(/Does not fit into the budget together with better choices\. Offline reports are not allowed in this plan\./)).toBeTruthy();
    expect(screen.getByText(/budget 60 min · contact allowed · no offline reports/)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Approve and create tasks (1)' }));
    expect(await screen.findByText('Plan approved. Tasks created: 1, already open: 0.')).toBeTruthy();
    expect(api.approvePlan).toHaveBeenCalledWith('t1', 'p1');
  });

  it('computes without blocking: the plan shows as computing and appears when ready, heuristic said so', async () => {
    let reads = 0;
    const api = client({
      listPlans: vi.fn(() => Promise.resolve({ items: [] })),
      getPlan: vi.fn(() =>
        Promise.resolve(
          reads++ === 0
            ? ready({ id: 'p2', status: 'computing', result: null, snapshot: null })
            : ready({ id: 'p2', mode: 'heuristic', heuristicReason: 'too_many_candidates' }),
        ),
      ),
    });
    renderPanel(['operator'], api);
    expect(await screen.findByText('No plan yet for this campaign.')).toBeTruthy();

    fireEvent.change(screen.getByLabelText('Budget (minutes)'), { target: { value: '-3' } });
    fireEvent.click(screen.getByRole('button', { name: 'Compute plan' }));
    expect(screen.getByRole('alert').textContent).toContain('whole number of minutes');
    expect(api.computePlan).not.toHaveBeenCalled();

    fireEvent.change(screen.getByLabelText('Budget (minutes)'), { target: { value: '' } });
    fireEvent.click(screen.getByLabelText('Customer contact allowed'));
    fireEvent.click(screen.getByRole('button', { name: 'Compute plan' }));
    expect(api.computePlan).toHaveBeenCalledWith('t1', 'c1', { minutesBudget: undefined, allowCustomerContact: true, allowOfflineReports: false });
    expect(await screen.findByRole('status')).toBeTruthy();
    expect(await screen.findByText('Heuristic', {}, { timeout: 3000 })).toBeTruthy();
    expect(screen.getByText(/without proof that none is better/)).toBeTruthy();
  });

  it('starts the form from the settings of the plan it shows', async () => {
    renderPanel(['operator'], client());
    expect(await screen.findByDisplayValue('60')).toBeTruthy();
    expect(screen.getByRole<HTMLInputElement>('checkbox', { name: /Customer contact/i }).checked).toBe(true);
  });

  it('a stale plan cannot be approved and is computed again with the same settings', async () => {
    const api = client({ getPlan: vi.fn(() => Promise.resolve(ready({ stale: true }))) });
    renderPanel(['security-manager'], api);

    expect((await screen.findByRole('alert')).textContent).toContain('changed since this plan was computed');
    expect(screen.queryByRole('button', { name: /Approve/ })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Compute again with the same settings' }));
    expect(api.computePlan).toHaveBeenCalledWith('t1', 'c1', { minutesBudget: 60, allowCustomerContact: true, allowOfflineReports: false });
  });

  it('a refused approval says the plan is no longer current; a viewer only reads', async () => {
    const api = client({ approvePlan: vi.fn(() => Promise.reject(new ApiError(409, 'Conflicting data'))) });
    renderPanel(['operator'], api);
    fireEvent.click(await screen.findByRole('button', { name: 'Approve and create tasks (1)' }));
    expect((await screen.findByRole('alert')).textContent).toContain('no longer current');
    cleanup();

    renderPanel(['viewer']);
    const plan = await screen.findByText('Optimal');
    expect(plan).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Compute plan' })).toBeNull();
    expect(screen.queryByRole('button', { name: /Approve/ })).toBeNull();
    expect(within(document.body).queryByLabelText('Budget (minutes)')).toBeNull();
  });
});
