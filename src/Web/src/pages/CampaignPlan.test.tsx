// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Membership, Role } from '../api/identity';
import type { CompanyPlanner } from '../api/planner';
import { I18nProvider } from '../i18n/I18nProvider';
import { CampaignPlan, type PlannerClient } from './CampaignPlan';

afterEach(cleanup);
beforeEach(() => window.history.replaceState(null, '', '/campaigns/c1?tab=plan'));

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const view: CompanyPlanner = {
  campaigns: [
    {
      id: 'c1',
      title: 'Log4j in Desk',
      vulnerabilityIdentifier: 'CVE-1',
      subject: { kind: 'vulnerability', id: 'v1', identifier: 'CVE-1', title: null },
      productId: 'p',
      productName: 'Desk',
      dueAt: null,
      gaps: 1,
    },
  ],
  gaps: [
    {
      id: 'g1',
      campaignId: 'c1',
      installationId: 'i1',
      installationExternalId: 'north-prod',
      nodeExternalId: 'n1',
      reason: 'runtime_missing',
      resolution: 'measure_runtime',
      coverable: true,
      exclusionReasons: [],
    },
  ],
  checks: [
    {
      id: 'm:1',
      actionId: 'measure',
      actionName: 'Measure on the server',
      actionType: 'runtime_measurement',
      ownerRef: 'field-team',
      installationId: 'i1',
      installationExternalId: 'north-prod',
      campaignId: null,
      minutes: 45,
      waitHours: null,
      requiresCustomerContact: false,
      gapIds: ['g1'],
    },
  ],
  points: [
    { budgetMinutes: 0, minutes: 0, covered: 0, mode: 'optimal', checkIds: [] },
    { budgetMinutes: 45, minutes: 45, covered: 1, mode: 'optimal', checkIds: ['m:1'] },
  ],
  stepMinutes: 45,
  inputDigest: 'd1',
  moreCampaigns: 0,
  evaluatedAt: '2026-12-30T10:00:00Z',
};

const client = (over: Partial<PlannerClient> = {}): PlannerClient => ({
  getCompanyPlanner: vi.fn(() => Promise.resolve(view)),
  approveCompanyPlan: vi.fn(() => Promise.resolve({ planId: 'x', tasks: [{ id: 't', campaignId: 'c1' }], created: 1, reused: 0 })),
  listPlans: vi.fn(() => Promise.resolve({ items: [] })),
  getPlan: vi.fn(() => Promise.reject(new Error('unused'))),
  ...over,
});

const show = (roles: Role[], api = client(), onApproved = vi.fn()) => {
  render(
    <I18nProvider initialLocale="en">
      <CampaignPlan tenant={tenant(roles)} campaignId="c1" client={api} onApproved={onApproved} />
    </I18nProvider>,
  );
  return api;
};

describe('CampaignPlan', () => {
  it('is the planner of the organisation asked about this campaign, and approves only it', async () => {
    const approved = vi.fn();
    const api = show(['operator'], client(), approved);
    fireEvent.click(await screen.findByRole('button', { name: 'Approve and create tasks (1)' }));
    expect(api.getCompanyPlanner).toHaveBeenCalledWith('t1', { campaignId: 'c1', allowCustomerContact: true, allowOfflineReports: true }, expect.anything());
    await waitFor(() =>
      expect(api.approveCompanyPlan).toHaveBeenCalledWith('t1', {
        campaignId: 'c1',
        minutesBudget: 45,
        allowCustomerContact: true,
        allowOfflineReports: true,
        inputDigest: 'd1',
      }),
    );
    await waitFor(() => expect(approved).toHaveBeenCalled());
    expect(screen.getByRole('link', { name: 'See the plan for all campaigns' }).getAttribute('href')).toBe('/planner');
    expect(screen.queryByRole('heading', { name: 'What it gives each campaign' })).toBeNull();
    expect(screen.queryByRole('heading', { name: 'Earlier plans' })).toBeNull();
  });

  it('says when nothing is missing, and gives a viewer no approval', async () => {
    show(['viewer']);
    expect((await screen.findAllByRole('link', { name: 'north-prod' })).length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: /Approve/ })).toBeNull();
    cleanup();
    show(['viewer'], client({ getCompanyPlanner: () => Promise.resolve({ ...view, gaps: [], checks: [], points: [] }) }));
    expect(await screen.findByRole('heading', { name: 'Nothing is missing in this campaign' })).toBeTruthy();
    cleanup();
    // A closed campaign is not one without gaps.
    show(['viewer'], client({ getCompanyPlanner: () => Promise.resolve({ ...view, campaigns: [], gaps: [], checks: [], points: [] }) }));
    expect(await screen.findByRole('heading', { name: 'This campaign is closed' })).toBeTruthy();
  });
});
