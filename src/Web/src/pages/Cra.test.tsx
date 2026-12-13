// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CraCase, CraCandidates } from '../api/cra';
import type { Membership, Role } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { Cra, CraCaseDetail, type CraClient } from './Cra';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const item = (over: Partial<CraCase> = {}): CraCase => ({
  id: 'c1',
  vulnerabilityId: 'CVE-2099-0001',
  productId: 'p1',
  productName: 'Lab App',
  awarenessSource: 'customer_report',
  awarenessNote: 'Customer SOC saw exploitation.',
  openedAt: '2026-12-13T09:00:00Z',
  openedBy: 'u1',
  exploitation: null,
  clock: {
    awareAt: '2026-12-12T09:00:00Z',
    earlyWarning: { dueAt: '2026-12-13T09:00:00Z', doneAt: null, state: 'overdue' },
    notification: { dueAt: '2026-12-15T09:00:00Z', doneAt: null, state: 'due' },
    finalReport: { dueAt: null, doneAt: null, state: 'waiting_for_corrective' },
    correctiveAt: null,
    usersInformedAt: null,
    status: 'open',
    closure: null,
    closedAt: null,
    nextDueAt: '2026-12-13T09:00:00Z',
  },
  steps: [],
  ...over,
});

const candidates: CraCandidates = {
  items: [{ vulnerabilityId: 'GHSA-xxxx-yyyy-zzzz', exploitation: { cve: 'CVE-2099-0003', viaAlias: true, kev: { dateAdded: '2026-12-10', dueDate: null, knownRansomware: false }, epss: null } }],
  kev: { id: 'k1', kind: 'kev', fileName: 'kev.json', documentSha256: 'ab', size: 1, version: '1', publishedAt: null, entries: 1, importedAt: '2026-12-11T00:00:00Z', importedBy: null },
  truncated: false,
};

const client = (over: Partial<CraClient> = {}): CraClient => ({
  listCraCases: vi.fn(() => Promise.resolve([item()])),
  listCraCandidates: vi.fn(() => Promise.resolve(candidates)),
  openCraCase: vi.fn(() => Promise.resolve(item({ id: 'c2' }))),
  getCraCase: vi.fn(() => Promise.resolve(item())),
  recordCraStep: vi.fn(() =>
    Promise.resolve(
      item({
        clock: { ...item().clock, earlyWarning: { dueAt: '2026-12-13T09:00:00Z', doneAt: '2026-12-13T10:00:00Z', state: 'done_late' } },
        steps: [{ id: 's1', type: 'early_warning_sent', occurredAt: '2026-12-13T10:00:00Z', reference: 'SRP-1', memberStates: ['PL'], releaseId: null, closure: null, note: null, recordedAt: '2026-12-13T10:01:00Z', recordedBy: 'u1' }],
      }),
    ),
  ),
  ...over,
});

const products = { listProducts: vi.fn(() => Promise.resolve({ items: [{ id: 'p1', externalId: 'lab-app', name: 'Lab App' }], nextCursor: null })) } as never;

const wrap = (node: React.ReactNode, locale: 'en' | 'pl' = 'en') => render(<I18nProvider initialLocale={locale}>{node}</I18nProvider>);

describe('Cra', () => {
  it('shows open cases with their clocks and the KEV prompts', async () => {
    wrap(<Cra tenant={tenant(['viewer'])} client={client()} products={products} />);
    expect(await screen.findByText('CVE-2099-0001')).toBeTruthy();
    expect(screen.getByText('Overdue')).toBeTruthy();
    expect(screen.getByText('Waits for a fix')).toBeTruthy();
    expect(await screen.findByText('GHSA-xxxx-yyyy-zzzz')).toBeTruthy();
    expect(screen.getByText(/CVE-2099-0003 \(scanner alias\) in KEV/)).toBeTruthy();
    // A viewer reads the trail but does not state awareness.
    expect(screen.queryByRole('button', { name: 'Open case' })).toBeNull();
  });

  it('opens a case for a KEV-listed vulnerability', async () => {
    const api = client();
    wrap(<Cra tenant={tenant(['security-manager'])} client={api} products={products} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Open a case' }));
    expect((screen.getByPlaceholderText('CVE-2026-12345') as HTMLInputElement).value).toBe('GHSA-xxxx-yyyy-zzzz');
    fireEvent.click(screen.getByRole('button', { name: 'Open case' }));
    await vi.waitFor(() => expect(api.openCraCase).toHaveBeenCalled());
    expect(vi.mocked(api.openCraCase).mock.calls[0]?.[1]).toMatchObject({ vulnerabilityId: 'GHSA-xxxx-yyyy-zzzz', awarenessSource: 'kev_catalogue' });
  });

  it('says when no KEV file is loaded, in Polish', async () => {
    wrap(<Cra tenant={tenant(['administrator'])} client={client({ listCraCandidates: vi.fn(() => Promise.resolve({ items: [], kev: null, truncated: false })) })} products={products} />, 'pl');
    expect(await screen.findByText(/Nie wgrano pliku KEV/)).toBeTruthy();
    expect(await screen.findByText('Po terminie')).toBeTruthy();
  });
});

describe('CraCaseDetail', () => {
  it('records the early warning with the Member States and shows the trail', async () => {
    const api = client();
    wrap(<CraCaseDetail tenant={tenant(['security-manager'])} caseId="c1" client={api} />);
    expect(await screen.findByText('24 hours after becoming aware')).toBeTruthy();
    fireEvent.change(screen.getByPlaceholderText('PL, DE'), { target: { value: 'pl, de' } });
    fireEvent.click(screen.getByRole('button', { name: 'Record' }));
    expect(await screen.findByText('Done late')).toBeTruthy();
    expect(screen.getByText('SRP-1')).toBeTruthy();
    expect(vi.mocked(api.recordCraStep).mock.calls[0]?.[2]).toMatchObject({ type: 'early_warning_sent', memberStates: ['pl', 'de'] });
  });

  it('shows a closed case without the form', async () => {
    const closed = item({ clock: { ...item().clock, status: 'closed', closure: 'not_actively_exploited', closedAt: '2026-12-13T11:00:00Z', nextDueAt: null } });
    wrap(<CraCaseDetail tenant={tenant(['administrator'])} caseId="c1" client={client({ getCraCase: vi.fn(() => Promise.resolve(closed)) })} />);
    expect(await screen.findByText('Closed: not actively exploited')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Record' })).toBeNull();
  });
});
