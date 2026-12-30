// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Fleet as FleetData, FleetQuery, FleetRow } from '../api/fleet';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { navigate } from '../router';
import { Installations, type InstallationsClient } from './Installations';
import { Versions } from './Versions';

afterEach(cleanup);
beforeEach(() => window.history.replaceState(null, '', '/installations'));

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] };
const b101 = { id: 'r1', releaseExternalId: 'lab-app-b101', versionLabel: '1.4.1' };
const b102 = { id: 'r2', releaseExternalId: 'lab-app-b102', versionLabel: '1.5.0' };

const must = <T,>(value: T | null | undefined): T => {
  if (value === null || value === undefined) throw new Error('missing element');
  return value;
};

const row = (over: Partial<FleetRow>): FleetRow => ({
  installationId: 'i1',
  installationExternalId: 'north-prod',
  customer: { id: 'c1', name: 'North' },
  product: { id: 'p1', name: 'Lab App' },
  channel: 'stable',
  freshness: 'fresh',
  consistency: 'rollout',
  supportState: 'supported',
  updateState: 'overdue',
  reasons: [],
  nodesInScope: 2,
  nodesFresh: 2,
  validUntil: null,
  lifecyclePolicyRevision: 3,
  updateDeadline: '2026-12-01T00:00:00Z',
  supportUntil: null,
  recommendedRelease: b102,
  environment: 'production',
  vulnerabilities: { state: 'affected', affected: ['CVE-2026-1', 'CVE-2026-2', 'CVE-2026-3'], undecided: [], toAssess: 0 },
  releases: [
    { release: b101, nodes: 1 },
    { release: b102, nodes: 1 },
  ],
  ...over,
});

const unknownRow = row({
  installationId: 'i2',
  installationExternalId: 'south-prod',
  customer: { id: 'c2', name: 'South' },
  freshness: 'missing',
  consistency: 'incomplete',
  supportState: 'unknown',
  updateState: 'unknown',
  nodesFresh: 0,
  updateDeadline: null,
  vulnerabilities: { state: 'undecided', affected: [], undecided: ['CVE-2026-1'], toAssess: 0 },
  releases: [],
});

const fleet = (over: Partial<FleetData>): FleetData => ({
  installations: 2,
  truncated: false,
  nodesInScope: 4,
  nodesFresh: 2,
  freshness: { fresh: 1, stale: 0, conflict: 0, unverified: 0, missing: 1 },
  consistency: { consistent: 0, rollout: 1, divergent: 0, incomplete: 1 },
  supportState: { supported: 1, eol: 0, unknown: 1 },
  updateState: { current: 0, allowed: 0, excepted: 0, update_due: 0, overdue: 1, unknown: 1 },
  vulnerabilities: {
    installations: { affected: 1, undecided: 1, to_assess: 0, none: 0 },
    customers: { affected: 1, undecided: 1, to_assess: 0, none: 0 },
    considered: 3,
    more: 0,
  },
  adoption: [
    {
      product: { id: 'p1', name: 'Lab App' },
      channel: 'stable',
      installations: 2,
      nodesInScope: 4,
      nodesKnown: 2,
      recommendedRelease: b102,
      updateDeadline: '2026-12-01T00:00:00Z',
      lifecyclePolicyRevision: 3,
      releases: [
        { release: b102, nodes: 1, installations: 1, supportState: 'supported', supportUntil: null, recommended: true },
        { release: b101, nodes: 1, installations: 1, supportState: 'eol', supportUntil: '2026-11-01T00:00:00Z', recommended: false },
      ],
    },
  ],
  backlog: 1,
  matching: 2,
  items: [row({}), unknownRow],
  nextCursor: null,
  algorithm: 'fleet-v1',
  evidencePolicyRevision: 0,
  evaluatedAt: '2026-12-08T10:00:00Z',
  ...over,
});

const client = (getFleet: (tenantId: string, q: FleetQuery) => Promise<FleetData>): InstallationsClient => ({
  getFleet: vi.fn(getFleet),
  listProducts: vi.fn().mockResolvedValue({ items: [], page: { total: 0, nextCursor: null } }),
  listCustomers: vi.fn().mockResolvedValue({ items: [], page: { total: 0, nextCursor: null } }),
  listInstallations: vi.fn().mockResolvedValue({ items: [], page: { total: 0, nextCursor: null } }),
});

const show = (c: InstallationsClient, locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <Installations tenant={tenant} client={c} />
    </I18nProvider>,
  );

describe('Installations', () => {
  it('counts the whole scope and says what runs where, with the most urgent first', async () => {
    const c = client(() => Promise.resolve(fleet({})));
    show(c);
    expect(await screen.findByText('Installations in scope: 2 · servers with current evidence: 2 of 4')).toBeTruthy();
    expect(screen.getByText(/3 vulnerabilities of your products taken into account\..*does not prove that no vulnerability exists/)).toBeTruthy();
    expect(c.getFleet).toHaveBeenCalledWith('t1', expect.objectContaining({ sort: 'urgency', limit: 20, vulnerabilities: true }), expect.anything());

    const list = must(screen.getByRole('heading', { name: /^Installations2/ }).closest('section'));
    const north = must(within(list).getByRole('link', { name: 'north-prod' }).closest('tr'));
    expect(within(north).getByRole('link', { name: '1.4.1' }).getAttribute('href')).toBe('/releases/r1');
    expect(within(north).getByText('recommended 1.5.0')).toBeTruthy();
    expect(within(north).getByText('Affected')).toBeTruthy();
    expect(within(north).getByRole('link', { name: 'CVE-2026-1' }).getAttribute('href')).toBe('/vulnerabilities?vulnerabilityId=CVE-2026-1');
    expect(within(north).getByText('and 1 more')).toBeTruthy();
    const south = must(within(list).getByRole('link', { name: 'south-prod' }).closest('tr'));
    expect(within(south).getByText('Not known')).toBeTruthy();
    expect(within(south).getByText('Needs verification')).toBeTruthy();
    // What is missing is named once, not in every column.
    expect(within(south).getByText('Needs a known version')).toBeTruthy();
    expect(within(south).queryByText(/recommended/)).toBeNull();
  });

  it('filters the list by a count, keeps it in the address and removes it again', async () => {
    const c = client((_, q) => Promise.resolve(q.update === 'unknown' ? fleet({ matching: 1, items: [unknownRow] }) : fleet({})));
    show(c, 'pl');
    const updates = must((await screen.findByRole('heading', { name: 'Aktualizacje' })).parentElement);
    fireEvent.click(within(updates).getByRole('button', { name: /Stan aktualizacji nieznany/ }));
    expect(await screen.findByRole('button', { name: /Aktualizacje: Stan aktualizacji nieznany/ })).toBeTruthy();
    expect(window.location.search).toBe('?update=unknown');
    expect(c.getFleet).toHaveBeenCalledWith('t1', expect.objectContaining({ update: 'unknown' }), expect.anything());
    // States with nothing behind them are not listed, so an empty filter never hides a gap.
    expect(within(updates).queryByRole('button', { name: /Zalecane wydanie|Recommended release/ })).toBeNull();
    expect(await screen.findByText(/Widać 1 z 2/)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: /Aktualizacje: Stan aktualizacji nieznany/ }));
    expect(window.location.search).toBe('');
  });

  it('searches, sorts by a heading and turns the order round, all in the address', async () => {
    const c = client(() => Promise.resolve(fleet({})));
    show(c);
    fireEvent.change(await screen.findByRole('searchbox'), { target: { value: ' north ' } });
    await waitFor(() => expect(c.getFleet).toHaveBeenCalledWith('t1', expect.objectContaining({ q: 'north' }), expect.anything()));
    const heading = () => screen.getByRole('columnheader', { name: /Customer/ });
    fireEvent.click(within(heading()).getByRole('button'));
    expect(heading().getAttribute('aria-sort')).toBe('ascending');
    fireEvent.click(within(heading()).getByRole('button'));
    expect(heading().getAttribute('aria-sort')).toBe('descending');
    expect(window.location.search).toBe('?q=north&sort=customer&desc=true');
    fireEvent.click(screen.getByRole('button', { name: /Needs an update/ }));
    await waitFor(() =>
      expect(c.getFleet).toHaveBeenCalledWith('t1', expect.objectContaining({ backlog: true, desc: true, sort: 'customer' }), expect.anything()),
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Show all' }));
    expect(window.location.search).toBe('?sort=customer&desc=true');
  });

  it('follows the address, also when it changes while the list is open', async () => {
    window.history.replaceState(null, '', '/installations?consistency=divergent&productId=p1');
    const c = client(() => Promise.resolve(fleet({ matching: 0, items: [] })));
    show(c);
    expect(await screen.findByText('No installation matches.')).toBeTruthy();
    expect(c.getFleet).toHaveBeenCalledWith('t1', expect.objectContaining({ consistency: 'divergent', productId: 'p1', limit: 20 }), expect.anything());
    act(() => navigate('/installations?support=eol'));
    await waitFor(() =>
      expect(c.getFleet).toHaveBeenLastCalledWith('t1', { support: 'eol', vulnerabilities: true, sort: 'urgency', limit: 20 }, expect.anything()),
    );
  });
});

describe('Versions', () => {
  it('keeps servers nobody measured in the adoption of releases', async () => {
    render(
      <I18nProvider initialLocale="en">
        <Versions tenant={tenant} client={client(() => Promise.resolve(fleet({})))} />
      </I18nProvider>,
    );
    const adoption = must((await screen.findByRole('heading', { name: 'By product and channel' })).closest('section'));
    expect(within(adoption).getByText('Recommended')).toBeTruthy();
    expect(within(adoption).getByText('End of support').className).toContain('tag--affected');
    expect(within(adoption).getByText('Not known')).toBeTruthy();
    expect(within(adoption).getAllByText('Servers: 1 · 25%')).toHaveLength(2);
    expect(within(adoption).getByText('Servers: 2 · 50%')).toBeTruthy();
  });
});
