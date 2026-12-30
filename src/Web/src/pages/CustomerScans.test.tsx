// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { CustomerScan, ScanRow } from '../api/customerScans';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { CustomerScanDetail, CustomerScans, type ScansClient } from './CustomerScans';

const member = (role: string) => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] }) as unknown as Membership;
const row = (number: number, id: string, more: Partial<ScanRow>): ScanRow => ({
  number,
  ids: [id],
  component: 'Acme.Json',
  version: '1.2.0',
  severity: 'high',
  count: 1,
  kind: 'checking',
  reason: null,
  confirmed: true,
  text: { en: `Sentence ${number}.`, pl: `Zdanie ${number}.` },
  vulnerabilityId: id,
  knownAs: null,
  releases: [{ id: 'r1', name: 'Desk 1.0' }],
  targets: [],
  installations: [{ id: 'i1', name: 'north-prod' }],
  assessmentReason: null,
  note: null,
  before: null,
  ...more,
});
const scan: CustomerScan = {
  id: 's1',
  title: 'scan.xlsx',
  customer: { id: 'c1', name: 'Hospital North' },
  product: null,
  format: 'table',
  scanner: null,
  scannedAt: null,
  skippedRows: 3,
  createdAt: '2026-12-29T10:00:00Z',
  installations: 1,
  asOf: '2026-12-29T10:00:00Z',
  rows: [
    row(1, 'CVE-2026-0001', { kind: 'not_affected', assessmentReason: 'We never call it.' }),
    row(2, 'CVE-2026-0002', { kind: 'checking', reason: 'not_assessed', before: 'fixed' }),
    row(3, 'CVE-2026-0003', { kind: 'update_available', targets: [{ id: 'r2', name: 'Desk 2.0' }] }),
  ],
  updates: [{ release: { id: 'r2', name: 'Desk 2.0' }, closes: 1, affected: 1 }],
  replies: [{ id: 'p1', number: 1, createdAt: '2026-12-29T11:00:00Z', createdByName: 'Ann' }],
};
const page = <T,>(items: T[]) => ({ items, page: { total: items.length, nextCursor: null } });
const client = (more: Partial<ScansClient> = {}) => ({
  listScans: vi.fn<ScansClient['listScans']>(() =>
    Promise.resolve({
      items: [
        { id: 's1', title: 'scan.xlsx', customer: scan.customer, productName: null, rows: 3, createdAt: scan.createdAt, replies: 1, repliedAt: scan.createdAt },
      ],
    }),
  ),
  listScanChanges: vi.fn<ScansClient['listScanChanges']>(() => Promise.resolve({ items: [{ scanId: 's1', changed: 1 }] })),
  addScan: vi.fn<ScansClient['addScan']>(() => Promise.resolve({ id: 's2' })),
  getScan: vi.fn<ScansClient['getScan']>(() => Promise.resolve(scan)),
  deleteScan: vi.fn<ScansClient['deleteScan']>(() => Promise.resolve(undefined)),
  setScanNote: vi.fn<ScansClient['setScanNote']>(() => Promise.resolve(undefined)),
  replyToScan: vi.fn<ScansClient['replyToScan']>(() => Promise.resolve({ id: 'p2', number: 2, createdAt: scan.createdAt, createdByName: null })),
  downloadReply: vi.fn<ScansClient['downloadReply']>(() => Promise.resolve()),
  listCustomers: vi.fn(() => Promise.resolve(page([{ id: 'c1', name: 'Hospital North' }]))) as unknown as ScansClient['listCustomers'],
  listProducts: vi.fn(() => Promise.resolve(page([]))) as unknown as ScansClient['listProducts'],
  ...more,
});
const list = (c: ScansClient, role = 'operator') =>
  render(
    <I18nProvider>
      <CustomerScans tenant={member(role)} client={c} />
    </I18nProvider>,
  );
const detail = (c: ScansClient, role = 'operator') =>
  render(
    <I18nProvider>
      <CustomerScanDetail tenant={member(role)} scanId="s1" client={c} />
    </I18nProvider>,
  );

beforeEach(() => {
  localStorage.setItem('aftory.lang', 'en');
  window.history.replaceState(null, '', '/customer-scans');
});
afterEach(cleanup);

it('sends the dropped file for the chosen customer and opens the answers', async () => {
  const c = client();
  list(c);
  await screen.findByRole('option', { name: 'Hospital North' });
  const submit = screen.getByRole('button', { name: 'Prepare the answers' });
  expect(submit).toHaveProperty('disabled', true);
  fireEvent.change(screen.getByLabelText('Customer'), { target: { value: 'c1' } });
  const file = new File(['CVE-2026-0001'], 'scan.xlsx');
  fireEvent.drop(screen.getByText('Drop the file here or click to choose it'), { dataTransfer: { files: [file] } });
  fireEvent.click(submit);
  await waitFor(() => expect(window.location.pathname).toBe('/customer-scans/s2'));
  expect(c.addScan).toHaveBeenCalledWith('t1', { customerId: 'c1', productId: undefined, title: 'scan.xlsx' }, file);
});

it('says in words why a text could not be used', async () => {
  const c = client({ addScan: vi.fn(() => Promise.reject(new ApiError(400, undefined, { file: ['no_identifiers'] }))) });
  window.history.replaceState(null, '', '/customer-scans?customerId=c1');
  list(c);
  await screen.findByRole('option', { name: 'Hospital North' });
  fireEvent.click(screen.getByRole('button', { name: 'Text from an e-mail' }));
  fireEvent.change(screen.getByLabelText('Text with the vulnerabilities'), { target: { value: 'Hello' } });
  fireEvent.click(screen.getByRole('button', { name: 'Prepare the answers' }));
  expect((await screen.findByRole('alert')).textContent).toContain('There is no CVE or GHSA number');
});

it('marks a list whose answers changed after the reply, and lets a viewer add nothing', async () => {
  list(client(), 'viewer');
  expect(await screen.findByText('Answers changed: 1')).toBeTruthy();
  expect(screen.queryByText('Answer a customer’s scan')).toBeNull();
});

it('shows the most urgent first, what the customer will read, and what is for the organisation only', async () => {
  detail(client());
  await screen.findByRole('heading', { name: /2\s+of 3 answers ready/ });
  const rows = screen.getAllByRole('row').slice(1);
  const [update, checking, fine] = rows as [HTMLElement, HTMLElement, HTMLElement];
  expect(rows.map((r) => /CVE-2026-000\d/.exec(r.textContent)?.[0])).toEqual(['CVE-2026-0003', 'CVE-2026-0002', 'CVE-2026-0001']);
  expect(within(update).getByText('Sentence 3.')).toBeTruthy();
  expect(within(checking).getByText('The customer was told: fixed')).toBeTruthy();
  expect(within(checking).getByRole('link', { name: 'Assess it' }).getAttribute('href')).toBe('/releases/r1?assess=CVE-2026-0002');
  expect(fine.textContent).toContain('Only you see this: We never call it.');

  await waitFor(() => {
    fireEvent.click(screen.getByRole('button', { name: '1 Being checked', pressed: false }));
    expect(screen.getAllByRole('row')).toHaveLength(2);
  });
  expect(window.location.search).toContain('kind=checking');
});

it('makes the reply in the chosen language and reads the list again', async () => {
  const c = client();
  detail(c);
  fireEvent.click(await screen.findByRole('button', { name: 'Polish' }));
  expect(screen.getByText('Zdanie 3.')).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Download the reply (Excel)' }));
  await waitFor(() => expect(c.getScan).toHaveBeenCalledTimes(2));
  expect(c.downloadReply).toHaveBeenCalledWith('t1', 'p2', 'xlsx', 'pl');
});

it('keeps a comment, with our own reason put in on request', async () => {
  const c = client();
  detail(c);
  fireEvent.click(await screen.findByRole('button', { name: 'Add a comment CVE-2026-0001' }));
  fireEvent.click(screen.getByRole('button', { name: 'Insert our reason from the assessment' }));
  fireEvent.click(screen.getByRole('button', { name: 'Save' }));
  await waitFor(() => expect(c.setScanNote).toHaveBeenCalledWith('t1', 's1', 1, 'We never call it.'));
});

it('gives a viewer the past replies but no new one', async () => {
  const c = client();
  detail(c, 'viewer');
  expect(await screen.findByRole('button', { name: 'Excel Reply 1' })).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Download the reply (Excel)' })).toBeNull();
  expect(screen.queryByRole('button', { name: /Add a comment/ })).toBeNull();
});
