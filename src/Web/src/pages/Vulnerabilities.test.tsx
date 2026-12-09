// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { ExposurePage, ExposureRow } from '../api/impact';
import { I18nProvider } from '../i18n/I18nProvider';
import { Vulnerabilities, type VulnerabilitiesClient } from './Vulnerabilities';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
});

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] };

const row = (externalId: string, over: Partial<ExposureRow> = {}): ExposureRow => ({
  installationId: `i-${externalId}`,
  installationExternalId: externalId,
  customer: { id: 'c1', name: 'Hospital North' },
  product: { id: 'p1', name: 'Lab App' },
  environment: 'production',
  state: 'affected',
  reason: 'node_affected',
  validUntil: null,
  nodesInScope: 2,
  gaps: 1,
  topologyState: 'confirmed',
  inputObservationIds: ['o1'],
  ...over,
});

const pageOf = (items: ExposureRow[], over: Partial<ExposurePage> = {}): ExposurePage => ({
  vulnerabilityId: 'CVE-2026-1234',
  scope: 4,
  truncated: false,
  totals: { affected: 1, conflict: 0, partial: 2, unknown: 0, stale: 0, pending: 0, fixed: 1, not_affected: 0 },
  items,
  page: { total: items.length, nextCursor: null },
  algorithm: 'installation-aggregation-v1',
  policyRevision: 2,
  evaluatedAt: '2026-12-02T10:00:00Z',
  ...over,
});

function client(over: Partial<VulnerabilitiesClient> = {}): VulnerabilitiesClient {
  return {
    listExposures: vi.fn(() =>
      Promise.resolve(
        pageOf([
          row('inst-1'),
          row('inst-2', { state: 'partial', reason: 'topology_unconfirmed', gaps: 3 }),
          row('inst-3', { state: 'partial', reason: 'topology_expired' }),
          row('inst-4', { state: 'fixed', reason: 'all_nodes_resolved', gaps: 0, validUntil: '2026-12-03T10:00:00Z' }),
        ]),
      ),
    ),
    downloadExposures: vi.fn(() => Promise.resolve()),
    listProducts: vi.fn(() => Promise.resolve({ items: [], page: { total: 0, nextCursor: null } })),
    listCustomers: vi.fn(() => Promise.resolve({ items: [], page: { total: 0, nextCursor: null } })),
    ...over,
  };
}

const renderPage = (api = client(), member: Membership = tenant) => {
  render(
    <I18nProvider initialLocale="en">
      <Vulnerabilities tenant={member} client={api} />
    </I18nProvider>,
  );
  return api;
};

const check = (id: string) => {
  fireEvent.change(screen.getByLabelText('Vulnerability'), { target: { value: id } });
  fireEvent.click(screen.getByRole('button', { name: 'Check' }));
};

describe('Vulnerabilities', () => {
  it('shows totals that add up to the scope, decided and missing information side by side, each row explained', async () => {
    renderPage();
    check('CVE-2026-1234');

    expect(await screen.findByText('4 installations in scope: 2 decided, 2 still missing information.')).toBeTruthy();
    const undecided = screen.getByRole('group', { name: 'Missing information' });
    expect(within(undecided).getByRole('button', { name: /2\s*Partial/ })).toBeTruthy();
    expect(within(screen.getByRole('group', { name: 'Decided' })).getByRole('button', { name: /1\s*Affected/ })).toBeTruthy();
    const row2 = screen.getByText('inst-2').closest('tr');
    expect(row2 && within(row2).getByText('The node scope was never confirmed, so nothing can be confirmed for the whole installation.')).toBeTruthy();
    expect(window.location.search).toBe('?vulnerabilityId=CVE-2026-1234');
  });

  it('filters by state through the totals and exports exactly that filter', async () => {
    const api = renderPage(client(), { ...tenant, roles: ['operator'] });
    check('CVE-2026-1234');

    fireEvent.click(await screen.findByRole('button', { name: /2\s*Partial/ }));
    await vi.waitFor(() => expect(api.listExposures).toHaveBeenCalledTimes(2));
    expect(vi.mocked(api.listExposures).mock.calls.at(1)?.[1]).toMatchObject({ vulnerabilityId: 'CVE-2026-1234', state: 'partial' });
    fireEvent.click(await screen.findByRole('button', { name: 'Export CSV' }));

    expect(api.downloadExposures).toHaveBeenCalledWith('t1', expect.objectContaining({ state: 'partial' }));
  });

  it('offers no export to a viewer, whose role may not take data out (docs/07)', async () => {
    renderPage();
    check('CVE-2026-1234');

    expect(await screen.findByText('4 installations in scope: 2 decided, 2 still missing information.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Export CSV' })).toBeNull();
  });

  it('opens straight from a link and says plainly when the vulnerability is unknown', async () => {
    window.history.replaceState(null, '', '/vulnerabilities?vulnerabilityId=CVE-2099-0001');
    renderPage(client({ listExposures: vi.fn(() => Promise.reject(new ApiError(400, 'Bad request'))) }));

    expect((await screen.findByRole('alert')).textContent).toMatch(/not known to your organisation/);
  });
});
