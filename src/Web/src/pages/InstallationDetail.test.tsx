// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Membership } from '../api/identity';
import { ApiError } from '../api/client';
import type { Release } from '../api/products';
import type { DeclaredVersion, Installation, InstallationExposure, InstalledNode, NodeEvidence, Topology } from '../api/installedBase';
import { I18nProvider } from '../i18n/I18nProvider';
import { InstallationDetail } from './InstallationDetail';

afterEach(cleanup);

function rowOf(el: HTMLElement | undefined): HTMLElement {
  const row = el?.closest('tr');
  if (!row) throw new Error('not in a table row');
  return row;
}

function paragraphOf(el: HTMLElement): HTMLElement {
  const p = el.closest('p');
  if (!p) throw new Error('not in a paragraph');
  return p;
}

const tenant = (roles: Membership['roles']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const topology = (over: Partial<Topology> = {}): Topology => ({
  state: 'incomplete',
  blocksFixConfirmation: true,
  revision: 1,
  confirmedAt: '2026-11-30T08:00:00Z',
  validUntil: null,
  source: 'customer-confirmation',
  missingNodeExternalIds: ['srv-03'],
  ...over,
});

const installation = (over: Partial<Installation> = {}): Installation => ({
  id: 'i1',
  externalId: 'inst-north-prod',
  customerId: 'c1',
  customerExternalId: 'cust-north',
  customerName: 'Hospital North',
  productId: 'p1',
  productExternalId: 'lab-app',
  productName: 'Lab App',
  environment: 'production',
  processOwnerRef: 'it-ops',
  channel: null,
  status: 'active',
  inScope: true,
  createdAt: '2026-11-01T10:00:00Z',
  statusChangedAt: '2026-11-01T10:00:00Z',
  nodesInScope: 3,
  topology: topology(),
  ...over,
});

const node = (externalId: string, over: Partial<InstalledNode> = {}): InstalledNode => ({
  id: `n-${externalId}`,
  externalId,
  installationId: 'i1',
  nodeType: 'server',
  role: 'app',
  status: 'active',
  inScope: true,
  createdAt: '2026-11-01T10:00:00Z',
  statusChangedAt: '2026-11-01T10:00:00Z',
  ...over,
});

const evidence = (nodeId: string, over: Partial<NodeEvidence> = {}): NodeEvidence => ({
  nodeId,
  installationId: 'i1',
  state: 'verified_observation',
  release: { id: 'r1', externalId: 'b101', versionLabel: '4.2.1' },
  validUntil: '2026-12-03T10:00:00Z',
  reasons: ['current_verified_observation'],
  inputObservationIds: ['o1'],
  algorithm: 'node-engine-v1',
  policyRevision: 1,
  evaluatedAt: '2026-12-02T10:00:00Z',
  ...over,
});

const exposure = (): InstallationExposure => ({
  installationId: 'i1',
  installationExternalId: 'inst-1',
  vulnerabilityId: 'CVE-2026-1234',
  state: 'affected',
  reason: 'node_affected',
  validUntil: null,
  topology: { state: 'incomplete', missingNodeExternalIds: ['srv-03'] },
  nodes: [
    {
      nodeId: 'n-srv-01',
      externalId: 'srv-01',
      evidenceState: 'verified_observation',
      release: { id: 'r1', externalId: 'b101', versionLabel: '4.2.1' },
      state: 'affected',
      reason: 'assessment_affected',
      assessment: { id: 'a1', revision: 1, outcome: 'affected' },
      validUntil: '2026-12-03T10:00:00Z',
      inputObservationIds: ['o1'],
    },
    {
      nodeId: 'n-srv-03',
      externalId: 'srv-03',
      evidenceState: 'missing',
      release: null,
      state: 'unknown',
      reason: 'no_runtime_observation',
      assessment: null,
      validUntil: null,
      inputObservationIds: [],
    },
  ],
  gaps: [
    {
      id: 'g1',
      installationId: 'i1',
      installationExternalId: 'inst-1',
      nodeId: 'n-srv-03',
      nodeExternalId: 'srv-03',
      reason: 'runtime_observation_missing',
      resolution: 'measure_runtime',
      release: null,
    },
    {
      id: 'g2',
      installationId: 'i1',
      installationExternalId: 'inst-1',
      nodeId: 'n-srv-03',
      nodeExternalId: 'srv-03',
      reason: 'topology_incomplete',
      resolution: 'confirm_topology',
      release: null,
    },
  ],
  inputObservationIds: ['o1'],
  algorithm: 'installation-aggregation-v1',
  policyRevision: 2,
  evaluatedAt: '2026-12-02T10:00:00Z',
});

const page = <T,>(items: T[]) => Promise.resolve({ items, page: { total: items.length, nextCursor: null } });

function client(over: Partial<Parameters<typeof InstallationDetail>[0]['client']> = {}) {
  return {
    getInstallation: vi.fn(() => Promise.resolve(installation())),
    listNodes: vi.fn(() => page([node('srv-01'), node('srv-02'), node('srv-03'), node('srv-old', { status: 'decommissioned', inScope: false })])),
    listNodeEvidence: vi.fn(() =>
      Promise.resolve([
        evidence('n-srv-01'),
        evidence('n-srv-02', { state: 'invalidated', release: null, validUntil: null, reasons: ['change_after_observation'] }),
        evidence('n-srv-03', { state: 'missing', release: null, validUntil: null, reasons: ['no_runtime_observation'] }),
      ]),
    ),
    listDeclaredVersions: vi.fn(() => Promise.resolve<DeclaredVersion[]>([])),
    declareVersion: vi.fn(() => Promise.resolve({ declaration: null })),
    listReleases: vi.fn(() => page([{ id: 'r1', releaseExternalId: 'b101', versionLabel: '4.2.1' } as Release])),
    getInstallationExposure: vi.fn(() => Promise.resolve(exposure())),
    listTopology: vi.fn(() => Promise.resolve([])),
    installationHistory: vi.fn(() => page([])),
    createNode: vi.fn(() => Promise.resolve(node('srv-04'))),
    decommissionNode: vi.fn(() => Promise.resolve(node('srv-01', { status: 'withdrawal_pending' }))),
    updateNode: vi.fn(() => Promise.resolve(node('srv-01'))),
    updateInstallation: vi.fn(() => Promise.resolve(installation())),
    reinstateNode: vi.fn(() => Promise.resolve(node('srv-01'))),
    recordTopology: vi.fn(() =>
      Promise.resolve({
        id: 'o2',
        revision: 2,
        source: 'customer-confirmation' as const,
        confirmedAt: '',
        validUntil: null,
        note: null,
        recordedAt: '',
        nodeExternalIds: [],
      }),
    ),
    decommissionInstallation: vi.fn(() => Promise.resolve(installation({ status: 'decommissioned', inScope: false }))),
    reinstateInstallation: vi.fn(() => Promise.resolve(installation())),
    ...over,
  };
}

// The lifecycle panel has its own tests; here it stays loading so it adds nothing to the page.
const pending = () => new Promise<never>(() => undefined);
const lifecycle = {
  getLifecyclePolicy: pending,
  reviseLifecyclePolicy: pending,
  getProductLifecycle: pending,
  getInstallationLifecycle: pending,
  setInstallationChannel: pending,
  listInstallations: pending,
};
const fleet = { getInstallationFleet: pending };
const renderDetail = (roles: Membership['roles'], api = client()) => {
  render(
    <I18nProvider initialLocale="en">
      <InstallationDetail tenant={tenant(roles)} installationId="i1" client={api} lifecycle={lifecycle} fleet={fleet} />
    </I18nProvider>,
  );
  return api;
};

describe('InstallationDetail', () => {
  it('says what nobody has entered yet, and lets an operator fill it in later (PSCP-162)', async () => {
    const api = client();
    api.getInstallation = vi.fn(() =>
      Promise.resolve(installation({ processOwnerRef: null, nodesInScope: 0, topology: topology({ state: 'incomplete', revision: null }) })),
    );
    renderDetail(['operator'], api);
    const gaps = (await screen.findByText('Still to fill in')).parentElement as HTMLElement;
    expect(within(gaps).getByRole('link', { name: 'Add a server' }).getAttribute('href')).toBe('/installations/new?installationId=i1');
    fireEvent.click(within(gaps).getByRole('button', { name: 'Fill in' }));
    fireEvent.change(screen.getByLabelText('Environment'), { target: { value: 'test' } });
    fireEvent.change(screen.getByLabelText('Run by (optional)'), { target: { value: 'it-ops' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await screen.findByRole('button', { name: 'Edit details' });
    expect(api.updateInstallation).toHaveBeenCalledWith('t1', 'i1', { environment: 'test', processOwnerRef: 'it-ops' });
  });

  it('changes the type and role of a server', async () => {
    const api = renderDetail(['operator']);
    fireEvent.click(within(rowOf((await screen.findAllByText('srv-01'))[0])).getByRole('button', { name: /Edit/ }));
    const form = within(screen.getByRole('heading', { name: /^Edit server/ }).parentElement as HTMLElement);
    fireEvent.change(form.getByLabelText('Type'), { target: { value: 'vm' } });
    fireEvent.change(form.getByLabelText('Role (optional)'), { target: { value: '' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(api.updateNode).toHaveBeenCalledWith('t1', 'n-srv-01', { nodeType: 'vm', role: '' }));
  });

  it('shows a version given by hand as unconfirmed, and its vulnerabilities only where nothing is measured (PSCP-163)', async () => {
    const given = (over: Partial<DeclaredVersion>): DeclaredVersion => ({
      nodeId: 'n-srv-03',
      release: { id: 'r1', externalId: 'b101', versionLabel: '4.2.1' },
      version: null,
      installedOn: '2026-03-01',
      declaredAt: '2026-12-01T10:00:00Z',
      declaredBy: null,
      comparison: 'not_measured',
      affectedBy: ['CVE-2026-1', 'CVE-2026-2', 'CVE-2026-3', 'CVE-2026-4'],
      ...over,
    });
    const api = client({
      listDeclaredVersions: vi.fn(() => Promise.resolve([given({}), given({ nodeId: 'n-srv-01', comparison: 'different' })])),
    });
    renderDetail(['operator'], api);
    const unmeasured = rowOf((await screen.findByText(/Not confirmed by a measurement/)).closest('tr') as HTMLElement);
    expect(within(unmeasured).getByText('Not measured')).toBeTruthy();
    expect(within(unmeasured).getByText('May be affected')).toBeTruthy();
    expect(within(unmeasured).getByText(/and 1 more/)).toBeTruthy();
    const measured = rowOf(screen.getByText(/The measurement shows another version/).closest('tr') as HTMLElement);
    expect(within(measured).queryByText('May be affected')).toBeNull();

    fireEvent.click(within(unmeasured).getByRole('button', { name: /Change the entered version/ }));
    await screen.findByRole('option', { name: '4.2.1 (b101)' });
    expect((screen.getByLabelText('Installed on (optional)') as HTMLInputElement).value).toBe('2026-03-01');
    fireEvent.change(screen.getByLabelText('Version (optional)'), { target: { value: '' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(api.declareVersion).toHaveBeenCalledWith('t1', 'n-srv-03', {}));
  });

  it('offers no editing to a viewer', async () => {
    const api = client();
    api.getInstallation = vi.fn(() => Promise.resolve(installation({ processOwnerRef: null })));
    renderDetail(['viewer'], api);
    await screen.findByRole('button', { name: /./ }).catch(() => undefined);
    expect(screen.queryByText('Still to fill in')).toBeNull();
    expect(screen.queryByRole('button', { name: /^Edit/ })).toBeNull();
    expect(screen.queryByRole('button', { name: /Enter the version/ })).toBeNull();
  });

  it('says in words that an incomplete topology blocks fix confirmation and names the missing node', async () => {
    renderDetail(['viewer']);

    expect(await screen.findByText('Incomplete')).toBeTruthy();
    expect(screen.getByText(/Confirm them so that a fix can be confirmed/)).toBeTruthy();
    expect(within(paragraphOf(screen.getByText(/Not confirmed/))).getByText('srv-03')).toBeTruthy();
  });

  it('shows per node what the evidence says runs and why, in words', async () => {
    renderDetail(['viewer']);

    const verified = rowOf(await screen.findByText('Confirmed version'));
    expect(within(verified).getByText('srv-01')).toBeTruthy();
    expect(within(verified).getByText('b101 · 4.2.1')).toBeTruthy();
    expect(within(verified).getByText(/Valid until/)).toBeTruthy();
    expect(within(verified).queryByText(/A current measurement from a trusted source/)).toBeNull();

    const invalidated = rowOf(screen.getByText('Invalidated by a change'));
    expect(within(invalidated).getByText('srv-02')).toBeTruthy();
    expect(within(invalidated).getByText('A deployment or change came after the last measurement.')).toBeTruthy();

    const missing = rowOf(screen.getByText('Not measured'));
    expect(within(missing).getByText('srv-03')).toBeTruthy();
    expect(within(rowOf(screen.getByText('srv-old'))).getByText('—')).toBeTruthy();
  });

  it('checks the exposure to a vulnerability and lists every gap per node in words', async () => {
    const api = renderDetail(['viewer']);

    fireEvent.change(await screen.findByLabelText('Vulnerability'), { target: { value: ' CVE-2026-1234 ' } });
    fireEvent.click(screen.getByRole('button', { name: 'Check' }));

    expect(await screen.findByText('It runs an affected version.')).toBeTruthy();
    expect(api.getInstallationExposure).toHaveBeenCalledWith('t1', 'i1', 'CVE-2026-1234');
    const exposurePanel = within(screen.getByRole('region', { name: 'Is it affected?' }));
    expect(exposurePanel.getByText('No measurement from a trusted source.')).toBeTruthy();
    expect(exposurePanel.getByText('The server is not on the confirmed list.')).toBeTruthy();
    expect(exposurePanel.getAllByText(/Next:/)).toHaveLength(2);
    expect(exposurePanel.getByText('Measurements: 1, policy revision: 2, computed', { exact: false })).toBeTruthy();
  });

  it('says for the installation and each server whether the library was seen loaded (PSCP-166)', async () => {
    const e = exposure();
    const unknown = { state: 'unknown' as const, reason: 'not_watched', watchedDays: 0, seenAt: null, observationId: null };
    const loaded = { state: 'loaded' as const, reason: 'seen_loaded', watchedDays: 1, seenAt: '2026-12-01T10:00:00Z', observationId: 'o1' };
    e.nodes = e.nodes.map((n, i) => ({ ...n, libraryUse: i === 0 ? loaded : unknown }));
    renderDetail(['viewer'], client({ getInstallationExposure: vi.fn(() => Promise.resolve({ ...e, libraryUse: loaded, libraries: ['log4j-core 2.14.1'] })) }));
    fireEvent.change(await screen.findByLabelText('Vulnerability'), { target: { value: 'CVE-2026-1234' } });
    fireEvent.click(screen.getByRole('button', { name: 'Check' }));

    const use = within(await screen.findByRole('group', { name: 'Does the library run here?' }));
    expect(use.getByText('log4j-core 2.14.1')).toBeTruthy();
    expect(use.getByText('Loaded')).toBeTruthy();
    expect(screen.getByText('No measurement of this version says which files are loaded.')).toBeTruthy();
  });

  it('says plainly when the vulnerability is not known yet', async () => {
    renderDetail(['viewer'], client({ getInstallationExposure: vi.fn(() => Promise.reject(new ApiError(400, 'Bad request'))) }));

    fireEvent.change(await screen.findByLabelText('Vulnerability'), { target: { value: 'CVE-2099-0001' } });
    fireEvent.click(screen.getByRole('button', { name: 'Check' }));

    expect((await screen.findByRole('alert')).textContent).toMatch(/not in Aftory yet/);
  });

  it('shows no editing controls to a viewer', async () => {
    renderDetail(['viewer']);

    await screen.findByText('srv-01');
    expect(screen.queryByRole('button', { name: 'Confirm server list' })).toBeNull();
    expect(screen.queryByRole('button', { name: /Withdraw/ })).toBeNull();
    expect(screen.queryByRole('heading', { name: 'Add a server' })).toBeNull();
  });

  it('confirms the scope with every node in scope preselected, decommissioned ones left out', async () => {
    const api = renderDetail(['operator']);

    fireEvent.click(await screen.findByRole('button', { name: 'Confirm server list' }));
    const picks = screen.getByRole('group', { name: 'Servers confirmed' });
    expect(within(picks).queryByText('srv-old')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Record confirmation' }));

    await vi.waitFor(() => expect(api.recordTopology).toHaveBeenCalledTimes(1));
    const [, , input] = vi.mocked(api.recordTopology).mock.calls[0] as unknown as [
      string,
      string,
      { nodeExternalIds: string[]; source: string; confirmedAt: string },
    ];
    expect(input.nodeExternalIds).toEqual(['srv-01', 'srv-02', 'srv-03']);
    expect(input.source).toBe('customer-confirmation');
    expect(input.confirmedAt).toMatch(/Z$/);
    await vi.waitFor(() => expect(api.getInstallation).toHaveBeenCalledTimes(2));
  });

  it('without evidence a node withdrawal is only requested, with evidence it decommissions', async () => {
    const api = renderDetail(['operator']);
    const row = rowOf((await screen.findAllByText('srv-01'))[0]);

    fireEvent.click(within(row).getByRole('button', { name: /Withdraw/ }));
    fireEvent.change(screen.getByLabelText('Reason'), { target: { value: 'Switched off' } });
    expect(screen.getByRole('button', { name: 'Request withdrawal' })).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Evidence (optional)'), { target: { value: 'DP-2026-118' } });
    fireEvent.click(screen.getByRole('button', { name: 'Decommission' }));

    await vi.waitFor(() => expect(api.decommissionNode).toHaveBeenCalledWith('t1', 'n-srv-01', 'Switched off', 'DP-2026-118'));
  });

  it('explains that a pending withdrawal keeps the installation in scope', async () => {
    renderDetail(['operator'], client({ getInstallation: vi.fn(() => Promise.resolve(installation({ status: 'withdrawal_pending' }))) }));

    expect(await screen.findByText(/stays in campaign scope/)).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Add evidence' })).toBeTruthy();
  });

  it('keeps updates and history in tabs of their own, each with an address', async () => {
    renderDetail(['administrator']);

    const tabs = within(await screen.findByRole('navigation', { name: 'inst-north-prod' }));
    expect(tabs.getAllByRole('link').map((l) => l.getAttribute('href'))).toEqual([
      '/installations/i1',
      '/installations/i1?tab=issues',
      '/installations/i1?tab=updates',
      '/installations/i1?tab=environment',
      '/installations/i1?tab=history',
    ]);
    fireEvent.click(tabs.getByRole('link', { name: 'History' }));
    expect(await screen.findByRole('heading', { name: 'History' })).toBeTruthy();
    expect(screen.queryByText('srv-01')).toBeNull();
    window.history.replaceState(null, '', '/');
  });
});
