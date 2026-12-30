// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { ExposureFilter, ExposurePage, ExposureRow } from '../api/impact';
import { I18nProvider } from '../i18n/I18nProvider';
import type { KnownVulnerabilities, KnownVulnerability } from '../api/vulnerabilities';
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
  concerned: {
    scope: 4,
    totals: { affected: 1, conflict: 0, partial: 2, unknown: 0, stale: 0, pending: 0, fixed: 1, not_affected: 0 },
    products: [{ id: 'p1', name: 'Billing' }],
  },
  others: { scope: 0, totals: {}, products: [] },
  items,
  page: { total: items.length, nextCursor: null },
  algorithm: 'installation-aggregation-v1',
  policyRevision: 2,
  evaluatedAt: '2026-12-02T10:00:00Z',
  ...over,
});

const known = (vulnerabilityId: string, over: Partial<KnownVulnerability> = {}): KnownVulnerability => ({
  vulnerabilityId,
  severity: 'high',
  products: [{ id: 'p1', name: 'Lab App' }],
  releases: 3,
  toAssess: 0,
  affected: 2,
  fixed: 1,
  notAffected: 0,
  lastReportedAt: '2026-12-02T10:00:00Z',
  exploitation: null,
  openCampaigns: [],
  ...over,
});

const knownPage = (items: KnownVulnerability[], over: Partial<KnownVulnerabilities> = {}): KnownVulnerabilities => ({
  items,
  page: { total: items.length, nextCursor: null },
  all: items.length,
  toAssess: items.filter((i) => i.toAssess > 0).length,
  exploitSources: { kev: null, epss: null },
  ...over,
});

function client(over: Partial<VulnerabilitiesClient> = {}): VulnerabilitiesClient {
  return {
    getVulnerabilityIdentity: vi.fn(() => Promise.reject(new Error('not asked for'))),
    confirmVulnerabilityIdentity: vi.fn(),
    revokeVulnerabilityIdentity: vi.fn(),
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
    listVulnerabilities: vi.fn(() => Promise.resolve(knownPage([]))),
    listProducts: vi.fn(() => Promise.resolve({ items: [], page: { total: 0, nextCursor: null } })),
    listCustomers: vi.fn(() => Promise.resolve({ items: [], page: { total: 0, nextCursor: null } })),
    ...over,
  };
}

const renderPage = (api = client()) => {
  render(
    <I18nProvider initialLocale="en">
      <Vulnerabilities tenant={tenant} client={api} />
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

    expect(await screen.findByText('Installations of Billing: 4. Verified: 2, needing verification: 2.')).toBeTruthy();
    const undecided = screen.getByRole('group', { name: 'Needs verification' });
    expect(within(undecided).getByRole('button', { name: /2\s*Server list not confirmed/ })).toBeTruthy();
    expect(within(screen.getByRole('group', { name: 'Verified' })).getByRole('button', { name: /1\s*Affected/ })).toBeTruthy();
    const row2 = screen.getByText('inst-2').closest('tr');
    expect(row2 && within(row2).getByText('Nobody has confirmed the server list.')).toBeTruthy();
    expect(window.location.search).toBe('?vulnerabilityId=CVE-2026-1234');
  });

  it('puts installations of the products concerned first and counts the rest in one line, a click away', async () => {
    const others = { scope: 21, totals: { unknown: 21 }, products: [{ id: 'p2', name: 'Desk' }] };
    const listExposures = vi.fn((_: string, f: ExposureFilter) =>
      Promise.resolve(pageOf([row(f.concerned ? 'inst-1' : 'inst-9', f.concerned ? {} : { state: 'unknown' })], { scope: 25, others })),
    );
    renderPage(client({ listExposures }));
    check('CVE-2026-1234');
    expect(await screen.findByText(/Other installations: 21\. Nothing is recorded .* does not mean they are safe/)).toBeTruthy();
    expect(screen.getByText('inst-1')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Show them' }));
    expect(await screen.findByText('inst-9')).toBeTruthy();
    expect(screen.getByText('Installations in scope: 21. Verified: 0, needing verification: 21.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Back to the installations it concerns' }));
    expect(await screen.findByText('inst-1')).toBeTruthy();
  });

  it('shows every installation when nothing is recorded for any product', async () => {
    const none = { scope: 0, totals: {}, products: [] };
    const listExposures = vi.fn((_: string, f: ExposureFilter) =>
      Promise.resolve(pageOf(f.concerned ? [] : [row('inst-9', { state: 'unknown' })], { scope: 1, totals: { unknown: 1 }, concerned: none })),
    );
    renderPage(client({ listExposures }));
    check('CVE-2026-1234');
    expect(await screen.findByText('inst-9')).toBeTruthy();
    expect(screen.getByText(/Nothing is recorded about this vulnerability for any/)).toBeTruthy();
  });

  it('says where the library runs, filters by it and links the measurement that shows it (PSCP-166)', async () => {
    const loaded = { state: 'loaded' as const, reason: 'seen_loaded', watchedDays: 3, seenAt: '2026-12-01T10:00:00Z', observationId: 'o-9' };
    const notSeen = { state: 'not_seen' as const, reason: 'not_seen_loaded', watchedDays: 12, seenAt: null, observationId: null };
    const summary = {
      libraries: ['Newtonsoft.Json 12.0.3'],
      totals: { loaded: 1, unknown: 0, too_early: 0, not_seen: 1 },
      loadedCustomers: 1,
      enoughDays: 7,
      algorithm: 'library-use-v1',
    };
    const page = pageOf([row('inst-1', { libraryUse: loaded }), row('inst-2', { libraryUse: notSeen }), row('inst-3', { state: 'fixed', libraryUse: null })], {
      libraryUse: summary,
    });
    const api = renderPage(client({ listExposures: vi.fn(() => Promise.resolve(page)) }));
    check('CVE-2026-1234');

    const use = await screen.findByRole('group', { name: 'Does the library run at customers?' });
    expect(within(use).getByText('Newtonsoft.Json 12.0.3')).toBeTruthy();
    expect(within(use).queryByRole('button', { name: /Not known/ })).toBeNull();
    const cells = (name: string) => within(screen.getByText(name).closest('tr') as HTMLElement);
    expect(
      cells('inst-1')
        .getByRole('link', { name: /Measurement of/ })
        .getAttribute('href'),
    ).toBe('/evidence/o-9');
    expect(cells('inst-2').getByText('No measurement shows it. Days watched: 12.')).toBeTruthy();
    // Not loaded is no good news: the installation is still affected, and the text says so.
    expect(cells('inst-2').getByText('Affected')).toBeTruthy();
    expect(within(use).getByText(/does not mean safe/)).toBeTruthy();

    fireEvent.click(within(use).getByRole('button', { name: /1\s*Loaded/ }));
    await vi.waitFor(() => expect(vi.mocked(api.listExposures).mock.lastCall?.[1]).toMatchObject({ libraryUse: 'loaded', concerned: true }));
  });

  it('filters by state through the totals and exports exactly that filter', async () => {
    const api = renderPage();
    check('CVE-2026-1234');

    fireEvent.click(await screen.findByRole('button', { name: /2\s*Server list not confirmed/ }));
    await vi.waitFor(() => expect(api.listExposures).toHaveBeenCalledTimes(2));
    expect(vi.mocked(api.listExposures).mock.calls.at(1)?.[1]).toMatchObject({ vulnerabilityId: 'CVE-2026-1234', state: 'partial' });
    fireEvent.click(await screen.findByRole('button', { name: 'Export CSV' }));

    expect(api.downloadExposures).toHaveBeenCalledWith('t1', expect.objectContaining({ state: 'partial' }));
  });

  it('opens straight from a link and says plainly when the vulnerability is unknown', async () => {
    window.history.replaceState(null, '', '/vulnerabilities?vulnerabilityId=CVE-2099-0001');
    renderPage(client({ listExposures: vi.fn(() => Promise.reject(new ApiError(400, 'Bad request'))) }));

    expect((await screen.findByRole('alert')).textContent).toMatch(/not in Aftory yet/);
  });
});

describe('Known vulnerabilities (PSCP-119)', () => {
  it('lists what is known before anyone types, and a row opens its installations', async () => {
    const api = client({
      listVulnerabilities: vi.fn(() =>
        Promise.resolve(
          knownPage([
            known('CVE-2026-0001', { toAssess: 2, affected: 0, fixed: 1 }),
            known('CVE-2026-1234', { openCampaigns: [{ id: 'c9', name: 'Fix the parser' }] }),
          ]),
        ),
      ),
    });
    renderPage(api);
    const first = (await screen.findByRole('link', { name: 'CVE-2026-0001' })).closest('tr') as HTMLElement;
    expect(within(first).getByText('To assess: 2 of 3')).toBeTruthy();
    expect(within(first).getByText('fixed: 1')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'To assess (1)' })).toBeTruthy();
    const second = screen.getByRole('link', { name: 'CVE-2026-1234' }).closest('tr') as HTMLElement;
    expect(within(second).getByText('All assessed (3)')).toBeTruthy();
    expect(within(second).getByRole('link', { name: 'Fix the parser' }).getAttribute('href')).toBe('/campaigns/c9');
    expect(api.listExposures).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('link', { name: 'CVE-2026-1234' }));
    expect(await screen.findByRole('link', { name: 'inst-1' })).toBeTruthy();
    expect(window.location.search).toBe('?vulnerabilityId=CVE-2026-1234');
    expect((screen.getByLabelText('Vulnerability') as HTMLInputElement).value).toBe('CVE-2026-1234');
    expect(screen.queryByRole('heading', { name: 'Known vulnerabilities' })).toBeNull();
  });

  it('filters by what is typed and by the switch, and says when nothing is known', async () => {
    const list = vi.fn(() => Promise.resolve(knownPage([])));
    renderPage(client({ listVulnerabilities: list }));
    expect(await screen.findByText(/No vulnerability is known yet/)).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Vulnerability'), { target: { value: 'cve-2026' } });
    fireEvent.click(screen.getByRole('button', { name: /^To assess/ }));
    await vi.waitFor(() =>
      expect(list).toHaveBeenLastCalledWith(
        't1',
        expect.objectContaining({ filter: 'to_assess', productId: '', q: 'cve-2026' }),
        null,
        expect.any(AbortSignal),
      ),
    );
  });

  it('narrows by severity and by known exploitation and sorts by a heading, all in the address', async () => {
    const list = vi.fn(() => Promise.resolve(knownPage([known('CVE-2026-1234', {})])));
    window.history.replaceState(null, '', '/vulnerabilities?exploited=true&q=log4j');
    renderPage(client({ listVulnerabilities: list }));
    await screen.findByRole('link', { name: 'CVE-2026-1234' });
    expect(list).toHaveBeenLastCalledWith('t1', expect.objectContaining({ filter: 'all', exploited: true, q: 'log4j' }), null, expect.any(AbortSignal));
    fireEvent.change(screen.getByRole('combobox', { name: 'Severity' }), { target: { value: 'critical' } });
    fireEvent.click(screen.getByRole('button', { name: /^Last reported/ }));
    await vi.waitFor(() =>
      expect(list).toHaveBeenLastCalledWith(
        't1',
        expect.objectContaining({ severity: 'critical', sort: 'last_reported', desc: false }),
        null,
        expect.any(AbortSignal),
      ),
    );
    expect(window.location.search).toBe('?exploited=true&q=log4j&severity=critical&sort=last_reported');
    fireEvent.click(screen.getByRole('button', { name: 'Show all' }));
    expect(window.location.search).toBe('?q=log4j&sort=last_reported');
    window.history.replaceState(null, '', '/vulnerabilities');
  });

  it('names the other identifier of a vulnerability in the list and above the impact', async () => {
    const linked = [{ vulnerabilityId: 'GHSA-5crp-9r3c-p9vr', assessedReleases: 2 }];
    const c = client({
      listVulnerabilities: vi.fn(() => Promise.resolve(knownPage([known('CVE-2026-1234', { linked })]))),
      listExposures: vi.fn(() => Promise.resolve(pageOf([row('inst-1')], { linked }))),
    });
    const view = (
      <I18nProvider initialLocale="en">
        <Vulnerabilities tenant={tenant} client={c} />
      </I18nProvider>
    );
    render(view);
    const link = await screen.findByRole('link', { name: 'GHSA-5crp-9r3c-p9vr' });
    expect(link.getAttribute('href')).toBe('/vulnerabilities?vulnerabilityId=GHSA-5crp-9r3c-p9vr');
    expect(link.parentElement?.textContent).toContain('2');

    cleanup();
    window.history.replaceState(null, '', '/vulnerabilities?vulnerabilityId=CVE-2026-1234');
    render(view);
    expect(await screen.findByText(/counts each identifier on its own/)).toBeTruthy();
  });
});
