// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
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

describe('Overview', () => {
  it('shows a textual connected status and the API version', async () => {
    renderOverview(() => Promise.resolve({ product: 'Aftory', version: '0.1.0', apiVersion: 'v1' }));

    expect(await screen.findByText('Connected')).toBeTruthy();
    expect(screen.getByText('0.1.0 · v1')).toBeTruthy();
  });

  it('shows unavailable as text with a retry that calls the API again', async () => {
    const load = vi.fn(() => Promise.reject(new Error('down')));
    renderOverview(load);

    expect(await screen.findByText('Unavailable')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Check again' }));
    expect(await screen.findByText('Unavailable')).toBeTruthy();
    expect(load).toHaveBeenCalledTimes(2);
  });

  it('says that an empty view is not the same as no impact', () => {
    renderOverview(() => new Promise(() => undefined));
    expect(screen.getByText(/does not mean that nothing is affected/)).toBeTruthy();
    expect(screen.getByText('Checking…')).toBeTruthy();
  });

  it('renders in Polish', async () => {
    renderOverview(() => Promise.resolve({ product: 'Aftory', version: '0.1.0', apiVersion: 'v1' }), 'pl');
    expect(await screen.findByText('Połączono')).toBeTruthy();
    expect(screen.getByRole('heading', { level: 1, name: 'Przegląd' })).toBeTruthy();
  });

  it('lists campaigns by urgency with expiring results and source problems', async () => {
    const data: OverviewData = {
      campaigns: [
        {
          id: 'c1',
          title: 'Log4Shell in Lab App',
          status: 'verified_closed',
          productName: 'Lab App',
          vulnerabilityId: 'CVE-2021-44228',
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
      expiring: [
        {
          campaignId: 'c1',
          vulnerabilityId: 'CVE-2021-44228',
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
        />
      </I18nProvider>,
    );
    expect(await screen.findByRole('link', { name: 'Log4Shell in Lab App' })).toBeTruthy();
    expect(screen.getByText('review needed')).toBeTruthy();
    expect(screen.getByText('1 new waiting for a decision')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'north-prod' })).toBeTruthy();
    expect(screen.getByText('no data for over 24 h')).toBeTruthy();
    expect(screen.getByText('1 jobs are retrying and 0 have run out of attempts.')).toBeTruthy();
    expect(screen.getByText('Closed campaigns with no change: 4.')).toBeTruthy();
    // A viewer sees the source but not a link into the integration settings.
    expect(screen.queryByRole('link', { name: 'Monitoring' })).toBeNull();
    expect(screen.queryByText(/does not mean that nothing is affected/)).toBeNull();
  });

  it('shows an administrator of a new organisation what is still open, and no empty view over existing data', async () => {
    const quiet = { campaigns: [], sources: [], expiring: [], totals: {}, closedCampaigns: 0, truncated: false, jobs: { failing: 0, deadLettered: 0 }, evaluatedAt: '2026-12-24T10:00:00Z' } as unknown as OverviewData;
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
    expect(await screen.findByRole('heading', { name: 'Fleet' })).toBeTruthy();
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
    expect(await screen.findByRole('heading', { name: 'Fleet' })).toBeTruthy();
    expect(screen.getByText(/separate from vulnerability exposure/)).toBeTruthy();
    expect(screen.getByRole('link', { name: '3' }).getAttribute('href')).toBe('/fleet?update=overdue');
    expect(screen.getByRole('link', { name: '2' }).getAttribute('href')).toBe('/fleet?consistency=divergent');
    // Installations without current evidence: everything that is not fresh, never hidden.
    expect(screen.getByRole('link', { name: '4' })).toBeTruthy();
  });
});
