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
      <AssessmentsPanel
        tenant={tenant(roles)}
        releaseId="r1"
        canEdit={roles.some((r) => r !== 'viewer')}
        canApprove={roles.includes('security-manager')}
        client={c}
      />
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

  it('opens the vulnerability the address asks for, with the way back to the alert', async () => {
    render(
      <I18nProvider initialLocale="en">
        <AssessmentsPanel tenant={tenant(['security-manager'])} releaseId="r1" canEdit canApprove asked={ghsa} alertId="a1" client={client(draftOnly)} />
      </I18nProvider>,
    );
    const heading = await screen.findByRole('heading', { name: ghsa });
    await waitFor(() => expect(document.activeElement).toBe(heading));
    expect(screen.getByRole('link', { name: 'Back to the alert' }).getAttribute('href')).toBe('/security-alerts/a1');
  });

  it('tells an operator who approves instead of offering the button', async () => {
    show(['operator'], client(draftOnly));

    fireEvent.click(await screen.findByRole('button', { name: 'Decide' }));

    expect(await screen.findByText('Only a security manager can approve it.')).toBeTruthy();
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
      {
        listAssessments: vi
          .fn()
          .mockResolvedValue({ items: [row({ state: 'review_required', current: flagged, latest: flagged })], exploitSources: { kev: null, epss: null } }),
      },
    );
    show(['viewer'], c);

    expect(await screen.findByText('The SBOM of the release changed after this decision.')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Details' }));
    expect(await screen.findByText(/Last approved as Affected, now waiting for review/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Save as draft/ })).toBeNull();
  });

  it('offers the decision made under the other identifier as the start of a draft', async () => {
    const cve = 'CVE-2024-21907';
    const approved = revision({ id: 'a9', status: 'approved', outcome: 'affected', reason: 'Shipped and reachable.', evidenceRefs: ['SEC-7'], revision: 3 });
    const open = row({ vulnerabilityId: cve, state: 'unassessed', latest: null, linked: [{ vulnerabilityId: ghsa, approved }] });
    const c = client(
      { vulnerabilityId: cve, latestRevision: 0, revisions: [] },
      { listAssessments: vi.fn().mockResolvedValue({ items: [open], exploitSources: { kev: null, epss: null } }) },
    );
    show(['operator'], c);
    fireEvent.click(await screen.findByRole('button', { name: 'Decide' }));
    expect(await screen.findByText(/For this release GHSA-5crp-9r3c-p9vr/)).toBeTruthy();
    expect(c.reviseAssessment).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Fill in from that decision' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save as draft revision 1' }));

    await waitFor(() =>
      expect(c.reviseAssessment).toHaveBeenCalledWith('t1', 'r1', cve, 0, {
        outcome: 'affected',
        reason: expect.stringMatching(/^Shipped and reachable\.\n.*GHSA-5crp-9r3c-p9vr.*3/),
        evidenceRefs: ['SEC-7', `assessment:${ghsa}/r3`],
      }),
    );
  });

  it('shows the link but offers nothing to a viewer or when the other identifier has no decision', async () => {
    const list = (approved: Assessment | null) => ({
      listAssessments: vi.fn().mockResolvedValue({
        items: [row({ state: 'unassessed', latest: null, linked: [{ vulnerabilityId: 'CVE-2024-21907', approved }] })],
        exploitSources: { kev: null, epss: null },
      }),
    });
    const empty: AssessmentHistory = { vulnerabilityId: ghsa, latestRevision: 0, revisions: [] };
    show(['viewer'], client(empty, list(revision({ status: 'approved' }))));
    expect((await screen.findByRole('link', { name: 'CVE-2024-21907' })).getAttribute('href')).toBe('/vulnerabilities?vulnerabilityId=CVE-2024-21907');
    fireEvent.click(screen.getByRole('button', { name: 'Details' }));
    await screen.findByText(/In force/);
    expect(screen.queryByRole('button', { name: 'Fill in from that decision' })).toBeNull();

    cleanup();
    show(['operator'], client(empty, list(null)));
    fireEvent.click(await screen.findByRole('button', { name: 'Decide' }));
    await screen.findByRole('button', { name: 'Save as draft revision 1' });
    expect(screen.queryByRole('button', { name: 'Fill in from that decision' })).toBeNull();
  });

  it('offers the linked decision for an identifier the scanner did not report for this release', async () => {
    const cve = 'CVE-2024-21907';
    const fixed = revision({ status: 'approved', outcome: 'fixed', reason: 'Ships the fixed version.' });
    const c = client(
      { vulnerabilityId: cve, latestRevision: 0, revisions: [] },
      {
        listAssessments: vi.fn().mockResolvedValue({
          items: [row({ state: 'approved', effectiveOutcome: 'fixed', current: fixed, latest: fixed, linked: [{ vulnerabilityId: cve, approved: null }] })],
          exploitSources: { kev: null, epss: null },
        }),
      },
    );
    show(['operator'], c);
    await screen.findByRole('table');
    fireEvent.change(screen.getByPlaceholderText('CVE-2026-12345'), { target: { value: cve } });
    fireEvent.click(screen.getByRole('button', { name: 'Open' }));

    expect(await screen.findByText(/For this release GHSA-5crp-9r3c-p9vr was decided as: Fixed/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Fill in from that decision' }));
    expect((screen.getByLabelText('Fixed') as HTMLInputElement).checked).toBe(true);
  });

  it('says that a decision under a confirmed identifier counts here too', async () => {
    const cve = 'CVE-2024-21907';
    const approved = revision({ vulnerabilityId: ghsa, status: 'approved', outcome: 'affected' });
    const shown = row({
      vulnerabilityId: cve,
      state: 'approved',
      effectiveOutcome: 'affected',
      current: approved,
      latest: null,
      linked: [{ vulnerabilityId: ghsa, approved, confirmed: true }],
    });
    const c = client(
      { vulnerabilityId: cve, latestRevision: 0, revisions: [] },
      { listAssessments: vi.fn().mockResolvedValue({ items: [shown], exploitSources: { kev: null, epss: null } }) },
    );
    show(['operator'], c);
    expect(await screen.findByText(`Decided under ${ghsa}.`)).toBeTruthy();
    expect(screen.getByText(/Counted together with/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Details' }));
    expect(await screen.findByText('It counts for this identifier too.')).toBeTruthy();
  });

  it('shows differing decisions of confirmed identifiers as unknown and asks for a new one', async () => {
    const own = revision({ status: 'approved', outcome: 'fixed' });
    const other = revision({ id: 'a9', vulnerabilityId: 'CVE-2024-21907', status: 'approved', outcome: 'affected' });
    const shown = row({
      state: 'disagree',
      effectiveOutcome: 'unknown',
      current: null,
      latest: own,
      linked: [{ vulnerabilityId: 'CVE-2024-21907', approved: other, confirmed: true }],
    });
    const c = client(
      { vulnerabilityId: ghsa, latestRevision: 1, revisions: [own] },
      { listAssessments: vi.fn().mockResolvedValue({ items: [shown], exploitSources: { kev: null, epss: null } }) },
    );
    show(['operator'], c);
    expect(await screen.findByText('Assessments differ')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /Decide|Details/ }));
    const inForce = await screen.findByText(/In force/);
    expect(inForce.parentElement?.textContent).toContain('Unknown');
    expect(screen.getAllByText('The joined identifiers have different assessments. Approve a new one here.').length).toBeGreaterThan(1);
  });
});
