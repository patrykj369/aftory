// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Campaign } from '../api/campaigns';
import type { Membership } from '../api/identity';
import type { Installation } from '../api/installedBase';
import type { PolicyView } from '../api/lifecycle';
import type { Page, Release } from '../api/products';
import type { InstallationUpgrade, UpgradeAnswer, UpgradePlan, UpgradePolicyView, UpgradeReadiness, UpgradeStep } from '../api/upgrades';
import { UpgradePathPanel, type UpgradePathClient } from '../components/UpgradePathPanel';
import { UpgradeWay } from '../components/UpgradeParts';
import { UpgradePolicyPanel, type UpgradePolicyClient } from '../components/UpgradePolicyPanel';
import { I18nProvider } from '../i18n/I18nProvider';
import { UpgradePlanPage, type UpgradePlanClient } from './UpgradePlanPage';
import { UpgradeReadinessPage, type UpgradeReadinessClient } from './UpgradeReadinessPage';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
});

const tenant = (role: Membership['roles'][number]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] });
const page = <T,>(items: T[]): Page<T> => ({ items, page: { total: items.length, nextCursor: null } });
const release = (n: string, day: string) =>
  ({ id: `r${n}`, productId: 'p1', releaseExternalId: `lab-${n}`, versionLabel: n, registeredAt: `2026-0${day}-01T00:00:00Z`, publishedAt: null }) as Release;
const releases = [release('5.2', '3'), release('5.1', '2'), release('5.0', '1')];
const ref = (n: string) => ({ id: `r${n}`, releaseExternalId: `lab-${n}`, versionLabel: n });
const range = { key: 'postgresql', name: 'PostgreSQL', from: '15', below: null, versions: null };
const step = (over: Partial<UpgradeStep> = {}): UpgradeStep => ({
  from: ref('5.0'),
  to: ref('5.1'),
  schemaMigration: 'automatic',
  reversible: 'no',
  note: 'Back up first.',
  status: 'unmet',
  supportEnded: false,
  needs: [
    {
      kind: 'component',
      role: null,
      anyOf: [{ range, status: 'unmet', gap: 'none', values: ['14.9'] }],
      product: null,
      status: 'unmet',
      gap: 'none',
      basis: 'confirmed',
      servers: ['db-2'],
    },
  ],
  work: [{ role: null, options: [{ range, timing: 'before', values: ['14.9'] }] }],
  ...over,
});
const installation: InstallationUpgrade = {
  installationId: 'i1',
  installationExternalId: 'inst-north',
  customerId: 'c1',
  customerName: 'Hospital North',
  environment: 'production',
  outcome: 'environment_first',
  noPath: 'none',
  basis: 'declared',
  startUnknown: false,
  serverList: 'confirmed',
  unconfirmedNodes: [],
  dependencyCycle: false,
  paths: [
    {
      from: ref('5.0'),
      supportEnded: false,
      supportUntil: null,
      outcome: 'environment_first',
      noPath: 'none',
      basis: 'declared',
      steps: [step(), step({ from: ref('5.1'), to: ref('5.2'), status: 'met', needs: [], work: [], note: null })],
    },
  ],
  indicative: [],
  inputSha256: 'a'.repeat(64),
};
const answer: UpgradeAnswer = {
  target: ref('5.2'),
  targetSupportEnded: false,
  targetSupportUntil: null,
  policyRevision: 2,
  algorithm: 'upgrade-path-v1',
  evaluatedAt: '2026-12-01T00:00:00Z',
};
const statement = 'The installation meets the requirements the producer wrote down. This does not guarantee that the update succeeds.';

describe('UpgradePathPanel', () => {
  it('leads through the steps, what to change first, and never promises success', async () => {
    window.history.replaceState(null, '', '/installations/i1?tab=updates');
    const client: UpgradePathClient = {
      listReleases: vi.fn(() => Promise.resolve(page(releases))),
      getUpgradePath: vi.fn((_t: string, _i: string, q: { allowUnsupported?: boolean }) =>
        q.allowUnsupported
          ? Promise.resolve({ answer: { ...answer, targetSupportEnded: true }, installation })
          : Promise.reject(new ApiError(409, 'ended', undefined, 'target_support_ended')),
      ),
    };
    render(
      <I18nProvider>
        <UpgradePathPanel tenant={tenant('viewer')} installation={{ id: 'i1', productId: 'p1' } as Installation} client={client} />
      </I18nProvider>,
    );
    fireEvent.change(await screen.findByLabelText('Target release'), { target: { value: 'r5.2' } });
    expect(await screen.findByText('Support of this release has ended.')).toBeTruthy();
    fireEvent.click(screen.getByLabelText('Use it as the target anyway'));
    expect(await screen.findByText('Environment first')).toBeTruthy();
    expect(screen.getByText('5.0 → 5.1')).toBeTruthy();
    expect(screen.getByText('5.1 → 5.2')).toBeTruthy();
    expect(screen.getAllByText('on the servers db-2').length).toBeGreaterThan(0);
    expect(screen.getAllByText('PostgreSQL from 15', { exact: false }).length).toBeGreaterThan(0);
    expect(screen.getByText('Before the update: the release that runs now works with it as well.')).toBeTruthy();
    expect(screen.getAllByText(/There is no way back after this step\./)).toHaveLength(2);
    expect(screen.getByText(statement)).toBeTruthy();
  });

  it('sends to the server list when nobody confirmed it, and does not blame servers whose release is known', () => {
    const { rerender } = render(
      <I18nProvider>
        <UpgradeWay row={{ ...installation, outcome: 'insufficient_data', startUnknown: true, serverList: 'unconfirmed' }} />
      </I18nProvider>,
    );
    expect(screen.getByText(/Nobody has confirmed the server list/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Servers of this installation' }).getAttribute('href')).toBe('/installations/i1');
    expect(screen.queryByText(/It is not confirmed which release runs/)).toBeNull();
    rerender(
      <I18nProvider>
        <UpgradeWay row={{ ...installation, outcome: 'insufficient_data', startUnknown: true, unconfirmedNodes: ['web-2'] }} />
      </I18nProvider>,
    );
    expect(screen.queryByText(/Nobody has confirmed the server list/)).toBeNull();
    expect(screen.getByText('web-2')).toBeTruthy();
  });
});

describe('UpgradeReadinessPage', () => {
  const readiness: UpgradeReadiness = {
    answer,
    groups: { environment_first: 1, direct: 2 },
    declaredBasis: { environment_first: 1 },
    total: 3,
    truncated: false,
    obstacles: [{ kind: 'component', role: null, anyOf: [range], product: null, gap: 'none', installations: 1, release: null }],
    gaps: [
      { kind: 'server_list', role: null, anyOf: [], product: null, gap: 'missing', installations: 2, release: null },
      { kind: 'description', role: null, anyOf: [], product: null, gap: 'requirements_incomplete', installations: 1, release: ref('5.1') },
    ],
    matching: 3,
    items: [installation],
    nextCursor: null,
  };
  const show = (result: UpgradeReadiness = readiness) => {
    window.history.replaceState(null, '', '/installations/upgrades?product=p1&target=r5.2');
    const client: UpgradeReadinessClient = {
      listProducts: vi.fn(() => Promise.resolve(page([{ id: 'p1', name: 'Lab App', externalId: 'lab' }]))) as unknown as UpgradeReadinessClient['listProducts'],
      listReleases: vi.fn(() => Promise.resolve(page(releases))),
      getUpgradeReadiness: vi.fn(() => Promise.resolve(result)),
      downloadUpgradeReadiness: vi.fn(() => Promise.resolve()),
    };
    render(
      <I18nProvider>
        <UpgradeReadinessPage tenant={tenant('viewer')} client={client} />
      </I18nProvider>,
    );
    return client;
  };

  it('says when the numbers cover only a part of the installations', async () => {
    show({ ...readiness, truncated: true });
    expect(await screen.findByText('There are more than 2000 installations, so only the first 2000 are counted.')).toBeTruthy();
  });

  it('says why there is no way: nobody described it, or the producer forbade it', async () => {
    show({
      ...readiness,
      items: [
        { ...installation, outcome: 'no_confirmed_path', noPath: 'not_described' },
        { ...installation, installationId: 'i2', outcome: 'no_confirmed_path', noPath: 'forbidden' },
      ],
    });
    expect(await screen.findByText(/^Nobody has described how to get there/)).toBeTruthy();
    expect(screen.getByText('The producer forbade every way that leads there.')).toBeTruthy();
  });

  it('counts every installation once, says what holds them back, and narrows to one result', async () => {
    const client = show();
    const link = await screen.findByRole('link', { name: 'inst-north' });
    expect(link.getAttribute('href')).toBe('/installations/i1?tab=updates&target=r5.2');
    expect(screen.getAllByText('1 installation:')).toHaveLength(2);
    // Two different things to find out, and the release whose list is not complete by its name.
    expect(screen.getByText('It is not confirmed that these are all the servers')).toBeTruthy();
    expect(screen.getByText('The list of requirements of 5.1 is not marked as complete')).toBeTruthy();
    expect(screen.getByText('5.0 → 5.1 → 5.2')).toBeTruthy();
    expect(screen.getByText(statement)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /Environment first/ }));
    await waitFor(() =>
      expect(client.getUpgradeReadiness).toHaveBeenLastCalledWith(
        't1',
        'p1',
        { targetReleaseId: 'r5.2', allowUnsupported: false, group: 'environment_first' },
        null,
        expect.anything(),
      ),
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Download what to do (CSV)' }));
    expect(client.downloadUpgradeReadiness).toHaveBeenCalledWith('t1', 'p1', expect.objectContaining({ content: 'actions', lang: 'en' }));
  });
});

describe('UpgradePolicyPanel', () => {
  const view: UpgradePolicyView = {
    policy: {
      revision: 1,
      releases: [],
      transitions: [{ fromReleaseId: 'r5.0', toReleaseId: 'r5.2', rule: 'allowed', schemaMigration: 'none', reversible: 'yes', note: null }],
      note: null,
      createdAt: null,
      approvedByName: null,
    },
    revisions: [{ revision: 1, note: 'First', createdAt: '2026-12-01T00:00:00Z', approvedByName: 'Ann' }],
  };
  const show = (role: Membership['roles'][number], over: Partial<UpgradePolicyClient> = {}) => {
    const client: UpgradePolicyClient = {
      getUpgradePolicy: vi.fn(() => Promise.resolve(view)),
      reviseUpgradePolicy: vi.fn(() => Promise.resolve({ ...view.policy, revision: 2 })),
      simulateUpgradePolicy: vi.fn(() =>
        Promise.resolve({
          answer,
          before: { direct: 1 },
          after: { via_intermediate: 1 },
          total: 1,
          truncated: false,
          obstacles: [],
          gaps: [],
          changed: [
            {
              installationId: 'i1',
              installationExternalId: 'inst-north',
              customerName: 'Hospital North',
              from: 'direct' as const,
              to: 'via_intermediate' as const,
            },
          ],
        }),
      ),
      getEnvironmentComponents: vi.fn(() =>
        Promise.resolve({
          revision: 1,
          sourceDays: 30,
          declaredDays: 365,
          updatedAt: null,
          components: [{ id: 'k1', key: 'postgresql', name: 'PostgreSQL', kind: 'database' as const, comparison: 'dotted' as const }],
        }),
      ),
      getLifecyclePolicy: vi.fn(() =>
        Promise.resolve({ inEffect: { channels: [{ name: 'stable', releases: [{ releaseId: 'r5.0' }, { releaseId: 'r5.1' }] }] } } as unknown as PolicyView),
      ),
      listProducts: vi.fn(() => Promise.resolve(page([]))),
      listReleases: vi.fn(() => Promise.resolve(page(releases))),
      ...over,
    };
    render(
      <I18nProvider>
        <UpgradePolicyPanel tenant={tenant(role)} productId="p1" client={client} />
      </I18nProvider>,
    );
    return client;
  };

  it('writes out every pair of a mandatory stop, checks the effect, then saves the whole policy', async () => {
    const client = show('security-manager');
    fireEvent.change(await screen.findByLabelText('Release nobody may skip'), { target: { value: 'r5.1' } });
    expect(screen.getByText('1 transition will be forbidden:')).toBeTruthy();
    expect(screen.getByText('1 of them is allowed now.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Add to the changes' }));
    const pending = screen.getByRole('region', { name: 'Changes not saved yet' });
    fireEvent.change(within(pending).getByLabelText('Target release'), { target: { value: 'r5.2' } });
    fireEvent.click(within(pending).getByRole('button', { name: 'Check the effect' }));
    expect(await within(pending).findByText('1 installation changes its result:')).toBeTruthy();
    expect(client.reviseUpgradePolicy).not.toHaveBeenCalled();
    fireEvent.click(within(pending).getByRole('button', { name: 'Save and approve' }));
    await waitFor(() =>
      expect(client.reviseUpgradePolicy).toHaveBeenCalledWith('t1', 'p1', 1, {
        releases: [],
        note: null,
        transitions: [{ fromReleaseId: 'r5.0', toReleaseId: 'r5.2', rule: 'forbidden', schemaMigration: 'unknown', reversible: 'unknown', note: null }],
      }),
    );
    expect(await screen.findByText('Saved as version 2.')).toBeTruthy();
  });

  it('allows a release from the older releases of a channel and leaves what is written down', async () => {
    show('administrator');
    fireEvent.change(await screen.findByLabelText('To release', { selector: '.form:not(form) select' }), { target: { value: 'r5.2' } });
    expect(screen.getByText('1 transition will be allowed:')).toBeTruthy();
    expect(screen.getAllByText('5.1 → 5.2').length).toBe(1);
  });

  it('keeps a list of requirements unknown until somebody marks it as complete', async () => {
    const client = show('administrator');
    fireEvent.click(await screen.findByRole('button', { name: 'Requirements of 5.2' }));
    fireEvent.click(screen.getByRole('button', { name: 'Add a requirement' }));
    fireEvent.change(screen.getByLabelText('Component'), { target: { value: 'postgresql' } });
    fireEvent.change(screen.getByLabelText('From version'), { target: { value: '15' } });
    fireEvent.click(screen.getByLabelText('This list is complete'));
    fireEvent.click(screen.getByRole('button', { name: 'Keep the change' }));
    expect(await screen.findByText('PostgreSQL from 15')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Save and approve' }));
    await waitFor(() =>
      expect(client.reviseUpgradePolicy).toHaveBeenCalledWith(
        't1',
        'p1',
        1,
        expect.objectContaining({
          releases: [
            {
              releaseId: 'r5.2',
              complete: true,
              needs: [{ role: null, anyOf: [{ componentKey: 'postgresql', from: '15', below: null, versions: null }] }],
              products: [],
            },
          ],
        }),
      ),
    );
  });

  it('tells two builds with one version label apart, also in a list to choose from', async () => {
    const twins = [{ ...release('5.2', '3'), id: 'r5.2b', releaseExternalId: 'lab-5.2b' }, ...releases];
    show('administrator', { listReleases: vi.fn(() => Promise.resolve(page(twins))) });
    expect(await screen.findByRole('button', { name: 'Requirements of 5.2 (lab-5.2b)' })).toBeTruthy();
    const from = screen.getByLabelText('From release');
    expect(within(from).getByRole('option', { name: '5.2 (lab-5.2)' })).toBeTruthy();
    expect(within(from).getByRole('option', { name: '5.1' })).toBeTruthy();
  });

  it('lets an Operator check the effect but not save, and a Viewer only read', async () => {
    show('operator');
    fireEvent.click(await screen.findByRole('button', { name: 'Remove 5.0 → 5.2' }));
    expect(screen.getByRole('button', { name: 'Check the effect' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Save and approve' })).toBeNull();
    cleanup();
    show('viewer');
    expect(await screen.findByText('5.0 → 5.2')).toBeTruthy();
    expect(screen.queryByRole('button')).toBeNull();
  });
});

describe('UpgradePlanPage', () => {
  it('turns chosen steps into tasks only after the list was shown', async () => {
    const plan: UpgradePlan = {
      summary: {
        id: 'pl1',
        customerId: 'c1',
        customerName: 'Hospital North',
        productId: 'p1',
        productName: 'Lab App',
        target: ref('5.2'),
        installations: 1,
        dataChanged: true,
        readable: true,
        sha256: 'b'.repeat(64),
        createdAt: '2026-12-01T00:00:00Z',
        createdByName: 'Ann',
      },
      document: {
        schemaVersion: 1,
        planId: 'pl1',
        createdAt: '2026-12-01T00:00:00Z',
        customer: { id: 'c1', externalId: 'north', name: 'Hospital North' },
        product: { id: 'p1', externalId: 'lab', name: 'Lab App' },
        answer,
        groups: { environment_first: 1 },
        installations: [installation],
        statementEn: statement,
        statementPl: '',
      },
    };
    const row = { installationId: 'i1', installationExternalId: 'inst-north', type: 'update' as const, title: 'Update 5.0 → 5.1 · inst-north', taskId: null };
    const client: UpgradePlanClient = {
      getUpgradePlan: vi.fn(() => Promise.resolve(plan)),
      downloadUpgradePlan: vi.fn(() => Promise.resolve()),
      addUpgradePlanTasks: vi.fn((_t: string, _p: string, body: { previewSha256?: string }) =>
        Promise.resolve({
          campaignId: 'cam1',
          new: 1,
          previewSha256: 'mark',
          rows: [{ ...row, status: body.previewSha256 ? ('created' as const) : ('new' as const) }],
        }),
      ),
      listCampaigns: vi.fn(() =>
        Promise.resolve({
          items: [
            { campaign: { id: 'cam1', productId: 'p1', status: 'open', title: 'Fix', subject: { identifier: 'CVE-2099-0001' } } as Campaign },
            { campaign: { id: 'cam2', productId: 'p1', status: 'verified_closed', title: 'Old', subject: { identifier: 'CVE-2099-0002' } } as Campaign },
          ],
        } as unknown as Awaited<ReturnType<UpgradePlanClient['listCampaigns']>>),
      ),
    };
    render(
      <I18nProvider>
        <UpgradePlanPage tenant={tenant('operator')} planId="pl1" client={client} />
      </I18nProvider>,
    );
    expect(await screen.findByText('Changed since then')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Download PDF' }));
    expect(client.downloadUpgradePlan).toHaveBeenCalledWith('t1', 'pl1', 'pdf', 'en');
    const pick = await screen.findByLabelText('Campaign');
    expect(within(pick).getAllByRole('option')).toHaveLength(2);
    fireEvent.change(pick, { target: { value: 'cam1' } });
    fireEvent.click(screen.getByLabelText(/^Update 5\.0 → 5\.1/));
    fireEvent.click(screen.getByRole('button', { name: 'Show the tasks' }));
    expect(await screen.findByText('1 task will be added.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Add the tasks' }));
    expect(await screen.findByText('1 task added.')).toBeTruthy();
    expect(client.addUpgradePlanTasks).toHaveBeenLastCalledWith('t1', 'pl1', {
      campaignId: 'cam1',
      steps: [{ installationId: 'i1', fromReleaseId: 'r5.0', toReleaseId: 'r5.1', type: 'update' }],
      lang: 'en',
      previewSha256: 'mark',
    });
  });
});
