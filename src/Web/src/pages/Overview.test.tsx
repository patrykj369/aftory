// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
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
    expect(screen.getByText(/not that nothing is affected/)).toBeTruthy();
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
        />
      </I18nProvider>,
    );
    expect(await screen.findByRole('link', { name: 'Log4Shell in Lab App' })).toBeTruthy();
    expect(screen.getByText('review needed')).toBeTruthy();
    expect(screen.getByText('1 new waiting for a decision')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'north-prod' })).toBeTruthy();
    expect(screen.getByText('silent for over 24 h')).toBeTruthy();
    expect(screen.getByText('1 jobs are retrying and 0 have run out of attempts.')).toBeTruthy();
    expect(screen.getByText(/4 closed campaigns still hold/)).toBeTruthy();
    // A viewer sees the source but not a link into the integration settings.
    expect(screen.queryByRole('link', { name: 'Monitoring' })).toBeNull();
    expect(screen.queryByText(/not that nothing is affected/)).toBeNull();
  });
});
