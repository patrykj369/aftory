// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { EvidencePolicy, Observation, Source, SourceDetail as Detail, SourceHealth } from '../api/sources';
import { I18nProvider } from '../i18n/I18nProvider';
import { SourceDetail, type InstallationsClient, type SourceDetailClient } from './SourceDetail';
import { Sources, type SourcesClient } from './Sources';

afterEach(cleanup);

const tenant = (roles: Membership['roles']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const source = (over: Partial<Source> = {}): Source => ({
  id: 's1',
  name: 'Lab collector',
  type: 'collector',
  description: null,
  status: 'pending',
  allowedKinds: ['runtime', 'change'],
  createdAt: '2026-12-02T09:00:00Z',
  statusChangedAt: '2026-12-02T09:00:00Z',
  statusReason: null,
  lastSeenAt: null,
  trustRevision: 1,
  scopeEntries: 0,
  usableCredentials: 0,
  nodeIdentities: 0,
  ...over,
});

const policy: EvidencePolicy = {
  revision: 0,
  runtimeValidityHours: 24,
  futureToleranceSeconds: 300,
  conflictWindowMinutes: 60,
  runtimeMethods: ['application-runtime-manifest-v1'],
  note: null,
  createdAt: null,
  isDefault: true,
};

const health = (over: Partial<SourceHealth> = {}): SourceHealth => ({
  sourceId: 's1',
  name: 'Lab collector',
  type: 'collector',
  status: 'active',
  state: 'healthy',
  onboarding: (['kinds', 'scope', 'activated', 'credential', 'first_contact', 'first_event', 'first_accepted'] as const).map((step) => ({ step, done: true })),
  lastContactAt: '2026-12-02T10:00:00Z',
  lastAcceptedAt: '2026-12-02T10:00:00Z',
  lastQuarantinedAt: null,
  lastQuarantineReasons: [],
  accepted: 3,
  quarantined: 0,
  lastDenial: null,
  ...over,
});

const listClient = (over: Partial<SourcesClient> = {}): SourcesClient => ({
  listSources: vi.fn().mockResolvedValue([source({ status: 'active', scopeEntries: 2 }), source({ id: 's2', name: 'Old CI', status: 'revoked' })]),
  createSource: vi.fn().mockResolvedValue({ source: source(), scope: [], nodeIdentities: [], credentials: [] }),
  getEvidencePolicy: vi.fn().mockResolvedValue({ current: policy, history: [] }),
  reviseEvidencePolicy: vi.fn().mockResolvedValue({ ...policy, revision: 1, isDefault: false }),
  getIntegrationStatus: vi.fn().mockResolvedValue({ evaluatedAt: '', windowHours: 24, sources: [health({ state: 'quarantining' })], dependencyTrack: null }),
  ...over,
});

const wrap = (node: React.ReactNode) => render(<I18nProvider initialLocale="en">{node}</I18nProvider>);

describe('Sources', () => {
  it('lists sources and lets a Security Manager read the policy without editing', async () => {
    wrap(<Sources tenant={tenant(['security-manager'])} client={listClient()} />);

    const table = await screen.findByRole('table');
    expect(within(table).getByText('Active')).toBeTruthy();
    expect(within(table).getByText('Revoked')).toBeTruthy();
    expect(await within(table).findByText('Everything quarantined')).toBeTruthy();
    expect(await screen.findByText('24 h')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Register source' })).toBeNull();
    expect(screen.queryByRole('button', { name: /Save as revision/ })).toBeNull();
  });

  it('writes a new policy revision on top of the one shown and reloads when it went stale', async () => {
    const c = listClient({ reviseEvidencePolicy: vi.fn().mockRejectedValue(new ApiError(412)) });
    wrap(<Sources tenant={tenant(['administrator'])} client={c} />);

    fireEvent.change(await screen.findByLabelText(/Runtime observation valid for/), { target: { value: '12' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save as revision 1' }));

    await waitFor(() =>
      expect(c.reviseEvidencePolicy).toHaveBeenCalledWith('t1', 0, expect.objectContaining({ runtimeValidityHours: 12, runtimeMethods: ['application-runtime-manifest-v1'] })),
    );
    expect(await screen.findByText(/changed the policy meanwhile/)).toBeTruthy();
    expect(c.getEvidencePolicy).toHaveBeenCalledTimes(2);
  });
});

const detail = (over: Partial<Detail> = {}): Detail => ({
  source: source(),
  scope: [],
  nodeIdentities: [],
  credentials: [],
  ...over,
});

const detailClient = (d: Detail, over: Partial<SourceDetailClient> = {}): SourceDetailClient => ({
  getSource: vi.fn().mockResolvedValue(d),
  updateSource: vi.fn().mockResolvedValue(d),
  setSourceScope: vi.fn().mockResolvedValue(d),
  activateSource: vi.fn().mockResolvedValue(d),
  suspendSource: vi.fn().mockResolvedValue(d),
  revokeSource: vi.fn().mockResolvedValue(d),
  issueCredential: vi.fn().mockResolvedValue({ credential: { id: 'c1', prefix: 'aft_src_AbCd', createdAt: '', expiresAt: null, revokedAt: null, lastUsedAt: null, state: 'active' }, token: 'aft_src_AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcdefg' }),
  revokeCredential: vi.fn().mockResolvedValue(undefined),
  addNodeIdentity: vi.fn().mockResolvedValue(d),
  removeNodeIdentity: vi.fn().mockResolvedValue(undefined),
  listObservations: vi.fn().mockResolvedValue([]),
  getSourceHealth: vi.fn().mockResolvedValue(health()),
  recheckObservation: vi.fn().mockResolvedValue({ outcome: 'accepted', reasons: [], copy: null }),
  ...over,
});

const installations: InstallationsClient = {
  listInstallations: vi.fn().mockResolvedValue({
    items: [{ id: 'i1', externalId: 'lab-install-01', customerName: 'Hospital North', productName: 'Lab App' }],
    page: { total: 1, nextCursor: null },
  }),
  listNodes: vi.fn().mockResolvedValue({ items: [{ id: 'n1', externalId: 'lab-node-A', installationId: 'i1' }], page: { total: 1, nextCursor: null } }),
};

describe('SourceDetail', () => {
  it('shows the refusal when a pending source is activated without scope, and saves a scope', async () => {
    const c = detailClient(detail(), { activateSource: vi.fn().mockRejectedValue(new ApiError(409, 'Give the source a scope of installations or nodes before activating it.')) });
    wrap(<SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={c} installations={installations} />);

    fireEvent.click(await screen.findByRole('button', { name: 'Activate' }));
    expect(await screen.findByText(/Give the source a scope/)).toBeTruthy();

    fireEvent.click(await screen.findByRole('checkbox', { name: /lab-install-01/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Save scope' }));
    await waitFor(() => expect(c.setSourceScope).toHaveBeenCalledWith('t1', 's1', ['i1'], []));
  });

  it('shows a new token once and asks for a reason before revoking', async () => {
    const c = detailClient(detail({ source: source({ status: 'active' }) }));
    wrap(<SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={c} installations={installations} />);

    fireEvent.click(await screen.findByRole('button', { name: 'Issue credential' }));
    expect(await screen.findByText('Copy this token now. It is not shown again.')).toBeTruthy();
    expect(c.issueCredential).toHaveBeenCalledWith('t1', 's1', 365);

    fireEvent.click(screen.getByRole('button', { name: 'Revoke…' }));
    const confirm = screen.getByRole('button', { name: 'Revoke for good' });
    expect((confirm as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(screen.getByLabelText(/Why revoke it/), { target: { value: 'Credential leaked in a log' } });
    fireEvent.click(confirm);
    await waitFor(() => expect(c.revokeSource).toHaveBeenCalledWith('t1', 's1', 'Credential leaked in a log'));
  });

  it('is read-only for a Security Manager', async () => {
    const c = detailClient(detail({ source: source({ status: 'active', scopeEntries: 1 }), scope: [{ installationId: 'i1', installationExternalId: 'lab-install-01', nodeId: null, nodeExternalId: null }] }));
    wrap(<SourceDetail tenant={tenant(['security-manager'])} sourceId="s1" client={c} installations={installations} />);

    expect(await screen.findByText('lab-install-01')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Issue credential' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Suspend' })).toBeNull();
  });

  it('lists received events and explains why one is in quarantine', async () => {
    const observation = (over: Partial<Observation>): Observation => ({
      id: 'o1',
      eventId: 'demo-runtime-001',
      kind: 'runtime',
      installationExternalId: 'lab-install-01',
      nodeExternalId: 'lab-node-A',
      installationId: 'i1',
      nodeId: 'n1',
      resolvedVia: 'registry',
      observedAt: '2026-12-02T09:59:00Z',
      receivedAt: '2026-12-02T10:00:00Z',
      processStartedAt: '2026-12-02T09:57:00Z',
      method: 'application-runtime-manifest-v1',
      claimedReleaseExternalId: null,
      validation: 'accepted',
      validationReasons: [],
      sourceTrustRevision: 3,
      policyRevision: 0,
      recheckOf: null,
      recheckable: false,
      recognition: {
        algorithm: 'release-recognition-v1',
        status: 'recognised',
        releaseId: 'r1',
        releaseExternalId: 'lab-app-b103',
        releaseVersionLabel: '1.4.1',
        quality: 'review_required',
        reasons: ['all_artifacts_match', 'disk_changed_since_startup'],
        flaggedArtifacts: ['LabApp.dll'],
        recognisedAt: '2026-12-02T10:00:00Z',
      },
      ...over,
    });
    const quarantined = observation({ id: 'o2', eventId: 'unknown-1', nodeExternalId: 'lab-node-Z', nodeId: null, installationId: null, resolvedVia: null,
      validation: 'quarantined', validationReasons: ['node_unknown'], recognition: null });
    const listObservations = vi.fn().mockImplementation((_t: string, _s: string, v: string | null) =>
      Promise.resolve(v === 'quarantined' ? [quarantined] : [quarantined, observation({})]));
    wrap(<SourceDetail tenant={tenant(['security-manager'])} sourceId="s1" client={detailClient(detail(), { listObservations })} installations={installations} />);

    const section = (await screen.findByRole('heading', { name: 'Received events' })).closest('section') as HTMLElement;
    expect(await within(section).findByText('demo-runtime-001')).toBeTruthy();
    expect(within(section).getByText(/Unknown node/)).toBeTruthy();
    expect(within(section).getByText('Needs review')).toBeTruthy();
    expect(within(section).getByText('Release lab-app-b103 (1.4.1)')).toBeTruthy();
    expect(within(section).getByText('LabApp.dll')).toBeTruthy();

    fireEvent.click(within(section).getByRole('button', { name: 'Quarantine' }));
    await waitFor(() => expect(listObservations).toHaveBeenLastCalledWith('t1', 's1', 'quarantined', expect.anything()));
    await waitFor(() => expect(within(section).queryByText('demo-runtime-001')).toBeNull());
    expect(within(section).getByText('unknown-1')).toBeTruthy();
  });

  it('shows the integration status with what is still missing to onboard it', async () => {
    const pending = health({
      status: 'pending',
      state: 'not_activated',
      lastContactAt: null,
      lastAcceptedAt: null,
      accepted: 0,
      onboarding: health().onboarding.map((s) => ({ ...s, done: ['kinds', 'scope', 'credential'].includes(s.step) })),
      lastDenial: { at: '2026-12-02T10:00:00Z', reason: 'source_not_active' },
    });
    wrap(<SourceDetail tenant={tenant(['security-manager'])} sourceId="s1" client={detailClient(detail(), { getSourceHealth: vi.fn().mockResolvedValue(pending) })} installations={installations} />);

    const section = (await screen.findByRole('heading', { name: 'Integration status' })).closest('section') as HTMLElement;
    expect(await within(section).findByText('Not activated')).toBeTruthy();
    const steps = within(section).getByRole('list', { name: 'Onboarding' });
    expect(within(steps).getAllByText('still open:').length).toBe(4);
    expect(within(steps).getByText('Activated').closest('li')?.className).not.toContain('--done');
    expect(within(section).getByText('source_not_active')).toBeTruthy();
    expect(within(section).getByText(/--dry-run/)).toBeTruthy();
  });

  it('lets an administrator check a quarantined event again after fixing the configuration', async () => {
    const quarantined: Observation = {
      id: 'o2', eventId: 'host-1', kind: 'runtime', installationExternalId: 'lab-install-01', nodeExternalId: 'host-7f3a', installationId: null, nodeId: null,
      resolvedVia: null, observedAt: '2026-12-02T09:59:00Z', receivedAt: '2026-12-02T10:00:00Z', processStartedAt: null, method: 'application-runtime-manifest-v1',
      claimedReleaseExternalId: null, validation: 'quarantined', validationReasons: ['node_unknown'], sourceTrustRevision: 1, policyRevision: 0, recognition: null,
      recheckOf: null, recheckable: true,
    };
    const listObservations = vi.fn().mockResolvedValue([quarantined]);
    const c = detailClient(detail({ source: source({ status: 'active' }) }), { listObservations });
    wrap(<SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={c} installations={installations} />);

    fireEvent.click(await screen.findByRole('button', { name: 'Check again' }));
    await waitFor(() => expect(c.recheckObservation).toHaveBeenCalledWith('t1', 'o2'));
    expect(await screen.findByText(/Accepted under the current configuration/)).toBeTruthy();
    await waitFor(() => expect(listObservations).toHaveBeenCalledTimes(2));
  });

  it('does not offer a recheck to a Security Manager', async () => {
    const listObservations = vi.fn().mockResolvedValue([]);
    wrap(<SourceDetail tenant={tenant(['security-manager'])} sourceId="s1" client={detailClient(detail(), { listObservations })} installations={installations} />);
    await screen.findByRole('heading', { name: 'Received events' });
    expect(screen.queryByRole('button', { name: 'Check again' })).toBeNull();
  });

  it('shows how to integrate the Collector SDK on a collector source that sends runtime evidence', async () => {
    wrap(<SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={detailClient(detail({ source: source({ type: 'collector', allowedKinds: ['runtime'] }) }))} installations={installations} />);
    const section = (await screen.findByRole('heading', { name: 'Use with the Collector SDK' })).closest('section') as HTMLElement;
    expect(within(section).getByText(/AddAftoryCollector/)).toBeTruthy();
    expect(within(section).getByText('AFTORY_COLLECTOR_TOKEN')).toBeTruthy();
    expect(within(section).getByText('AFTORY_COLLECTOR_DISABLED=true')).toBeTruthy();
    expect(within(section).getByLabelText('Integration in the JVM (Java agent)').textContent).toContain('-javaagent:aftory-collector.jar');
    expect(within(section).getByText(/collector-sdk-jvm-v1/)).toBeTruthy();
  });
});
