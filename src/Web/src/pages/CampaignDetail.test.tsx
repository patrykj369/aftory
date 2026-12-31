// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Campaign, CampaignDetail as Detail, CampaignTask } from '../api/campaigns';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { ExposureRow } from '../api/impact';
import { I18nProvider } from '../i18n/I18nProvider';
import { CampaignDetail, type CampaignClient } from './CampaignDetail';

afterEach(() => {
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

const row = (externalId: string, over: Partial<ExposureRow> = {}): ExposureRow => ({
  installationId: `i-${externalId}`,
  installationExternalId: externalId,
  customer: { id: 'c1', name: 'Hospital North' },
  product: { id: 'p1', name: 'Lab App' },
  environment: 'production',
  state: 'partial',
  reason: 'topology_unconfirmed',
  validUntil: null,
  nodesInScope: 2,
  gaps: 1,
  topologyState: 'unconfirmed',
  inputObservationIds: [],
  ...over,
});

const task = (over: Partial<CampaignTask> = {}): CampaignTask => ({
  id: 'task-1',
  campaignId: 'c1',
  installationId: 'i-inst-1',
  type: 'update',
  title: 'Install b102',
  ownerRef: 'field-team',
  dueAt: null,
  status: 'open',
  result: null,
  createdAt: '2026-12-02T10:00:00Z',
  updatedAt: '2026-12-02T10:00:00Z',
  completedAt: null,
  ...over,
});

const detail = (over: Partial<Detail> = {}): Detail => ({
  campaign: campaign({ scopeRevision: 2 }),
  targetRelease: null,
  targetCandidates: [],
  totals: {
    affected: 1,
    conflict: 0,
    partial: 1,
    unknown: 0,
    stale: 0,
    pending: 0,
    fixed: 0,
    not_affected: 0,
  },
  installations: [
    {
      exposure: row('inst-1', { state: 'affected', reason: 'node_affected' }),
      inclusionReason: 'initial_scope',
      includedInRevision: 1,
      includedAt: '',
      targetRelease: null,
    },
    {
      exposure: row('inst-2'),
      inclusionReason: 'added_by_user',
      includedInRevision: 2,
      includedAt: '',
      targetRelease: null,
    },
  ],
  excluded: [
    {
      installationId: 'i-old',
      installationExternalId: 'inst-old',
      reason: 'Test system',
      excludedAt: '2026-12-02T11:00:00Z',
    },
  ],
  newInstallations: [row('inst-new', { state: 'unknown', reason: 'no_nodes_in_scope' })],
  tasks: [task()],
  algorithm: 'installation-aggregation-v1',
  policyRevision: 1,
  evaluatedAt: '2026-12-02T12:00:00Z',
  closure: {
    result: null,
    reviewRequired: false,
    verified: 0,
    excepted: 0,
    blocking: [],
    newInstallationIds: [],
  },
  exceptions: [],
  ...over,
});

function client(over: Partial<CampaignClient> = {}): CampaignClient {
  return {
    getCampaign: vi.fn(() => Promise.resolve(detail())),
    updateCampaign: vi.fn(() => Promise.resolve(detail())),
    changeScope: vi.fn(() => Promise.resolve(detail({ newInstallations: [] }))),
    createTask: vi.fn(() => Promise.resolve(task({ id: 'task-2' }))),
    setInstallationTargets: vi.fn(() => Promise.resolve(detail())),
    updateTask: vi.fn(() => Promise.resolve(task({ status: 'done' }))),
    closeCampaign: vi.fn(() => Promise.resolve(detail())),
    reopenCampaign: vi.fn(() => Promise.resolve(detail())),
    statusHistory: vi.fn(() => Promise.resolve({ items: [] })),
    grantException: vi.fn(() => Promise.reject(new Error('unused'))),
    revokeException: vi.fn(() => Promise.reject(new Error('unused'))),
    listCommunications: vi.fn(() => Promise.resolve({ items: [] })),
    listReports: vi.fn(() => Promise.resolve({ items: [] })),
    createReport: vi.fn(() => Promise.reject(new Error('unused'))),
    downloadReport: vi.fn(() => Promise.resolve()),
    recordCommunication: vi.fn(() => Promise.reject(new Error('unused'))),
    ...over,
  };
}

const renderPage = (roles: Role[], api = client(), tab = '') => {
  window.history.replaceState(null, '', `/campaigns/c1${tab && `?tab=${tab}`}`);
  render(
    <I18nProvider initialLocale="en">
      <CampaignDetail tenant={tenant(roles)} campaignId="c1" client={api} />
    </I18nProvider>,
  );
  return api;
};

describe('CampaignDetail', () => {
  it('offers only releases that may be the target and says what to do when there is none', async () => {
    renderPage(['security-manager']);
    fireEvent.click(await screen.findByRole('button', { name: 'Choose' }));
    expect(await screen.findByText(/First assess the release with the fix/)).toBeTruthy();
    cleanup();

    const fixed = { id: 'r2', externalId: 'lab-app-b102', versionLabel: '1.4.1' };
    const api = renderPage(
      ['security-manager'],
      client({
        getCampaign: vi.fn(() => Promise.resolve(detail({ targetCandidates: [fixed] }))),
      }),
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Choose' }));
    const select = await screen.findByRole('combobox', { name: 'Release with the fix' });
    expect([...select.querySelectorAll('option')].map((o) => o.textContent)).toEqual(['Not chosen yet', 'lab-app-b102 (1.4.1)']);
    fireEvent.change(select, { target: { value: 'r2' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save target' }));
    await waitFor(() =>
      expect(api.updateCampaign).toHaveBeenCalledWith('t1', expect.any(String), {
        targetReleaseId: 'r2',
      }),
    );
  });

  it('puts the target of one installation before the one of the campaign, and lets a person set and clear it', async () => {
    const [b102, b200] = [
      { id: 'r2', externalId: 'lab-app-b102', versionLabel: '1.4.1' },
      { id: 'r3', externalId: 'lab-app-b200', versionLabel: '2.0' },
    ];
    const base = detail();
    const installations = base.installations.map((r) => (r.exposure.installationExternalId === 'inst-1' ? { ...r, targetRelease: b200 } : r));
    const api = renderPage(
      ['operator'],
      client({ getCampaign: vi.fn(() => Promise.resolve(detail({ installations, targetRelease: b102, targetCandidates: [b102, b200] }))) }),
    );
    expect(await screen.findByText(/lab-app-b200/, { selector: 'td *, td' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Change' }));
    fireEvent.click(await screen.findByRole('button', { name: 'As the campaign: inst-1' }));
    await waitFor(() => expect(api.setInstallationTargets).toHaveBeenCalledWith('t1', expect.any(String), [installations[0]?.exposure.installationId], ''));
  });

  it('shows a large scope twenty at a time and finds one installation in it', async () => {
    const included = Array.from({ length: 60 }, (_, i) => ({
      exposure: row(`inst-${i}`, { installationId: `id-${i}`, customer: { ...row('x').customer, name: `Customer ${i}` } }),
      inclusionReason: 'initial_scope' as const,
      includedInRevision: 1,
      includedAt: '',
      targetRelease: null,
    }));
    renderPage(['viewer'], client({ getCampaign: vi.fn(() => Promise.resolve(detail({ installations: included, newInstallations: [], tasks: [] }))) }));
    const scope = await screen.findByRole('region', { name: 'Installations in scope' });
    expect(within(scope).getAllByRole('row')).toHaveLength(21);
    fireEvent.click(within(scope).getByRole('button', { name: 'Show more' }));
    expect(within(scope).getAllByRole('row')).toHaveLength(41);
    fireEvent.change(within(scope).getByRole('searchbox'), { target: { value: 'customer 57' } });
    await waitFor(() => expect(within(scope).getAllByRole('row')).toHaveLength(2));
    expect(within(scope).getByRole('link', { name: 'inst-57' })).toBeTruthy();
  });

  it('shows every installation once with its state, the reason and what comes next; viewers change nothing', async () => {
    renderPage(['viewer']);

    expect(await screen.findByRole('heading', { name: 'GHSA-5crp-9r3c-p9vr in Lab App' })).toBeTruthy();
    const scope = screen.getByRole('region', { name: 'Installations in scope' });
    const rows = within(scope).getAllByRole('row').slice(1);
    expect(rows.map((r) => within(r).getByRole('link').textContent)).toEqual(['inst-1', 'inst-2']);
    expect(within(rows[0] as HTMLElement).getByText('Affected')).toBeTruthy();
    expect(within(rows[0] as HTMLElement).getByText('Choose the release with the fix')).toBeTruthy();
    // Undecided states read as one, with the reason of this installation beside it.
    expect(within(rows[1] as HTMLElement).getByText('Needs verification')).toBeTruthy();
    expect(within(rows[1] as HTMLElement).getByText('Nobody has confirmed the server list.')).toBeTruthy();
    expect(within(rows[1] as HTMLElement).getByText('Confirm the server list')).toBeTruthy();
    expect(
      screen.getByText('Installations of this product that are not yet part of the campaign: 1. Include them or exclude them with a reason.'),
    ).toBeTruthy();
    expect(screen.getByText('Test system')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Include' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Choose' })).toBeNull();
    cleanup();

    renderPage(['viewer'], client(), 'tasks');
    const taskItem = (await screen.findByText('Install b102')).closest('li') as HTMLElement;
    expect(within(taskItem).getByText('inst-1 · field-team')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Finish' })).toBeNull();
  });

  it('names the installations where the library was seen loaded, and says nothing on the others (PSCP-166)', async () => {
    const use = (state: 'loaded' | 'not_seen', reason: string) => ({ state, reason, watchedDays: 9, seenAt: '2026-12-01T10:00:00Z', observationId: 'o-1' });
    const scoped = (exposure: ExposureRow) => ({
      exposure,
      inclusionReason: 'initial_scope' as const,
      includedInRevision: 1,
      includedAt: '',
      targetRelease: null,
    });
    const installations = [
      scoped(row('inst-1', { state: 'affected', reason: 'node_affected', libraryUse: use('loaded', 'seen_loaded') })),
      scoped(row('inst-2', { state: 'affected', reason: 'node_affected', libraryUse: use('not_seen', 'not_seen_loaded') })),
    ];
    renderPage(['viewer'], client({ getCampaign: vi.fn(() => Promise.resolve(detail({ installations, newInstallations: [], tasks: [] }))) }));

    const first = within((await screen.findByText('inst-1')).closest('tr') as HTMLElement);
    expect(first.getByText('Loaded')).toBeTruthy();
    expect(first.getByRole('link', { name: /Measurement of/ }).getAttribute('href')).toBe('/evidence/o-1');
    expect(within(screen.getByText('inst-2').closest('tr') as HTMLElement).queryByText(/Not loaded/)).toBeNull();
  });

  it('counts each group, filters by it and hides nothing in the full list', async () => {
    renderPage(['viewer']);
    const scope = await screen.findByRole('region', { name: 'Installations in scope' });
    const filters = within(scope).getByRole('group', { name: 'Show installations' });
    expect(
      within(filters)
        .getAllByRole('button')
        .map((b) => b.textContent),
    ).toEqual(['1Affected', '1Needs verification', '0Fixed', '2All']);
    fireEvent.click(within(filters).getByRole('button', { name: /Needs verification/ }));
    expect(within(scope).queryByRole('link', { name: 'inst-1' })).toBeNull();
    expect(within(scope).getByRole('link', { name: 'inst-2' })).toBeTruthy();
    fireEvent.click(within(filters).getByRole('button', { name: /Fixed/ }));
    expect(within(scope).getByText('No installation matches this filter.')).toBeTruthy();
  });

  it('says what to install, or that an exception holds, instead of a step', async () => {
    const target = { id: 'r2', externalId: 'lab-app-b102', versionLabel: '1.4.1' };
    const exception = {
      id: 'x1',
      installationId: 'i-inst-2',
      reason: 'Isolated',
      expiresAt: '2027-02-12T12:00:00Z',
      inForce: true,
      grantedAt: '',
      grantedBy: null,
      revokedAt: null,
      revocationReason: null,
    };
    renderPage(['viewer'], client({ getCampaign: vi.fn(() => Promise.resolve(detail({ targetRelease: target, exceptions: [exception] }))) }));
    expect(await screen.findByText('Install lab-app-b102')).toBeTruthy();
    expect(screen.getByText('Nothing, exception until 12 Feb 2027')).toBeTruthy();
  });

  it('starts the next step from the row: a task filled in for the installation, or the place where the data come from', async () => {
    const target = { id: 'r2', externalId: 'lab-app-b102', versionLabel: '1.4.1' };
    const api = client({ getCampaign: vi.fn(() => Promise.resolve(detail({ targetRelease: target, tasks: [] }))) });
    renderPage(['operator'], api);
    expect(await screen.findByRole('link', { name: 'Open the server list: inst-2' })).toBeTruthy();
    fireEvent.click(screen.getByRole('link', { name: 'Add a task: inst-1' }));
    expect(await screen.findByDisplayValue('Install lab-app-b102')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Add task' }));
    await vi.waitFor(() =>
      expect(api.createTask).toHaveBeenCalledWith('t1', campaign().id, { type: 'update', title: 'Install lab-app-b102', installationId: 'i-inst-1' }),
    );
    cleanup();
    renderPage(['viewer'], api);
    await screen.findByText('Install lab-app-b102');
    expect(screen.queryByRole('link', { name: /Add a task/ })).toBeNull();
  });

  it('gives every part of the campaign its own address and counts what is open', async () => {
    renderPage(['viewer']);
    const nav = await screen.findByRole('navigation', { name: campaign().title });
    expect(
      within(nav)
        .getAllByRole('link')
        .map((a) => [a.textContent, a.getAttribute('href')?.split('?')[1]]),
    ).toEqual([
      ['Installations', undefined],
      ['Strategies', 'tab=strategies'],
      ['Gap planner', 'tab=plan'],
      ['Tasks (1)', 'tab=tasks'],
      ['Communication', 'tab=communication'],
      ['Exceptions', 'tab=exceptions'],
      ['Reports', 'tab=reports'],
    ]);
    fireEvent.click(within(nav).getByRole('link', { name: 'Exceptions' }));
    expect(await screen.findByText('No exceptions.')).toBeTruthy();
    expect(screen.queryByRole('region', { name: 'Installations in scope' })).toBeNull();
  });

  it('includes a new installation at the shown revision and excludes one only with a reason', async () => {
    const api = renderPage(['operator']);
    const section = (await screen.findByRole('heading', { name: 'New installations' })).closest('section') as HTMLElement;

    fireEvent.click(within(section).getByRole('button', { name: 'Include' }));
    await vi.waitFor(() => expect(api.changeScope).toHaveBeenCalledWith('t1', campaign().id, 'include', 2, ['i-inst-new'], undefined));
    await vi.waitFor(() => expect(screen.queryByRole('heading', { name: 'New installations' })).toBeNull());

    const scope = screen.getByRole('heading', { name: 'Installations in scope' }).closest('section') as HTMLElement;
    const row2 = within(scope).getByRole('link', { name: 'inst-2' }).closest('tr') as HTMLElement;
    fireEvent.click(within(row2).getByRole('button', { name: 'Exclude' }));
    const confirm = within(row2).getByRole('button', {
      name: 'Exclude',
    }) as HTMLButtonElement;
    expect(confirm.disabled).toBe(true);
    fireEvent.change(within(row2).getByLabelText('Why does it leave the campaign?'), { target: { value: 'Rebuilt from the fixed image' } });
    fireEvent.click(confirm);
    await vi.waitFor(() => expect(api.changeScope).toHaveBeenLastCalledWith('t1', campaign().id, 'exclude', 2, ['i-inst-2'], 'Rebuilt from the fixed image'));
  });

  it('reloads when the scope changed meanwhile', async () => {
    const api = renderPage(
      ['operator'],
      client({
        changeScope: vi.fn(() => Promise.reject(new ApiError(409, 'stale'))),
      }),
    );
    const section = (await screen.findByRole('heading', { name: 'New installations' })).closest('section') as HTMLElement;

    fireEvent.click(within(section).getByRole('button', { name: 'Include' }));

    expect((await screen.findByRole('alert')).textContent).toBe('Someone changed the scope meanwhile. The view is refreshed; try again.');
    await vi.waitFor(() => expect(api.getCampaign).toHaveBeenCalledTimes(2));
  });

  it('finishes a task only with a result', async () => {
    const api = renderPage(['security-manager'], client(), 'tasks');
    fireEvent.click(await screen.findByRole('button', { name: 'Finish' }));

    const save = screen.getByRole('button', {
      name: 'Save',
    }) as HTMLButtonElement;
    expect(save.disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('What happened?'), {
      target: { value: 'Installed in the maintenance window.' },
    });
    fireEvent.click(save);

    await vi.waitFor(() =>
      expect(api.updateTask).toHaveBeenCalledWith('t1', 'task-1', {
        status: 'done',
        result: 'Installed in the maintenance window.',
      }),
    );
    await vi.waitFor(() => expect(api.getCampaign).toHaveBeenCalledTimes(2));
  });
});
