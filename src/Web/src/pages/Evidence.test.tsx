// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { EvidenceDetail } from '../api/impact';
import { I18nProvider } from '../i18n/I18nProvider';
import { Evidence } from './Evidence';

afterEach(cleanup);

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] };

const detail = (): EvidenceDetail => ({
  observation: {
    id: 'o1',
    eventId: 'host-7f3a9c-run-0852',
    recheckOf: null,
    recheckable: false,
    offlineKeyId: null,
    kind: 'runtime',
    installationExternalId: 'lab-install-01',
    nodeExternalId: 'lab-node-A',
    installationId: 'i1',
    nodeId: 'n1',
    resolvedVia: 'identity',
    observedAt: '2026-12-02T08:52:00Z',
    receivedAt: '2026-12-02T08:52:04Z',
    processStartedAt: '2026-12-02T07:00:00Z',
    method: 'application-runtime-manifest-v1',
    claimedReleaseExternalId: 'lab-app-b102',
    validation: 'accepted',
    validationReasons: [],
    sourceTrustRevision: 4,
    policyRevision: 2,
    recognition: {
      algorithm: 'release-recognition-v1',
      status: 'recognised',
      releaseId: 'r3',
      releaseExternalId: 'lab-app-b103',
      releaseVersionLabel: '1.4.2',
      quality: 'verified_observation',
      reasons: ['all_artifacts_match', 'claimed_release_differs'],
      flaggedArtifacts: [],
      recognisedAt: '2026-12-02T08:52:04Z',
    },
  },
  source: { id: 's1', name: 'Lab runtime collector', type: 'collector', status: 'suspended' },
});

const renderPage = (getEvidence: () => Promise<EvidenceDetail>) =>
  render(
    <I18nProvider initialLocale="en">
      <Evidence tenant={tenant} evidenceId="o1" client={{ getEvidence: vi.fn(getEvidence) }} />
    </I18nProvider>,
  );

describe('Evidence', () => {
  it('shows what was observed, how it was judged and by which source', async () => {
    renderPage(() => Promise.resolve(detail()));

    expect(await screen.findByText('host-7f3a9c-run-0852')).toBeTruthy();
    expect(screen.getByText('Release lab-app-b103 (1.4.2)')).toBeTruthy();
    expect(screen.getByText('The sender claimed another release; the artifacts decided.')).toBeTruthy();
    expect(screen.getByText('Lab runtime collector')).toBeTruthy();
    expect(screen.getByText(/no longer active/)).toBeTruthy();
    expect(screen.getByText('Source trust revision 4, policy revision 2, recognition release-recognition-v1.')).toBeTruthy();
  });

  it('says when the observation is not in the organisation', async () => {
    renderPage(() => Promise.reject(new ApiError(404, 'Not found')));

    expect((await screen.findByRole('alert')).textContent).toMatch(/does not exist in your organisation/);
  });
});
