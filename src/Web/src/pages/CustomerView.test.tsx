// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { AccessLink, AccessLinkList, CustomerView } from '../api/customerView';
import type { Membership, Role } from '../api/identity';
import { CustomerAccessPanel, type CustomerAccessClient } from '../components/CustomerAccessPanel';
import { I18nProvider } from '../i18n/I18nProvider';
import { CustomerViewPage, type CustomerViewClient } from './CustomerViewPage';
import { CustomerViewPreview } from './CustomerViewPreview';

const code = (c: string) => `aft_cus_${c.repeat(43)}`;

beforeEach(() => {
  window.sessionStorage.clear();
  window.history.replaceState(null, '', '/customer-view');
});
afterEach(cleanup);

const view: CustomerView = {
  organisation: 'Lab Org',
  customer: 'Nordwind',
  asOf: '2026-12-23T10:00:00Z',
  linkExpiresAt: '2027-03-23T10:00:00Z',
  installationsTotal: 2,
  installations: [
    {
      externalId: 'nw-prod',
      product: 'Lab App',
      environment: 'production',
      versions: ['1.4.0'],
      nodes: 3,
      nodesNotConfirmed: 1,
      support: 'supported',
      supportUntil: '2028-01-31T00:00:00Z',
    },
    { externalId: 'nw-test', product: 'Lab App', environment: 'test', versions: [], nodes: 0, nodesNotConfirmed: 0, support: 'unknown', supportUntil: null },
  ],
  releases: [{ id: 'r1', product: 'Lab App', version: '1.4.0', sbomFormat: 'cyclonedx-json', vexStatements: 2 }],
  notices: [
    {
      vulnerability: 'CVE-2026-1',
      product: 'Lab App',
      sentAt: '2026-12-20T10:00:00Z',
      followUp: false,
      en: { subject: 'Update Lab App', body: 'Hello Nordwind' },
      pl: { subject: 'Zaktualizuj Lab App', body: 'Dzień dobry <b>Nordwind</b>' },
      installations: [
        { installationExternalId: 'nw-prod', impact: 'affected', validUntil: '2026-12-25T00:00:00Z' },
        { installationExternalId: 'nw-test', impact: 'not_confirmed', validUntil: null },
      ],
    },
  ],
  advisories: [
    {
      trackingId: 'LAB-SA-2026-0001',
      vulnerability: 'CVE-2026-2',
      product: 'Lab App',
      title: 'Older issue',
      language: 'en',
      version: 1,
      releasedAt: '2026-11-01T10:00:00Z',
      url: 'https://lab.example.test/2026/lab-sa-2026-0001.html',
      installations: [{ installationExternalId: 'nw-prod', impact: 'fixed', validUntil: null }],
    },
  ],
};

const page = (client: Partial<CustomerViewClient> = {}, locale: 'en' | 'pl' = 'en') => {
  const full: CustomerViewClient = {
    getCustomerView: vi.fn().mockResolvedValue(view),
    downloadViewFile: vi.fn().mockResolvedValue(undefined),
    ...client,
  };
  render(
    <I18nProvider initialLocale={locale}>
      <CustomerViewPage client={full} />
    </I18nProvider>,
  );
  return full;
};

describe('the page behind a link', () => {
  it('takes the code out of the address and shows only what the server says', async () => {
    window.location.hash = code('A');
    const client = page();
    expect(await screen.findByRole('heading', { name: 'Nordwind' })).toBeTruthy();
    expect(client.getCustomerView).toHaveBeenCalledWith(code('A'), expect.anything());
    expect(window.location.href).not.toContain('aft_cus_');

    const notices = within(screen.getByRole('region', { name: /Security notices/ }));
    expect(notices.getByText('Update Lab App')).toBeTruthy();
    expect(notices.getAllByText(/^Affected/).length).toBeGreaterThan(0);
    expect(notices.getAllByText(/^Not confirmed/).length).toBeGreaterThan(0);
    expect(notices.getByRole('link', { name: 'Open advisory LAB-SA-2026-0001', hidden: true }).getAttribute('href')).toBe(view.advisories[0]?.url);

    const table = within(screen.getByRole('table', { name: 'Installations' }));
    expect(table.getByText('Confirmed on 2 of 3 machines')).toBeTruthy();
    expect(table.getByText('Not confirmed')).toBeTruthy();
    expect(table.getByText('No information')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'OpenVEX, Lab App 1.4.0' }));
    expect(client.downloadViewFile).toHaveBeenCalledWith(code('A'), view.releases[0], 'openvex');
  });

  it('shows the notice in the reader’s language, as text', async () => {
    window.location.hash = code('A');
    page({}, 'pl');
    expect(await screen.findByText('Zaktualizuj Lab App')).toBeTruthy();
    expect(screen.getByText('Dzień dobry <b>Nordwind</b>')).toBeTruthy();
  });

  it('works again after a reload and follows another link in the same tab', async () => {
    window.sessionStorage.setItem('aftory.customerView', code('A'));
    const client = page();
    await screen.findByRole('heading', { name: 'Nordwind' });
    act(() => {
      window.location.hash = code('B');
      window.dispatchEvent(new HashChangeEvent('hashchange'));
    });
    await waitFor(() => expect(client.getCustomerView).toHaveBeenLastCalledWith(code('B'), expect.anything()));
  });

  it.each([
    [404, /does not work/],
    [410, /has expired or was withdrawn/],
    [429, /Too many requests/],
    [500, /could not be loaded/],
  ])('explains a refusal with status %i', async (status, text) => {
    window.location.hash = code('A');
    page({ getCustomerView: vi.fn().mockRejectedValue(new ApiError(status)) });
    expect((await screen.findByRole('alert')).textContent).toMatch(text);
  });

  it('asks nothing of the server without a code', () => {
    const client = page();
    expect(screen.getByRole('alert').textContent).toMatch(/does not work/);
    expect(client.getCustomerView).not.toHaveBeenCalled();
  });

  it('says when a file cannot be downloaded', async () => {
    window.location.hash = code('A');
    page({ downloadViewFile: vi.fn().mockRejectedValue(new Error('410')) });
    fireEvent.click(await screen.findByRole('button', { name: 'OpenVEX, Lab App 1.4.0' }));
    expect(await screen.findByText(/could not be downloaded/)).toBeTruthy();
  });
});

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });
const link = (over: Partial<AccessLink> = {}): AccessLink => ({
  id: 'l1',
  label: 'IT department',
  prefix: 'aft_cus_Ab12',
  includeSbom: false,
  includeVex: true,
  createdAt: '2026-12-20T10:00:00Z',
  createdByName: 'Olga',
  expiresAt: '2027-03-20T10:00:00Z',
  lastUsedAt: null,
  revokedAt: null,
  revokedReason: null,
  active: true,
  ...over,
});
const list = (over: Partial<AccessLinkList> = {}): AccessLinkList => ({
  enabled: true,
  items: [],
  lifetimeDays: [7, 30, 90],
  defaultLifetimeDays: 90,
  maxActive: 10,
  ...over,
});

const panel = (client: Partial<CustomerAccessClient>, roles: Role[] = ['security-manager']) => {
  const full: CustomerAccessClient = {
    listAccessLinks: vi.fn().mockResolvedValue(list()),
    createAccessLink: vi.fn().mockResolvedValue({ link: link(), code: code('C') }),
    revokeAccessLink: vi.fn().mockResolvedValue(link({ active: false })),
    ...client,
  };
  render(
    <I18nProvider initialLocale="en">
      <CustomerAccessPanel tenant={tenant(roles)} customerId="c1" client={full} />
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
    expect(address.value).toBe(`${window.location.origin}/customer-view#${code('C')}`);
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

  it('only shows links to other roles, and says when the operator has the feature off', async () => {
    panel({ listAccessLinks: vi.fn().mockResolvedValue(list({ items: [link()] })) }, ['viewer']);
    expect(await screen.findByText('IT department')).toBeTruthy();
    expect(screen.queryByRole('button')).toBeNull();
    cleanup();
    panel({ listAccessLinks: vi.fn().mockResolvedValue(list({ enabled: false })) });
    expect(await screen.findByText(/AFTORY_CUSTOMER_VIEW/)).toBeTruthy();
    expect(screen.queryByText('New link')).toBeNull();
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
