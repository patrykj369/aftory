// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Membership, Role } from '../api/identity';
import type { CampaignReport } from '../api/reports';
import { I18nProvider } from '../i18n/I18nProvider';
import { ReportsPanel, type ReportsClient } from './CampaignReports';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const report = (over: Partial<CampaignReport> = {}): CampaignReport => ({
  id: 'r1',
  campaignId: 'c1',
  campaignStatus: 'open',
  scopeRevision: 2,
  policyRevision: 3,
  evaluatedAt: '2026-12-03T10:00:00Z',
  installations: 12,
  sha256: 'ab'.repeat(32),
  createdAt: '2026-12-03T10:00:01Z',
  createdBy: 'u1',
  ...over,
});

const client = (over: Partial<ReportsClient> = {}): ReportsClient => ({
  listReports: vi.fn(() => Promise.resolve({ items: [report()] })),
  createReport: vi.fn(() => Promise.resolve(report({ id: 'r2', sha256: 'cd'.repeat(32) }))),
  downloadReport: vi.fn(() => Promise.resolve()),
  ...over,
});

const renderPanel = (roles: Role[], api: ReportsClient, locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <ReportsPanel tenant={tenant(roles)} campaignId="c1" client={api} />
    </I18nProvider>,
  );

describe('ReportsPanel', () => {
  it('lists reports with their basis and hash, and downloads each format', async () => {
    const api = client();
    renderPanel(['operator'], api);
    expect(await screen.findByText(/Installations: 12/)).toBeTruthy();
    expect(screen.getByText(/policy revision 3/)).toBeTruthy();
    expect(screen.getByText(`${'ab'.repeat(8)}…`)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'CSV' }));
    expect(api.downloadReport).toHaveBeenCalledWith('t1', report(), 'csv', 'en');
  });

  it('creates a report and puts it first', async () => {
    const api = client();
    renderPanel(['security-manager'], api);
    await screen.findByText(/Installations: 12/);
    fireEvent.click(screen.getByRole('button', { name: 'Create report' }));
    expect(await screen.findByText(`${'cd'.repeat(8)}…`)).toBeTruthy();
    expect(api.createReport).toHaveBeenCalledWith('t1', 'c1');
  });

  it('lets a viewer download reports but not create them (docs/47 §6)', async () => {
    const api = client();
    renderPanel(['viewer'], api);
    expect(await screen.findByText(/Installations: 12/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Create report' })).toBeNull();
    expect(screen.getByText(/Everyone can download them/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'CSV' }));
    expect(api.downloadReport).toHaveBeenCalledWith('t1', report(), 'csv', 'en');
  });

  it('says when a download fails, in Polish', async () => {
    renderPanel(['administrator'], client({ downloadReport: vi.fn(() => Promise.reject(new Error('403'))) }), 'pl');
    await screen.findByText(/Instalacje: 12/);
    fireEvent.click(screen.getByRole('button', { name: 'JSON' }));
    expect(await screen.findByText('Pobieranie się nie udało.')).toBeTruthy();
  });
});
