// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import example from '../../../../contracts/fixtures/customer-view/snapshot.v1.json';
import { downloadSealedView, type AccessLink, type AccessLinkList, type CustomerView } from '../api/customerView';
import type { Membership, Role } from '../api/identity';
import { CustomerAccessPanel, type CustomerAccessClient } from '../components/CustomerAccessPanel';
import { I18nProvider } from '../i18n/I18nProvider';
import { CustomerViewPreview } from './CustomerViewPreview';

const view = example.document.view as CustomerView;
const ADDRESS = 'https://customers.example.test/#0123.key';

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });
const link = (over: Partial<AccessLink> = {}): AccessLink => ({
  id: 'l1',
  label: 'IT department',
  portalId: '0'.repeat(32),
  includeSbom: false,
  includeVex: true,
  createdAt: '2026-12-20T10:00:00Z',
  createdByName: 'Olga',
  expiresAt: '2027-03-20T10:00:00Z',
  revokedAt: null,
  revokedReason: null,
  active: true,
  portal: 'sent',
  publishedAt: '2026-12-20T10:01:00Z',
  lastError: null,
  opens: 0,
  lastOpenedAt: null,
  ...over,
});
const list = (over: Partial<AccessLinkList> = {}): AccessLinkList => ({
  portalUrl: 'https://customers.example.test',
  refreshMinutes: 60,
  items: [],
  lifetimeDays: [7, 30, 90],
  defaultLifetimeDays: 90,
  maxActive: 10,
  ...over,
});

const panel = (client: Partial<CustomerAccessClient>, roles: Role[] = ['security-manager']) => {
  const full: CustomerAccessClient = {
    listAccessLinks: vi.fn().mockResolvedValue(list()),
    createAccessLink: vi.fn().mockResolvedValue({ link: link(), address: ADDRESS }),
    revokeAccessLink: vi.fn().mockResolvedValue(link({ active: false })),
    downloadSealedView: vi.fn().mockResolvedValue('TEST-CODE'),
    ...client,
  };
  render(
    <I18nProvider initialLocale="en">
      <CustomerAccessPanel tenant={tenant(roles)} customerId="c1" customerExternalId="nord/wind" client={full} />
    </I18nProvider>,
  );
  return full;
};

describe('access for the customer', () => {
  it('creates a link without SBOM unless asked, and shows its address once', async () => {
    const client = panel({});
    fireEvent.change(await screen.findByLabelText('Who it is for'), { target: { value: ' IT department ' } });
    fireEvent.click(screen.getByRole('button', { name: 'Create link' }));
    const address = await screen.findByLabelText<HTMLInputElement>('Link for the customer');
    expect(address.value).toBe(ADDRESS);
    expect(client.createAccessLink).toHaveBeenCalledWith('t1', 'c1', { label: 'IT department', lifetimeDays: 90, includeSbom: false, includeVex: true });
  });

  it('withdraws a link only after a second press', async () => {
    const client = panel({ listAccessLinks: vi.fn().mockResolvedValue(list({ items: [link(), link({ id: 'l2', label: 'Old', active: false })] })) });
    expect(await screen.findByText('Works')).toBeTruthy();
    expect(screen.getByText('Expired')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Withdraw: IT department' }));
    expect(client.revokeAccessLink).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Withdraw link' }));
    await waitFor(() => expect(client.revokeAccessLink).toHaveBeenCalledWith('t1', 'l1'));
  });

  it('says where each link stands with the portal', async () => {
    const at = '2026-12-20T10:01:00Z';
    panel({
      listAccessLinks: vi.fn().mockResolvedValue(
        list({
          items: [
            link({ id: 'l1', label: 'New', portal: 'waiting', publishedAt: null }),
            link({ id: 'l2', label: 'Unsent', portal: 'failed', publishedAt: null, lastError: 'token' }),
            link({ id: 'l3', label: 'Old data', portal: 'failed', lastError: 'http_502', opens: 3, lastOpenedAt: at }),
            link({ id: 'l4', label: 'Going', portal: 'removing', active: false, revokedAt: at, revokedReason: 'person', lastError: 'unreachable' }),
            link({ id: 'l5', label: 'Gone', portal: 'removed', active: false, revokedAt: at, revokedReason: 'person' }),
          ],
        }),
      ),
    });
    const row = async (label: string) => within((await screen.findByText(label)).closest('tr') as HTMLElement);
    expect((await row('New')).getByText('Being prepared')).toBeTruthy();
    expect((await row('Unsent')).getByText('Does not work yet')).toBeTruthy();
    expect((await row('Unsent')).getByText(/does not accept the token/)).toBeTruthy();
    expect((await row('Old data')).getByText('Works')).toBeTruthy();
    expect((await row('Old data')).getByText(/Newer data was not sent/)).toBeTruthy();
    expect((await row('Old data')).getByText('The portal refused the data.')).toBeTruthy();
    expect((await row('Old data')).getByText('Times: 3')).toBeTruthy();
    expect((await row('Going')).getByText(/link may still open/)).toBeTruthy();
    expect((await row('Gone')).getByText('Withdrawn')).toBeTruthy();
  });

  it('downloads an encrypted file and shows its code once', async () => {
    const client = panel({});
    fireEvent.click(await screen.findByRole('button', { name: 'Download file' }));
    expect((await screen.findByLabelText<HTMLInputElement>('Code for the file')).value).toBe('TEST-CODE');
    expect(client.downloadSealedView).toHaveBeenCalledWith('t1', 'c1', expect.stringMatching(/^nord_wind-\d{4}-\d\d-\d\d\.html$/), {
      includeSbom: false,
      includeVex: true,
    });
  });

  it('only shows links to other roles', async () => {
    panel({ listAccessLinks: vi.fn().mockResolvedValue(list({ items: [link()] })) }, ['viewer']);
    expect(await screen.findByText('IT department')).toBeTruthy();
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('offers the file, and no links, when no portal is set up', async () => {
    panel({ listAccessLinks: vi.fn().mockResolvedValue(list({ portalUrl: null })) });
    expect(await screen.findByText(/AFTORY_CUSTOMER_PORTAL_URL/)).toBeTruthy();
    expect(screen.queryByText('New link')).toBeNull();
    expect(screen.getByRole('button', { name: 'Download file' })).toBeTruthy();
  });
});

describe('the encrypted file', () => {
  const slot = '<script type="application/jose" id="snapshot"></script>';

  it('is the page of the build with the snapshot inside', async () => {
    const saved: Blob[] = [];
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL: (b: Blob) => (saved.push(b), 'blob:x'), revokeObjectURL: vi.fn() }));
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce(new Response(`<html>${slot}</html>`))
      .mockResolvedValueOnce(Response.json({ token: 'x' }))
      .mockResolvedValueOnce(Response.json({ code: 'TEST-CODE', snapshot: 'a..b.c.d' }));
    vi.stubGlobal('fetch', fetchMock);

    expect(await downloadSealedView('t1', 'c1', 'nw.html', { includeSbom: false, includeVex: true })).toBe('TEST-CODE');
    expect(saved[0]?.size).toBe(`<html>${slot}</html>a..b.c.d`.length);
  });

  it('records no export when the page is missing from the build', async () => {
    const fetchMock = vi.fn().mockResolvedValue(new Response('<html>the application</html>'));
    vi.stubGlobal('fetch', fetchMock);
    await expect(downloadSealedView('t1', 'c1', 'nw.html', { includeSbom: false, includeVex: true })).rejects.toThrow(/missing/);
    expect(fetchMock).toHaveBeenCalledTimes(1);
  });
});

it('the preview shows the same content, what is kept back, and no downloads', async () => {
  render(
    <I18nProvider initialLocale="en">
      <CustomerViewPreview
        tenant={tenant(['viewer'])}
        customerId="c1"
        client={{ previewCustomerView: vi.fn().mockResolvedValue({ view: { ...view, linkExpiresAt: null }, assessmentsHeldBack: 3 }) }}
      />
    </I18nProvider>,
  );
  expect(await screen.findByText(/not shown to the customer: 3/)).toBeTruthy();
  expect(screen.getByText('Update Lab App')).toBeTruthy();
  expect(screen.queryByRole('button', { name: /VEX/ })).toBeNull();
});
