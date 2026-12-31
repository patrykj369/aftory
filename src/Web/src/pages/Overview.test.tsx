// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AlertPriority, SecurityAlert } from '../api/alerts';
import type { Fleet } from '../api/fleet';
import type { Overview as OverviewData } from '../api/reports';
import { I18nProvider } from '../i18n/I18nProvider';
import { Overview } from './Overview';

afterEach(cleanup);

const renderOverview = (loadInfo: Parameters<typeof Overview>[0]['loadInfo'], locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <Overview loadInfo={loadInfo} />
    </I18nProvider>,
  );

const alert = (vulnerabilityId: string, priority: AlertPriority) =>
  ({
    id: vulnerabilityId,
    vulnerabilityId,
    priority,
    kev: false,
    productName: 'Lab App',
    revisedAt: '2026-12-01T10:00:00Z',
    deadlines: [] as SecurityAlert['deadlines'],
    state: 'new',
    ownerId: null,
    customers: { affected: 1, undecided: 0, total: 2 },
  }) as SecurityAlert;

describe('Overview', () => {
  it('says nothing about the connection while it works', async () => {
    const load = vi.fn(() => Promise.resolve({ product: 'Aftory', version: '0.1.0', apiVersion: 'v1' }));
    renderOverview(load);
    await vi.waitFor(() => expect(load).toHaveBeenCalled());
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('shows unavailable as text with a retry that calls the API again', async () => {
    const load = vi.fn(() => Promise.reject(new Error('down')));
    renderOverview(load);

    expect((await screen.findByRole('alert')).textContent).toContain('Unavailable');
    fireEvent.click(screen.getByRole('button', { name: 'Check again' }));
    expect((await screen.findByRole('alert')).textContent).toContain('Unavailable');
    expect(load).toHaveBeenCalledTimes(2);
  });

  it('says that an empty view is not the same as no impact', () => {
    renderOverview(() => new Promise(() => undefined));
    expect(screen.getByText(/does not mean that nothing is affected/)).toBeTruthy();
  });

  it('renders in Polish', async () => {
    renderOverview(() => Promise.resolve({ product: 'Aftory', version: '0.1.0', apiVersion: 'v1' }), 'pl');
    expect(await screen.findByRole('heading', { level: 1, name: 'Przegląd' })).toBeTruthy();
  });

  it('lists what waits for somebody, most urgent first, then the campaigns', async () => {
    const data: OverviewData = {
      campaigns: [
        {
          id: 'c1',
          title: 'Log4Shell in Lab App',
          status: 'verified_closed',
          productName: 'Lab App',
          vulnerabilityId: 'CVE-2021-44228',
          subject: { kind: 'vulnerability', id: 'v1', identifier: 'CVE-2021-44228', title: null },
          installations: 3,
          totals: { affected: 1, fixed: 1, partial: 1 },
          blocking: 2,
          newInstallations: 1,
          reviewRequired: true,
          openTasks: 0,
          dueAt: null,
          nextExpiry: '2026-12-05T10:00:00Z',
        },
      ],
      truncated: false,
      closedCampaigns: 4,
      totals: { affected: 1, fixed: 1, partial: 1 },
      issueReviews: [],
      issuesWaiting: [{ issueId: 'k1', issueNumber: 'KI-7', title: 'Export stops halfway', productName: 'Lab App', what: 'issue' }],
      expiring: [
        {
          campaignId: 'c1',
          vulnerabilityId: 'CVE-2021-44228',
          subject: { kind: 'vulnerability', id: 'v1', identifier: 'CVE-2021-44228', title: null },
          installationId: 'i1',
          installationExternalId: 'north-prod',
          customerName: 'North',
          state: 'fixed',
          validUntil: '2026-12-05T10:00:00Z',
        },
      ],
      sources: [{ id: 's1', name: 'Monitoring', status: 'active', issue: 'silent', lastSeenAt: '2026-12-01T10:00:00Z' }],
      jobs: { failing: 1, deadLettered: 0 },
      evaluatedAt: '2026-12-03T10:00:00Z',
    };
    render(
      <I18nProvider initialLocale="en">
        <Overview
          tenant={{ tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] }}
          loadInfo={() => new Promise(() => undefined)}
          loadOverview={() => Promise.resolve(data)}
          loadFleet={() => new Promise(() => undefined)}
          loadAlerts={() => Promise.resolve({ items: [alert('CVE-2026-1', 'high'), alert('CVE-2026-2', 'immediate')], total: 2 })}
        />
      </I18nProvider>,
    );
    expect(await screen.findByRole('link', { name: 'Log4Shell in Lab App' })).toBeTruthy();
    const todo = screen.getByRole('region', { name: 'To do' });
    await within(todo).findByText('2 new security alerts');
    expect([...todo.querySelectorAll('.todo__title')].map((x) => x.textContent)).toEqual([
      '2 new security alerts',
      'Log4Shell in Lab App: needs another look',
      '1 installation still affected',
      'KI-7 waits for approval',
      '1 installation to verify',
      '1 new installation outside the campaign',
      '1 confirmation expires within 7 days',
      'Monitoring: no data for over 24 h',
      'Failing jobs',
    ]);
    expect(within(todo).getByText(/^Most urgent: CVE-2026-2 in Lab App\./)).toBeTruthy();
    expect(within(todo).getByRole('link', { name: 'Get the data' }).getAttribute('href')).toBe('/campaigns/c1?tab=plan');
    expect(within(todo).getByRole('link', { name: 'Open the issue' }).getAttribute('href')).toBe('/known-issues/k1?tab=description');
    expect(within(todo).getByRole('link', { name: 'north-prod' })).toBeTruthy();
    expect(within(todo).getByText('1 jobs are retrying and 0 have run out of attempts.')).toBeTruthy();
    const row = screen.getByRole('link', { name: 'Log4Shell in Lab App' }).closest('tr') as HTMLElement;
    expect(within(row).getAllByText('1 of 3')).toHaveLength(3);
    expect(screen.getByText('Closed campaigns with no change: 4.')).toBeTruthy();
    // A viewer sees the source but not a link into the integration settings.
    expect(within(todo).queryByRole('link', { name: 'Check integration' })).toBeNull();
    expect(screen.queryByText(/does not mean that nothing is affected/)).toBeNull();
  });

  it('puts every overdue alert first, also one somebody took, and an alert that concerns nobody last', async () => {
    const quiet = {
      campaigns: [],
      sources: [],
      issueReviews: [],
      issuesWaiting: [],
      expiring: [],
      totals: {},
      closedCampaigns: 1,
      truncated: false,
      jobs: { failing: 0, deadLettered: 0 },
      evaluatedAt: '2026-12-24T10:00:00Z',
    } as unknown as OverviewData;
    const missed = [{ step: 'assess', dueAt: '2026-12-20T10:00:00Z', state: 'missed' }] as SecurityAlert['deadlines'];
    const loadAlerts = vi.fn(() =>
      Promise.resolve({
        items: [
          { ...alert('CVE-2026-1', 'immediate'), customers: { affected: 0, undecided: 0, total: 2 } },
          alert('CVE-2026-2', 'normal'),
          { ...alert('CVE-2026-3', 'high'), state: 'acknowledged' as const, ownerId: 'u1', deadlines: missed },
        ],
        total: 3,
      }),
    );
    const fleet = {
      installations: 5,
      supportState: {},
      updateState: {},
      vulnerabilities: {
        installations: { affected: 3, undecided: 1, to_assess: 0, none: 1 },
        customers: { affected: 2, undecided: 1, to_assess: 0, none: 1 },
        considered: 7,
        more: 0,
      },
    } as unknown as Fleet;
    render(
      <I18nProvider initialLocale="en">
        <Overview
          tenant={{ tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] }}
          loadInfo={() => new Promise(() => undefined)}
          loadOverview={() => Promise.resolve(quiet)}
          loadFleet={() => Promise.resolve(fleet)}
          loadAlerts={loadAlerts}
        />
      </I18nProvider>,
    );
    const todo = await screen.findByRole('region', { name: 'To do' });
    await within(todo).findByText('1 alert overdue');
    expect([...todo.querySelectorAll('.todo__title')].map((x) => x.textContent)).toEqual(['1 alert overdue', '2 new security alerts']);
    expect(within(todo).getByText(/^Most urgent: CVE-2026-2 in/)).toBeTruthy();
    expect(within(todo).getAllByRole('link', { name: 'Open alerts' })[0]?.getAttribute('href')).toBe('/security-alerts?due=missed');
    expect(loadAlerts).toHaveBeenCalledWith('t1', ['new', 'acknowledged'], expect.anything());
    const customers = await screen.findByRole('region', { name: 'Customers and vulnerabilities' });
    expect(within(customers).getByRole('link', { name: '2' }).getAttribute('href')).toBe('/installations?vulnerability=affected');
  });

  it('shows an administrator of a new organisation what is still open, and no empty view over existing data', async () => {
    const quiet = {
      campaigns: [],
      sources: [],
      issueReviews: [],
      issuesWaiting: [],
      expiring: [],
      totals: {},
      closedCampaigns: 0,
      truncated: false,
      jobs: { failing: 0, deadLettered: 0 },
      evaluatedAt: '2026-12-24T10:00:00Z',
    } as unknown as OverviewData;
    const fleet = {
      installations: 4,
      nodesFresh: 0,
      freshness: { fresh: 0, stale: 0, conflict: 0, unverified: 0, missing: 4 },
      consistency: { consistent: 0, rollout: 0, divergent: 0, incomplete: 4 },
      supportState: { supported: 0, eol: 0, unknown: 4 },
      updateState: { current: 0, allowed: 0, excepted: 0, update_due: 0, overdue: 0, unknown: 4 },
    } as unknown as Fleet;
    const show = (roles: ('administrator' | 'viewer')[], releaseCount: number) =>
      render(
        <I18nProvider initialLocale="en">
          <Overview
            tenant={{ tenantId: 't1', slug: 'acme', name: 'Acme', roles }}
            loadInfo={() => new Promise(() => undefined)}
            loadOverview={() => Promise.resolve(quiet)}
            loadFleet={() => Promise.resolve(fleet)}
            firstSteps={{
              listMembers: () => Promise.resolve([{ status: 'active', roles: ['administrator'] }] as never),
              listProducts: () => Promise.resolve({ items: [{ releaseCount }] } as never),
              listSources: () => Promise.resolve([{ status: 'pending' }] as never),
            }}
          />
        </I18nProvider>,
      );
    show(['administrator'], 0);
    expect(await screen.findByRole('heading', { name: 'First steps' })).toBeTruthy();
    expect(screen.getByText(/^4 of 6 still open/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Choose who approves' }).getAttribute('href')).toBe('/administration/members');
    expect(screen.getAllByText('Done')).toHaveLength(2);
    expect(screen.queryByText('No data yet')).toBeNull();

    cleanup();
    show(['viewer'], 0);
    expect(await screen.findByRole('heading', { name: 'Versions at customers' })).toBeTruthy();
    expect(screen.queryByRole('heading', { name: 'First steps' })).toBeNull();
    expect(screen.queryByText('No data yet')).toBeNull();
  });

  it('shows the fleet apart from vulnerabilities, each count linking to its filter', async () => {
    const fleet = {
      installations: 5,
      freshness: { fresh: 1, stale: 3, conflict: 0, unverified: 0, missing: 1 },
      consistency: { consistent: 1, rollout: 0, divergent: 2, incomplete: 2 },
      supportState: { supported: 3, eol: 1, unknown: 1 },
      updateState: { current: 2, allowed: 0, excepted: 0, update_due: 0, overdue: 3, unknown: 0 },
    } as unknown as Fleet;
    render(
      <I18nProvider initialLocale="en">
        <Overview
          tenant={{ tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] }}
          loadInfo={() => new Promise(() => undefined)}
          loadOverview={() => new Promise(() => undefined)}
          loadFleet={() => Promise.resolve(fleet)}
        />
      </I18nProvider>,
    );
    expect(await screen.findByRole('heading', { name: 'Versions at customers' })).toBeTruthy();
    expect(screen.getByRole('link', { name: '3' }).getAttribute('href')).toBe('/installations?update=overdue');
    expect(screen.getByRole('link', { name: '2' }).getAttribute('href')).toBe('/installations?update=current');
    expect(screen.getByRole('link', { name: '0' }).getAttribute('href')).toBe('/installations?update=unknown');
  });

  it('says that alerts are missing from the list instead of calling it empty', async () => {
    const quiet = {
      campaigns: [],
      sources: [],
      issueReviews: [],
      issuesWaiting: [],
      expiring: [],
      totals: {},
      closedCampaigns: 2,
      truncated: false,
      jobs: { failing: 0, deadLettered: 0 },
      evaluatedAt: '2026-12-24T10:00:00Z',
    } as unknown as OverviewData;
    const show = (loadAlerts: Parameters<typeof Overview>[0]['loadAlerts']) =>
      render(
        <I18nProvider initialLocale="en">
          <Overview
            tenant={{ tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] }}
            loadInfo={() => new Promise(() => undefined)}
            loadOverview={() => Promise.resolve(quiet)}
            loadFleet={() => new Promise(() => undefined)}
            loadAlerts={loadAlerts}
          />
        </I18nProvider>,
      );
    show(() => Promise.reject(new Error('down')));
    expect(await screen.findByText(/Security alerts could not be loaded/)).toBeTruthy();
    expect(screen.queryByText(/Nothing waits/)).toBeNull();
    cleanup();
    show(() => Promise.resolve({ items: [], total: 0 }));
    expect(await screen.findByText('Nothing waits in campaigns, alerts or integrations.')).toBeTruthy();
  });
});
