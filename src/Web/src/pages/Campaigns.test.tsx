// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Campaign, CampaignDetail } from '../api/campaigns';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import { percent } from '../components/Exploitation';
import { I18nProvider } from '../i18n/I18nProvider';
import { Campaigns, type CampaignsClient } from './Campaigns';

afterEach(() => {
  window.history.replaceState(null, '', '/campaigns');
  cleanup();
  window.history.replaceState(null, '', '/');
});

const tenant = (roles: Role[]): Membership => ({
  tenantId: 't1',
  slug: 'acme',
  name: 'Acme',
  roles,
});

const campaign = (over: Partial<Campaign> = {}): Campaign => ({
  id: '0b1e2c3d-0000-4000-8000-000000000001',
  productId: 'p1',
  productName: 'Lab App',
  vulnerabilityId: 'GHSA-5crp-9r3c-p9vr',
  subject: { kind: 'vulnerability' as const, id: 'v1', identifier: 'GHSA-5crp-9r3c-p9vr', title: null },
  title: 'GHSA-5crp-9r3c-p9vr in Lab App',
  ownerRef: 'security-lead',
  targetReleaseId: null,
  dueAt: null,
  status: 'open',
  scopeRevision: 1,
  createdAt: '2026-12-02T10:00:00Z',
  updatedAt: '2026-12-02T10:00:00Z',
  ...over,
});

function client(over: Partial<CampaignsClient> = {}): CampaignsClient {
  return {
    listCampaigns: vi.fn(() =>
      Promise.resolve({
        items: [{ campaign: campaign(), included: 3, excluded: 1, openTasks: 2 }],
        sort: 'newest' as const,
        exploitSources: { kev: null, epss: null },
      }),
    ),
    createCampaign: vi.fn(() => Promise.resolve({ campaign: campaign() } as CampaignDetail)),
    listProducts: vi.fn(() =>
      Promise.resolve({
        items: [
          {
            id: 'p1',
            externalId: 'lab-app',
            name: 'Lab App',
            status: 'active',
            createdAt: '',
            archivedAt: null,
            releaseCount: 2,
          },
        ],
        page: { total: 1, nextCursor: null },
      }),
    ) as unknown as CampaignsClient['listProducts'],
    ...over,
  };
}

const renderPage = (roles: Role[], api = client()) => {
  render(
    <I18nProvider initialLocale="en">
      <Campaigns tenant={tenant(roles)} client={api} />
    </I18nProvider>,
  );
  return api;
};

const kevImport = {
  id: 'i1',
  kind: 'kev' as const,
  fileName: 'known_exploited_vulnerabilities.json',
  documentSha256: 'ab'.repeat(32),
  size: 100,
  version: '2026.12.11',
  publishedAt: '2026-12-11T00:00:00Z',
  entries: 1400,
  importedAt: '2026-12-12T09:00:00Z',
  importedBy: null,
};

describe('Campaigns', () => {
  it('orders known exploited first on request and names the KEV file behind the order', async () => {
    const exploited = campaign({
      id: '0b1e2c3d-0000-4000-8000-000000000002',
      vulnerabilityId: 'CVE-2026-1000',
      subject: { kind: 'vulnerability' as const, id: 'v1', identifier: 'CVE-2026-1000', title: null },
      title: 'CVE-2026-1000 in Lab App',
    });
    const listCampaigns = vi.fn((_t: string, _s?: AbortSignal, sort: 'newest' | 'priority' = 'newest') =>
      Promise.resolve({
        items: [
          {
            campaign: exploited,
            included: 1,
            excluded: 0,
            openTasks: 1,
            exploitation: {
              cve: 'CVE-2026-1000',
              viaAlias: false,
              kev: { dateAdded: '2026-12-01', dueDate: null, knownRansomware: true },
              epss: { score: 0.97432, percentile: 0.999 },
            },
          },
        ],
        sort,
        exploitSources: { kev: kevImport, epss: null },
      }),
    );
    renderPage(['viewer'], client({ listCampaigns }));

    await screen.findByRole('link', { name: 'CVE-2026-1000 in Lab App' });
    expect(screen.getByText(/KEV · ransomware/)).toBeTruthy();
    expect(screen.getByText('EPSS 97.43% (percentile 99.9%)')).toBeTruthy();
    expect(percent(0.97432, 'pl')).toBe('97,43%');
    expect(screen.getByText(/KEV list of .*, loaded/)).toBeTruthy();
    expect(screen.getByText(/EPSS: not loaded/)).toBeTruthy();

    fireEvent.change(screen.getByRole('combobox', { name: 'Order' }), { target: { value: 'priority' } });
    await vi.waitFor(() => expect(listCampaigns).toHaveBeenLastCalledWith('t1', expect.anything(), 'priority'));
    expect(window.location.search).toBe('?sort=priority');
  });

  it('searches, narrows to open ones and puts the nearest deadline first, those without one last', async () => {
    const one = (id: string, over: Partial<Campaign>) => ({ campaign: campaign({ id, ...over }), included: 1, excluded: 0, openTasks: 0, exploitation: null });
    const items = [
      one('1', { title: 'Without a deadline', dueAt: null }),
      one('2', { title: 'Later', dueAt: '2027-02-01T00:00:00Z' }),
      one('3', { title: 'Sooner', dueAt: '2027-01-01T00:00:00Z' }),
      one('4', { title: 'Done', dueAt: '2026-01-01T00:00:00Z', status: 'verified_closed' }),
    ];
    window.history.replaceState(null, '', '/campaigns?status=open&sort=due');
    renderPage(['viewer'], client({ listCampaigns: vi.fn().mockResolvedValue({ items, sort: 'newest', exploitSources: null }) }));
    await screen.findByRole('link', { name: 'Sooner' });
    const names = () =>
      screen
        .getAllByRole('row')
        .slice(1)
        .map((r) => r.querySelector('a')?.textContent);
    expect(names()).toEqual(['Sooner', 'Later', 'Without a deadline']);
    fireEvent.click(screen.getByRole('button', { name: /^Due/ }));
    expect(names()).toEqual(['Later', 'Sooner', 'Without a deadline']);
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'soon' } });
    await vi.waitFor(() => expect(names()).toEqual(['Sooner']));
    expect(screen.getByText(/Shown 1 of 4/)).toBeTruthy();
  });

  it('lists campaigns with status, scope and open tasks; viewers get no form', async () => {
    renderPage(['viewer']);

    const link = await screen.findByRole('link', {
      name: 'GHSA-5crp-9r3c-p9vr in Lab App',
    });
    const row = link.closest('tr') as HTMLElement;
    expect(within(row).getByText('Open')).toBeTruthy();
    expect(within(row).getByText('3 in scope, 1 excluded')).toBeTruthy();
    expect(within(row).getByText('2')).toBeTruthy();
    expect(screen.queryByRole('heading', { name: 'Start a campaign' })).toBeNull();
  });

  it('starts a campaign prefilled from the vulnerability view and opens it', async () => {
    window.history.replaceState(null, '', '/campaigns?vulnerabilityId=GHSA-5crp-9r3c-p9vr&productId=p1');
    const api = renderPage(['operator']);
    await screen.findAllByRole('option', { name: 'Lab App' });

    expect((screen.getByLabelText('Vulnerability') as HTMLInputElement).value).toBe('GHSA-5crp-9r3c-p9vr');
    fireEvent.change(screen.getByLabelText('Lead'), {
      target: { value: 'security-lead' },
    });
    fireEvent.change(screen.getByLabelText('Due date'), {
      target: { value: '2027-01-31' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Start campaign' }));

    await vi.waitFor(() => expect(window.location.pathname).toBe('/campaigns/0b1e2c3d-0000-4000-8000-000000000001'));
    const input = vi.mocked(api.createCampaign).mock.calls.at(0)?.[1];
    expect(input).toMatchObject({
      productId: 'p1',
      vulnerabilityId: 'GHSA-5crp-9r3c-p9vr',
      ownerRef: 'security-lead',
      title: 'GHSA-5crp-9r3c-p9vr in Lab App',
    });
    expect(input?.dueAt).toMatch(/^2027-0[12]-\d\dT/);
  });

  it('says when a campaign is already running', async () => {
    window.history.replaceState(null, '', '/campaigns?vulnerabilityId=CVE-2026-1&productId=p1');
    renderPage(
      ['administrator'],
      client({
        createCampaign: vi.fn(() => Promise.reject(new ApiError(409, 'running'))),
      }),
    );
    await screen.findAllByRole('option', { name: 'Lab App' });
    fireEvent.change(screen.getByLabelText('Lead'), {
      target: { value: 'me' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Start campaign' }));

    expect((await screen.findByRole('alert')).textContent).toBe('A campaign for this product and vulnerability is already running.');
  });
});
