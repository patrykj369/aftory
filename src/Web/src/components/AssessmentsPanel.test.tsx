// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Assessment, AssessmentHistory, AssessmentOverview } from '../api/assessments';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { AssessmentsPanel, type AssessmentsClient } from './AssessmentsPanel';

afterEach(cleanup);

const tenant = (roles: Membership['roles']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });
const ghsa = 'GHSA-5crp-9r3c-p9vr';

const revision = (over: Partial<Assessment>): Assessment => ({
  id: 'a1',
  releaseId: 'r1',
  vulnerabilityId: ghsa,
  revision: 1,
  outcome: 'not_affected',
  reason: 'The vulnerable parser is never called.',
  evidenceRefs: ['SEC-12'],
  status: 'draft',
  sbomRevisionId: null,
  createdAt: '2026-12-02T09:00:00Z',
  approvedAt: null,
  approvedBy: null,
  reviewReason: null,
  reviewRequiredAt: null,
  supersededAt: null,
  ...over,
});

const row = (over: Partial<AssessmentOverview>): AssessmentOverview => ({
  vulnerabilityId: ghsa,
  state: 'draft',
  effectiveOutcome: 'unknown',
  findings: { reported: 1, notReported: 0 },
  highestSeverity: 'high',
  current: null,
  latest: revision({}),
  ...over,
});

const client = (history: AssessmentHistory, over: Partial<AssessmentsClient> = {}): AssessmentsClient => ({
  listAssessments: vi.fn().mockResolvedValue({ items: [row({})], exploitSources: { kev: null, epss: null } }),
  getAssessmentHistory: vi.fn().mockResolvedValue(history),
  reviseAssessment: vi.fn().mockResolvedValue(revision({ revision: 2 })),
  approveAssessment: vi.fn().mockResolvedValue(revision({ status: 'approved' })),
  ...over,
});

const draftOnly: AssessmentHistory = { vulnerabilityId: ghsa, latestRevision: 1, revisions: [revision({})] };

const show = (roles: Membership['roles'], c: AssessmentsClient) =>
  render(
    <I18nProvider initialLocale="en">
      <AssessmentsPanel tenant={tenant(roles)} releaseId="r1" canEdit={roles.some((r) => r !== 'viewer')} canApprove={roles.includes('security-manager')} client={c} />
    </I18nProvider>,
  );

describe('AssessmentsPanel', () => {
  it('shows a draft as unknown and lets only a Security Manager approve it, with the impact', async () => {
    const c = client(draftOnly);
    show(['security-manager'], c);

    const table = await screen.findByRole('table');
    expect(within(table).getByText('Draft waiting')).toBeTruthy();
    expect(within(table).getByText('Unknown')).toBeTruthy();
    fireEvent.click(within(table).getByRole('button', { name: 'Decide' }));

    expect(await screen.findByText(/changes this release from Unknown to Not affected/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Approve revision 1' }));
    await waitFor(() => expect(c.approveAssessment).toHaveBeenCalledWith('t1', expect.objectContaining({ id: 'a1', revision: 1 })));
    expect(await screen.findByText('Approved. The decision is in force.')).toBeTruthy();
  });

  it('tells an operator who approves instead of offering the button', async () => {
    show(['operator'], client(draftOnly));

    fireEvent.click(await screen.findByRole('button', { name: 'Decide' }));

    expect(await screen.findByText('Only a Security Manager can approve it.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Approve/ })).toBeNull();
  });

  it('writes a new revision on top of the latest and needs evidence for a closing outcome', async () => {
    const c = client(draftOnly);
    show(['operator'], c);
    fireEvent.click(await screen.findByRole('button', { name: 'Decide' }));
    const save = await screen.findByRole('button', { name: 'Save as draft revision 2' });

    fireEvent.change(screen.getByLabelText(/Evidence references/), { target: { value: '' } });
    expect((save as HTMLButtonElement).disabled).toBe(true);
    fireEvent.click(screen.getByLabelText('Affected'));
    fireEvent.change(screen.getByLabelText(/Reason/), { target: { value: 'Shipped and reachable from the import endpoint.' } });
    fireEvent.click(save);

    await waitFor(() =>
      expect(c.reviseAssessment).toHaveBeenCalledWith('t1', 'r1', ghsa, 1, {
        outcome: 'affected',
        reason: 'Shipped and reachable from the import endpoint.',
        evidenceRefs: [],
      }),
    );
  });

  it('reloads when someone else wrote meanwhile', async () => {
    const c = client(draftOnly, { reviseAssessment: vi.fn().mockRejectedValue(new ApiError(412)) });
    show(['security-manager'], c);
    fireEvent.click(await screen.findByRole('button', { name: 'Decide' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Save as draft revision 2' }));

    expect(await screen.findByText(/Someone changed this assessment meanwhile/)).toBeTruthy();
    // The notice shows before the reload is issued; wait for it instead of racing it.
    await vi.waitFor(() => expect(c.getAssessmentHistory).toHaveBeenCalledTimes(2));
  });

  it('shows a decision sent back to review as unknown, with the reason', async () => {
    const flagged = revision({ status: 'review_required', outcome: 'affected', reviewReason: 'sbom_changed', reviewRequiredAt: '2026-12-02T10:00:00Z' });
    const c = client(
      { vulnerabilityId: ghsa, latestRevision: 1, revisions: [flagged] },
      { listAssessments: vi.fn().mockResolvedValue({ items: [row({ state: 'review_required', current: flagged, latest: flagged })], exploitSources: { kev: null, epss: null } }) },
    );
    show(['viewer'], c);

    expect(await screen.findByText('The SBOM of the release changed after this decision.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Details' }));
    expect(await screen.findByText(/Last approved as Affected, now waiting for review/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Save as draft/ })).toBeNull();
  });
});
