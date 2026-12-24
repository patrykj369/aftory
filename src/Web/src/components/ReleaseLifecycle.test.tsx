// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { InstallationLifecycle, LifecyclePolicy, PolicyView, ProductLifecycle, Verdict } from '../api/lifecycle';
import { I18nProvider } from '../i18n/I18nProvider';
import { InstallationLifecyclePanel, ProductLifecyclePanel, type LifecycleClient } from './ReleaseLifecycle';

afterEach(cleanup);

/** The element itself must exist; a missing one fails the test with a clear message. */
const must = <T,>(value: T | null | undefined, what: string): T => {
  if (value === null || value === undefined) throw new Error(`missing ${what}`);
  return value;
};

const tenant = (roles: Membership['roles']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const b101 = { id: 'r1', releaseExternalId: 'lab-app-b101', versionLabel: '1.0.1' };
const b102 = { id: 'r2', releaseExternalId: 'lab-app-b102', versionLabel: '1.0.2' };

const verdict = (over: Partial<Verdict>): Verdict => ({
  channel: 'stable',
  supportState: 'supported',
  updateState: 'current',
  reasons: [],
  policyRevision: 1,
  supportUntil: null,
  recommendedReleaseId: 'r2',
  updateDeadline: null,
  exceptionUntil: null,
  ...over,
});

const revision = (over: Partial<LifecyclePolicy>): LifecyclePolicy => ({
  id: 'p1',
  productId: 'prod',
  revision: 1,
  effectiveFrom: '2026-12-01T10:00:00Z',
  inEffect: true,
  channels: [
    {
      name: 'stable',
      isDefault: true,
      releases: [
        { releaseId: 'r1', supportUntil: '2026-12-03T00:00:00Z' },
        { releaseId: 'r2', supportUntil: null },
      ],
      recommendedReleaseId: 'r2',
      allowedReleaseIds: [],
      updateDeadline: '2027-01-01T00:00:00Z',
    },
  ],
  exceptions: [],
  note: null,
  createdAt: '2026-12-01T10:00:00Z',
  approvedBy: 'u1',
  ...over,
});

const client = (policy: PolicyView, matrix: ProductLifecycle, over: Partial<LifecycleClient> = {}): LifecycleClient => ({
  getLifecyclePolicy: vi.fn().mockResolvedValue(policy),
  getProductLifecycle: vi.fn().mockResolvedValue(matrix),
  reviseLifecyclePolicy: vi.fn().mockResolvedValue(revision({ revision: 2 })),
  getInstallationLifecycle: vi.fn(),
  setInstallationChannel: vi.fn(),
  listInstallations: vi.fn().mockResolvedValue({ items: [], page: { total: 0, nextCursor: null } }),
  ...over,
});

const noPolicy: PolicyView = { inEffect: null, latestRevision: 0, revisions: [], evaluatedAt: '2026-12-04T12:00:00Z' };
const unknownMatrix: ProductLifecycle = {
  productId: 'prod',
  policyRevision: null,
  channels: [],
  releases: [b101, b102].map((release) => ({
    release,
    channels: [verdict({ channel: null, supportState: 'unknown', updateState: 'unknown', reasons: ['no_policy'], policyRevision: null })],
  })),
  evaluatedAt: '2026-12-04T12:00:00Z',
};

describe('ProductLifecyclePanel', () => {
  it('says plainly that without a policy every release is unknown, and lets a Security Manager create one', async () => {
    render(
      <I18nProvider initialLocale="en">
        <ProductLifecyclePanel tenant={tenant(['security-manager'])} productId="prod" client={client(noPolicy, unknownMatrix)} />
      </I18nProvider>,
    );
    expect(await screen.findByText(/no lifecycle policy yet/)).toBeTruthy();
    expect(screen.getAllByText('Support unknown')).toHaveLength(2);
    expect(screen.getAllByText('No lifecycle policy for this product')).toHaveLength(2);
    expect(screen.getByText(/does not mean that a release is affected/)).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Create policy' })).toBeTruthy();
  });

  it('shows end of support and an overdue update per channel, and the scheduled revision', async () => {
    const policy: PolicyView = {
      inEffect: revision({}),
      latestRevision: 2,
      revisions: [revision({ id: 'p2', revision: 2, inEffect: false, effectiveFrom: '2027-02-01T00:00:00Z' }), revision({})],
      evaluatedAt: '2026-12-04T12:00:00Z',
    };
    const matrix: ProductLifecycle = {
      productId: 'prod',
      policyRevision: 1,
      channels: ['stable'],
      releases: [
        { release: b101, channels: [verdict({ supportState: 'eol', updateState: 'overdue', reasons: ['support_ended', 'deadline_passed'] })] },
        { release: b102, channels: [verdict({ reasons: ['recommended_release', 'no_support_end_announced'] })] },
      ],
      evaluatedAt: '2026-12-04T12:00:00Z',
    };
    render(
      <I18nProvider initialLocale="pl">
        <ProductLifecyclePanel tenant={tenant(['viewer'])} productId="prod" client={client(policy, matrix)} />
      </I18nProvider>,
    );
    const row = must((await screen.findByText('lab-app-b101')).closest('tr'), 'row');
    expect(within(row).getByText('Koniec wsparcia').className).toContain('tag--affected');
    expect(within(row).getByText('Zaległa aktualizacja').className).toContain('tag--affected');
    expect(within(row).getByText('Termin aktualizacji minął')).toBeTruthy();
    const current = must(screen.getByText('lab-app-b102').closest('tr'), 'row');
    expect(within(current).getByText('Wspierane')).toBeTruthy();
    // Reasons that only repeat the state are not listed again.
    expect(within(current).queryByText('Koniec wsparcia nieogłoszony')).toBeNull();
    expect(screen.getByText(/Wersja 2 zacznie obowiązywać/)).toBeTruthy();
    // A viewer sees the policy but cannot change it.
    expect(screen.queryByRole('button', { name: 'Zmień politykę' })).toBeNull();
  });

  it('keeps operators out of the editor, because saving approves the revision', async () => {
    render(
      <I18nProvider initialLocale="en">
        <ProductLifecyclePanel tenant={tenant(['operator'])} productId="prod" client={client(noPolicy, unknownMatrix)} />
      </I18nProvider>,
    );
    await screen.findByText(/no lifecycle policy yet/);
    expect(screen.queryByRole('button', { name: 'Create policy' })).toBeNull();
  });

  it('saves a new revision against the latest one and shows the field errors of a refused one', async () => {
    const policy: PolicyView = { inEffect: revision({}), latestRevision: 1, revisions: [revision({})], evaluatedAt: '2026-12-04T12:00:00Z' };
    const matrix: ProductLifecycle = { ...unknownMatrix, policyRevision: 1, channels: ['stable'] };
    const revise = vi
      .fn()
      .mockRejectedValueOnce(new ApiError(400, undefined, { 'channels[0].recommendedReleaseId': ["Must be one of the channel's releases."] }))
      .mockResolvedValueOnce(revision({ revision: 2 }));
    const api = client(policy, matrix, { reviseLifecyclePolicy: revise });
    render(
      <I18nProvider initialLocale="en">
        <ProductLifecyclePanel tenant={tenant(['administrator'])} productId="prod" client={api} />
      </I18nProvider>,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Change policy' }));
    fireEvent.click(must(screen.getAllByRole('checkbox', { name: /Allowed to stay on/ })[0], 'checkbox'));
    fireEvent.click(screen.getByRole('button', { name: 'Save and approve' }));
    expect(await screen.findByText('channels[0].recommendedReleaseId')).toBeTruthy();
    expect(revise).toHaveBeenCalledWith('t1', 'prod', 1, expect.objectContaining({ exceptions: [] }));
    const sent = revise.mock.calls[0]?.[3] as { channels: { allowedReleaseIds: string[]; recommendedReleaseId: string }[] };
    expect(sent.channels[0]?.allowedReleaseIds).toEqual(['r1']);
    expect(sent.channels[0]?.recommendedReleaseId).toBe('r2');

    fireEvent.click(screen.getByRole('button', { name: 'Save and approve' }));
    expect(await screen.findByText('Revision 2 saved and approved.')).toBeTruthy();
    await waitFor(() => expect(api.getLifecyclePolicy).toHaveBeenCalledTimes(2));
  });

  it('explains a conflict with a newer revision instead of overwriting it', async () => {
    const policy: PolicyView = { inEffect: revision({}), latestRevision: 1, revisions: [revision({})], evaluatedAt: '2026-12-04T12:00:00Z' };
    const api = client(policy, unknownMatrix, { reviseLifecyclePolicy: vi.fn().mockRejectedValue(new ApiError(412)) });
    render(
      <I18nProvider initialLocale="en">
        <ProductLifecyclePanel tenant={tenant(['security-manager'])} productId="prod" client={api} />
      </I18nProvider>,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Change policy' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save and approve' }));
    expect(await screen.findByText(/saved a newer revision meanwhile/)).toBeTruthy();
  });
});

describe('InstallationLifecyclePanel', () => {
  const judged: InstallationLifecycle = {
    installationId: 'i1',
    productId: 'prod',
    channel: null,
    supportState: 'eol',
    updateState: 'overdue',
    policyRevision: 1,
    nodes: [
      {
        nodeId: 'n1',
        nodeExternalId: 'a1',
        evidenceState: 'verified_observation',
        release: b101,
        verdict: verdict({ supportState: 'eol', updateState: 'overdue', reasons: ['support_ended', 'deadline_passed'] }),
      },
      {
        nodeId: 'n2',
        nodeExternalId: 'a2',
        evidenceState: 'missing',
        release: null,
        verdict: verdict({ supportState: 'unknown', updateState: 'unknown', reasons: ['release_unknown'] }),
      },
    ],
    evaluatedAt: '2026-12-04T12:00:00Z',
  };

  it('judges each node from verified evidence and never hides a known problem behind an unknown node', async () => {
    render(
      <I18nProvider initialLocale="en">
        <InstallationLifecyclePanel
          tenant={tenant(['viewer'])}
          installationId="i1"
          editable={false}
          client={client(noPolicy, unknownMatrix, { getInstallationLifecycle: vi.fn().mockResolvedValue(judged) })}
        />
      </I18nProvider>,
    );
    const a2 = must((await screen.findByText('a2')).closest('tr'), 'row');
    expect(within(a2).getByText('Not measured')).toBeTruthy();
    expect(within(a2).getByText('The running release is not verified')).toBeTruthy();
    const heading = must(screen.getByRole('heading', { name: 'Support and updates' }).parentElement, 'header');
    expect(within(heading).getByText('End of support')).toBeTruthy();
    expect(within(heading).getByText('Update overdue')).toBeTruthy();
    expect(screen.getAllByText('Default channel').length).toBeGreaterThan(0);
    expect(screen.queryByRole('button', { name: 'Set channel' })).toBeNull();
  });

  it('lets an operator move the installation to another channel', async () => {
    const setChannel = vi.fn().mockResolvedValue({ id: 'i1', channel: 'lts' });
    const get = vi
      .fn()
      .mockResolvedValueOnce(judged)
      .mockResolvedValueOnce({ ...judged, channel: 'lts', supportState: 'unknown', updateState: 'unknown' });
    render(
      <I18nProvider initialLocale="en">
        <InstallationLifecyclePanel
          tenant={tenant(['operator'])}
          installationId="i1"
          editable
          client={client(noPolicy, unknownMatrix, { getInstallationLifecycle: get, setInstallationChannel: setChannel })}
        />
      </I18nProvider>,
    );
    fireEvent.change(await screen.findByLabelText('Channel'), { target: { value: 'lts' } });
    fireEvent.click(screen.getByRole('button', { name: 'Set channel' }));
    await waitFor(() => expect(setChannel).toHaveBeenCalledWith('t1', 'i1', 'lts'));
    expect(await screen.findByText('lts')).toBeTruthy();
  });
});
