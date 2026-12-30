// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { EvidencePolicy, Observation, Source, SourceDetail as Detail, SourceHealth } from '../api/sources';
import { I18nProvider } from '../i18n/I18nProvider';
import type { OfflineKey } from '../api/offlineReports';
import { SourceDetail, type InstallationsClient, type OfflineKeysClient, type SourceDetailClient } from './SourceDetail';
import { EvidencePolicyPage, Sources, type SourcesClient } from './Sources';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
});

/** Opens the source page on one of its tabs. */
const onTab = (tab: string) => window.history.replaceState(null, '', `/integrations/sources/s1?tab=${tab}`);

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
  applyInstalledBase: false,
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
  signedOfflineReports: false,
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
  it('lists sources with their state and lets a Security Manager only read', async () => {
    wrap(<Sources tenant={tenant(['security-manager'])} client={listClient()} />);

    const table = await screen.findByRole('table');
    expect(within(table).getByText('Active')).toBeTruthy();
    expect(within(table).getByText('Revoked')).toBeTruthy();
    expect(await within(table).findByText('Everything quarantined')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Register source' })).toBeNull();
  });
});

describe('EvidencePolicyPage', () => {
  it('lets a Security Manager read the policy without editing', async () => {
    wrap(<EvidencePolicyPage tenant={tenant(['security-manager'])} client={listClient()} />);
    expect(await screen.findByText('24 h')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Save as revision/ })).toBeNull();
  });

  it('writes a new policy revision on top of the one shown and reloads when it went stale', async () => {
    const c = listClient({ reviseEvidencePolicy: vi.fn().mockRejectedValue(new ApiError(412)) });
    wrap(<EvidencePolicyPage tenant={tenant(['administrator'])} client={c} />);

    fireEvent.change(await screen.findByLabelText(/Measurement valid for/), { target: { value: '12' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save as revision 1' }));

    await waitFor(() =>
      expect(c.reviseEvidencePolicy).toHaveBeenCalledWith(
        't1',
        0,
        expect.objectContaining({ runtimeValidityHours: 12, runtimeMethods: ['application-runtime-manifest-v1'] }),
      ),
    );
    expect(await screen.findByText(/changed the policy meanwhile/)).toBeTruthy();
    expect(c.getEvidencePolicy).toHaveBeenCalledTimes(2);
  });

  it('lets an administrator make signed offline reports count, and says what a signature does not prove', async () => {
    const c = listClient();
    wrap(<EvidencePolicyPage tenant={tenant(['administrator'])} client={c} />);

    const toggle = await screen.findByLabelText('Signed offline reports confirm the running version');
    expect((toggle as HTMLInputElement).checked).toBe(false);
    expect(screen.getByText(/not that the measurement is true/)).toBeTruthy();
    fireEvent.click(toggle);
    fireEvent.click(screen.getByRole('button', { name: 'Save as revision 1' }));
    await waitFor(() => expect(c.reviseEvidencePolicy).toHaveBeenCalledWith('t1', 0, expect.objectContaining({ signedOfflineReports: true })));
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
  issueCredential: vi.fn().mockResolvedValue({
    credential: { id: 'c1', prefix: 'aft_src_AbCd', createdAt: '', expiresAt: null, revokedAt: null, lastUsedAt: null, state: 'active' },
    token: 'aft_src_AbCdEfGhIjKlMnOpQrStUvWxYz0123456789-_abcdefg',
  }),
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
    const c = detailClient(detail(), {
      activateSource: vi.fn().mockRejectedValue(new ApiError(409, 'Give the source a scope of installations or nodes before activating it.')),
    });
    wrap(<SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={c} installations={installations} />);

    fireEvent.click(await screen.findByRole('button', { name: 'Activate' }));
    expect(await screen.findByText(/Give the source a scope/)).toBeTruthy();

    fireEvent.click(screen.getByRole('link', { name: 'Scope' }));
    fireEvent.click(await screen.findByRole('checkbox', { name: /lab-install-01/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Save scope' }));
    await waitFor(() => expect(c.setSourceScope).toHaveBeenCalledWith('t1', 's1', ['i1'], []));
  });

  it('finds installations beyond the first page, chooses all found, and says when there are too many', async () => {
    onTab('scope');
    const many = Array.from({ length: 1200 }, (_, i) => ({
      id: `i${i}`,
      externalId: `inst-${i}`,
      customerName: i < 30 ? 'Hospital North' : 'Other',
      productName: 'Lab App',
    }));
    const paged = {
      ...installations,
      listInstallations: vi.fn((_t: string, _f: unknown, cursor: string | null) => {
        const from = Number(cursor ?? 0);
        return Promise.resolve({ items: many.slice(from, from + 200), page: { total: 1200, nextCursor: from + 200 < 1200 ? String(from + 200) : null } });
      }),
    } as unknown as InstallationsClient;
    const c = detailClient(detail());
    wrap(<SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={c} installations={paged} />);

    expect(await screen.findByText('Shown 20 of 1200.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Choose all found (1200)' }));
    expect(screen.getByText(/^Chosen 1200\. One source covers at most 1000/)).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Save scope' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(screen.getByRole('button', { name: 'Clear all found (1200)' }));

    fireEvent.change(screen.getByRole('searchbox', { name: /Installation, customer or product/ }), { target: { value: 'hospital' } });
    fireEvent.click(await screen.findByRole('button', { name: 'Choose all found (30)' }));
    expect(screen.getByText('Chosen 30 of at most 1000.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Save scope' }));
    await waitFor(() =>
      expect(c.setSourceScope).toHaveBeenCalledWith(
        't1',
        's1',
        many.slice(0, 30).map((i) => i.id),
        [],
      ),
    );
  });

  it('asks for the servers of one installation at a time when a source covers several', async () => {
    onTab('scope');
    const entry = (n: number) => ({ installationId: `i${n}`, installationExternalId: `inst-${n}`, nodeId: null, nodeExternalId: null });
    const c = detailClient(detail({ scope: [entry(1), entry(2)] }));
    const listNodes = vi.fn().mockResolvedValue({ items: [{ id: 'n2', externalId: 'node-B', installationId: 'i2' }], page: { total: 1, nextCursor: null } });
    wrap(<SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={c} installations={{ ...installations, listNodes }} />);

    fireEvent.click(await screen.findByText('Map a server name'));
    expect(listNodes).not.toHaveBeenCalled();
    fireEvent.change(screen.getByLabelText('Installation'), { target: { value: 'i2' } });
    expect(await screen.findByRole('option', { name: 'node-B' })).toBeTruthy();
    expect(listNodes.mock.calls.map((x) => x[1])).toEqual(['i2']);
  });

  it('lets an administrator make a CRM source apply imports and shows how it sends the installed base', async () => {
    onTab('setup');
    const c = detailClient(detail({ source: source({ type: 'other', allowedKinds: ['installed-base'], status: 'active' }) }));
    wrap(<SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={c} installations={installations} />);

    expect(await screen.findByRole('heading', { name: 'Send the installed base from a CRM, ITSM or CMDB' })).toBeTruthy();
    expect(screen.getByLabelText('Example request').textContent).toContain('/api/v1/integration/installed-base');
    expect(screen.getByText(/someone reviews and commits it/)).toBeTruthy();
    fireEvent.click(screen.getByRole('link', { name: 'Settings' }));
    fireEvent.click(await screen.findByRole('checkbox', { name: /Apply installed-base imports without review/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Save settings' }));
    await waitFor(() =>
      expect(c.updateSource).toHaveBeenCalledWith('t1', 's1', {
        name: 'Lab collector',
        type: 'other',
        description: null,
        allowedKinds: ['installed-base'],
        applyInstalledBase: true,
      }),
    );
  });

  it('shows a new token once and asks for a reason before revoking', async () => {
    onTab('setup');
    const c = detailClient(detail({ source: source({ status: 'active' }) }));
    wrap(<SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={c} installations={installations} />);

    fireEvent.click(await screen.findByRole('button', { name: 'Issue credential' }));
    expect(await screen.findByText('Copy this token now. It is not shown again.')).toBeTruthy();
    expect(c.issueCredential).toHaveBeenCalledWith('t1', 's1', 365);

    fireEvent.click(screen.getByRole('link', { name: 'Status' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Revoke…' }));
    const confirm = screen.getByRole('button', { name: 'Revoke for good' });
    expect((confirm as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(screen.getByLabelText(/Why revoke it/), { target: { value: 'Credential leaked in a log' } });
    fireEvent.click(confirm);
    await waitFor(() => expect(c.revokeSource).toHaveBeenCalledWith('t1', 's1', 'Credential leaked in a log'));
  });

  it('is read-only for a Security Manager', async () => {
    onTab('scope');
    const c = detailClient(
      detail({
        source: source({ status: 'active', scopeEntries: 1 }),
        scope: [
          {
            installationId: 'i1',
            installationExternalId: 'lab-install-01',
            nodeId: null,
            nodeExternalId: null,
          },
        ],
      }),
    );
    wrap(<SourceDetail tenant={tenant(['security-manager'])} sourceId="s1" client={c} installations={installations} />);

    expect(await screen.findByText('lab-install-01')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Save scope' })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Settings' })).toBeNull();
    fireEvent.click(screen.getByRole('link', { name: 'Connection' }));
    expect(await screen.findByRole('heading', { name: /^Credentials/ })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Issue credential' })).toBeNull();
    fireEvent.click(screen.getByRole('link', { name: 'Status' }));
    expect(await screen.findByRole('heading', { name: 'Source status' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Suspend' })).toBeNull();
  });

  it('lists received events and explains why one is in quarantine', async () => {
    onTab('data');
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
      offlineKeyId: null,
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
    const quarantined = observation({
      id: 'o2',
      eventId: 'unknown-1',
      nodeExternalId: 'lab-node-Z',
      nodeId: null,
      installationId: null,
      resolvedVia: null,
      validation: 'quarantined',
      validationReasons: ['node_unknown'],
      recognition: null,
    });
    const listObservations = vi
      .fn()
      .mockImplementation((_t: string, _s: string, v: string | null) => Promise.resolve(v === 'quarantined' ? [quarantined] : [quarantined, observation({})]));
    wrap(
      <SourceDetail tenant={tenant(['security-manager'])} sourceId="s1" client={detailClient(detail(), { listObservations })} installations={installations} />,
    );

    const section = (await screen.findByRole('heading', { name: 'Received events' })).closest('section') as HTMLElement;
    expect(await within(section).findByText('demo-runtime-001')).toBeTruthy();
    expect(within(section).getByText(/Unknown server/)).toBeTruthy();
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
    wrap(
      <SourceDetail
        tenant={tenant(['security-manager'])}
        sourceId="s1"
        client={detailClient(detail(), { getSourceHealth: vi.fn().mockResolvedValue(pending) })}
        installations={installations}
      />,
    );

    const section = (await screen.findByRole('heading', { name: 'Source status' })).closest('section') as HTMLElement;
    expect(await within(section).findByText('Not activated')).toBeTruthy();
    const steps = within(section).getByRole('list', { name: 'Onboarding' });
    expect(within(steps).getAllByText('still open:').length).toBe(4);
    expect(within(steps).getByText('Activated').closest('li')?.className).not.toContain('--done');
    expect(within(section).getByText('source_not_active')).toBeTruthy();
    expect(within(section).getByText(/--dry-run/)).toBeTruthy();
  });

  it('lets an administrator check a quarantined event again after fixing the configuration', async () => {
    onTab('data');
    const quarantined: Observation = {
      id: 'o2',
      eventId: 'host-1',
      kind: 'runtime',
      installationExternalId: 'lab-install-01',
      nodeExternalId: 'host-7f3a',
      installationId: null,
      nodeId: null,
      resolvedVia: null,
      observedAt: '2026-12-02T09:59:00Z',
      receivedAt: '2026-12-02T10:00:00Z',
      processStartedAt: null,
      method: 'application-runtime-manifest-v1',
      claimedReleaseExternalId: null,
      validation: 'quarantined',
      validationReasons: ['node_unknown'],
      sourceTrustRevision: 1,
      policyRevision: 0,
      recognition: null,
      recheckOf: null,
      recheckable: true,
      offlineKeyId: null,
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
    onTab('data');
    const listObservations = vi.fn().mockResolvedValue([]);
    wrap(
      <SourceDetail tenant={tenant(['security-manager'])} sourceId="s1" client={detailClient(detail(), { listObservations })} installations={installations} />,
    );
    await screen.findByRole('heading', { name: 'Received events' });
    expect(screen.queryByRole('button', { name: 'Check again' })).toBeNull();
  });

  it('shows how to integrate the Collector SDK on a collector source that sends runtime evidence', async () => {
    onTab('setup');
    wrap(
      <SourceDetail
        tenant={tenant(['administrator'])}
        sourceId="s1"
        client={detailClient(detail({ source: source({ type: 'collector', allowedKinds: ['runtime'] }) }))}
        installations={installations}
      />,
    );
    const section = (await screen.findByRole('heading', { name: 'Use with the Collector SDK' })).closest('section') as HTMLElement;
    expect(within(section).getByText(/AddAftoryCollector/)).toBeTruthy();
    expect(within(section).getByText('AFTORY_COLLECTOR_TOKEN')).toBeTruthy();
    expect(within(section).getByText('AFTORY_COLLECTOR_DISABLED=true')).toBeTruthy();
    const languages: [string, RegExp, string, string][] = [
      ['jvm', /Integration in the JVM/, '-javaagent:aftory-collector.jar', 'collector-sdk-jvm-v1'],
      ['python', /Integration in Python/, 'aftory_collector.start(', 'collector-sdk-python-v1'],
      ['node', /Integration in Node.js/, "from 'aftory-collector'", 'collector-sdk-node-v1'],
      ['native', /Integration in C and C\+\+/, 'aftory_collector_start(&options);', 'collector-sdk-native-v1'],
      ['php', /Integration in PHP/, 'Collector::start([', 'collector-sdk-php-v1'],
      ['go', /Integration in Go/, 'collector.Start(collector.Options{', 'collector-sdk-native-v1'],
      ['rust', /Integration in Rust/, 'aftory_collector::start(', 'collector-sdk-native-v1'],
    ];
    for (const [value, label, start, method] of languages) {
      fireEvent.change(within(section).getByLabelText('Language of the application'), { target: { value } });
      expect(within(section).getByLabelText(label).textContent).toContain(start);
      expect(within(section).getByText(method)).toBeTruthy();
    }
  });
});

const offlineKey = (over: Partial<OfflineKey> = {}): OfflineKey => ({
  id: '3f0b1a52-9c1e-4d7e-8a4b-6d2f0c9e5a17',
  sourceId: 's1',
  name: 'Site Gdansk 2026',
  algorithm: 'ecdsa-p256-sha256',
  fingerprint: 'ab'.repeat(32),
  publicKey: '-----BEGIN PUBLIC KEY-----\nMFkw\n-----END PUBLIC KEY-----',
  status: 'active',
  createdAt: '2026-12-01T08:00:00Z',
  retiredAt: null,
  acceptUntil: null,
  revokedAt: null,
  revokeReason: null,
  lastUsedAt: null,
  verifiesNow: true,
  ...over,
});

const offlineClient = (keys: OfflineKey[], over: Partial<OfflineKeysClient> = {}): OfflineKeysClient => ({
  listOfflineKeys: vi.fn().mockResolvedValue(keys),
  registerOfflineKey: vi.fn().mockResolvedValue(offlineKey()),
  retireOfflineKey: vi.fn().mockResolvedValue(offlineKey({ status: 'retired' })),
  revokeOfflineKey: vi.fn().mockResolvedValue(offlineKey({ status: 'revoked' })),
  ...over,
});

const keysPanel = async () => {
  const section = (await screen.findByRole('heading', { name: 'Offline report keys' })).closest('section');
  if (!section) throw new Error('no keys panel');
  return section;
};

describe('Offline report keys', () => {
  const offlineSource = () => detail({ source: source({ status: 'active', allowedKinds: ['offline-runtime'] }) });

  it('lists keys with status as text and registers a pasted public key', async () => {
    onTab('setup');
    const keys = [
      offlineKey(),
      offlineKey({ id: 'k2', name: 'Old key', status: 'retired', acceptUntil: '2026-11-01T08:00:00Z', verifiesNow: false }),
      offlineKey({ id: 'k3', name: 'Lost laptop', status: 'revoked', revokeReason: 'Laptop lost', verifiesNow: false }),
    ];
    const offline = offlineClient(keys);
    wrap(
      <SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={detailClient(offlineSource())} installations={installations} offline={offline} />,
    );

    const section = await keysPanel();
    expect(await within(section).findByText('Site Gdansk 2026')).toBeTruthy();
    expect(within(section).getByText('Retired')).toBeTruthy();
    expect(within(section).getByText(/grace period ended/)).toBeTruthy();
    expect(within(section).getByText(/revoked: Laptop lost/)).toBeTruthy();
    expect(within(section).getByLabelText('aftory-measure commands for signed offline reports').textContent).toContain('--sign-key');
    expect(within(section).getByLabelText('aftory-measure commands for signed offline reports').textContent).not.toMatch(/token/i);

    fireEvent.change(within(section).getByLabelText(/^Name/), { target: { value: 'Site 2027' } });
    fireEvent.change(within(section).getByLabelText(/^Public key/), { target: { value: '-----BEGIN PUBLIC KEY-----\nX\n-----END PUBLIC KEY-----\n' } });
    fireEvent.click(within(section).getByRole('button', { name: 'Register key' }));
    await waitFor(() =>
      expect(offline.registerOfflineKey).toHaveBeenCalledWith('t1', 's1', 'Site 2027', '-----BEGIN PUBLIC KEY-----\nX\n-----END PUBLIC KEY-----'),
    );
    expect(await within(section).findByText(/Give its key id to the operator/)).toBeTruthy();
    expect(offline.listOfflineKeys).toHaveBeenCalledTimes(2);
  });

  it('retires with a grace period and revokes only with a reason, then reloads the source', async () => {
    onTab('setup');
    const offline = offlineClient([offlineKey()]);
    const c = detailClient(offlineSource());
    wrap(<SourceDetail tenant={tenant(['administrator'])} sourceId="s1" client={c} installations={installations} offline={offline} />);

    const section = await keysPanel();
    fireEvent.change(await within(section).findByLabelText('Grace (days)'), { target: { value: '7' } });
    fireEvent.click(within(section).getByRole('button', { name: 'Retire' }));
    await waitFor(() => expect(offline.retireOfflineKey).toHaveBeenCalledWith('t1', offlineKey().id, 7));

    fireEvent.click(within(section).getByRole('button', { name: 'Revoke' }));
    fireEvent.change(within(section).getByLabelText(/^Why/), { target: { value: 'Laptop lost' } });
    fireEvent.click(within(section).getByRole('button', { name: 'Revoke for good' }));
    await waitFor(() => expect(offline.revokeOfflineKey).toHaveBeenCalledWith('t1', offlineKey().id, 'Laptop lost'));
    await waitFor(() => expect(c.getSource).toHaveBeenCalledTimes(2));
  });

  it('shows keys to a Security Manager without any way to change them', async () => {
    onTab('setup');
    wrap(
      <SourceDetail
        tenant={tenant(['security-manager'])}
        sourceId="s1"
        client={detailClient(offlineSource())}
        installations={installations}
        offline={offlineClient([offlineKey()])}
      />,
    );
    const section = await keysPanel();
    expect(await within(section).findByText('Site Gdansk 2026')).toBeTruthy();
    expect(within(section).queryByRole('button')).toBeNull();
  });
});
