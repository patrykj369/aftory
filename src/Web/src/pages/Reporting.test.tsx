// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { readSummary, summaryHref, type CraMaterial, type RemediationAdvice, type ReportBrief } from '../api/reporting';
import { CraMaterialPanel } from '../components/CraMaterialPanel';
import { RemediationAdvicePanel } from '../components/RemediationAdvicePanel';
import { I18nProvider } from '../i18n/I18nProvider';
import { messages, type Locale } from '../i18n/messages';
import { aiAnswer, aiClient, noAi } from '../testing/ai';
import { ReportSummary } from './ReportSummary';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
  vi.unstubAllGlobals();
});

const member = (role: Membership['roles'][number]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] });

const inside = (node: ReactNode, locale: Locale = 'en') => render(<I18nProvider initialLocale={locale}>{node}</I18nProvider>);

const brief: ReportBrief = {
  subject: 'campaign_report',
  audience: 'management',
  outcome: 'found',
  unit: 'installations',
  inScope: 12,
  found: 2,
  undecided: 3,
  settled: 7,
  scope: [{ kind: 'campaign', id: 'c1', name: 'Billing fix' }],
  facts: [
    { id: 'scope', code: 'scope', values: { count: '12', unit: 'installations' } },
    { id: 'closure', code: 'closure', values: { result: 'blocked', blocking: '5' } },
    { id: 'due', code: 'due', values: { at: '2027-01-15T12:00:00Z', passed: 'no' } },
    { id: 'gap-observation-stale', code: 'gap_reason', values: { reason: 'observation_stale', count: '4' } },
  ],
  rows: [],
  totalRows: 5,
  limits: [{ code: 'snapshot', count: null }],
  algorithm: 'installation-v1',
  policyRevision: 2,
  asOf: '2026-12-22T17:00:00Z',
  snapshot: true,
  sha256: 'ab'.repeat(32),
};

const advice: RemediationAdvice = {
  scope: [
    { kind: 'product', id: 'p1', name: 'Billing' },
    { kind: 'vulnerability', id: 'CVE-2026-0001', name: 'CVE-2026-0001' },
  ],
  inScope: 4,
  affected: 1,
  undecided: 2,
  settled: 1,
  steps: [
    { action: 'open_campaign', reasons: ['no_open_campaign'], count: 1, unit: 'products', records: [{ kind: 'product', id: 'p1', name: 'Billing' }], total: 1 },
    {
      action: 'collect_runtime_evidence',
      reasons: ['evidence_missing', 'restart_needed'],
      count: 7,
      unit: 'installations',
      records: [{ kind: 'installation', id: 'i1', name: 'nord-old' }],
      total: 7,
    },
  ],
  limits: [],
  algorithm: 'remediation-rules-v1',
  policyRevision: 2,
  asOf: '2026-12-22T17:00:00Z',
};

const material: CraMaterial = {
  caseId: 'k1',
  stage: 'early_warning',
  kind: 'vulnerability',
  vulnerabilityId: 'CVE-2026-0001',
  fields: [
    { key: 'vulnerability', state: 'recorded', values: ['CVE-2026-0001'], record: { kind: 'vulnerability', id: 'CVE-2026-0001', name: 'CVE-2026-0001' } },
    { key: 'member_states', state: 'missing', values: [], record: null },
  ],
  guide: 'Guide 1.1',
  asOf: '2026-12-22T17:00:00Z',
};

describe('Report summary', () => {
  const show = (get: ReturnType<typeof vi.fn>, ai = noAi, locale: Locale = 'en', role: Membership['roles'][number] = 'operator') => {
    window.history.replaceState(null, '', summaryHref({ subject: 'campaign_report', reportId: 'r1' }));
    return inside(<ReportSummary tenant={member(role)} client={{ getReportBrief: get as never }} aiClient={ai} aiPollMs={5} />, locale);
  };

  it('shows the facts with AI off, to a viewer too, and asks again for another reader', async () => {
    const get = vi.fn(() => Promise.resolve(brief));
    show(get, noAi, 'en', 'viewer');
    expect((await screen.findByText('Closing the campaign')).parentElement?.textContent).toContain('installations in the way: 5');
    expect(screen.getByText('What is missing: The last measurement has expired').parentElement?.textContent).toContain('4');
    expect(screen.getByRole('link', { name: 'Billing fix' }).getAttribute('href')).toBe('/campaigns/c1');
    expect(screen.queryByText('Summary text')).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: 'Technical' }));
    await waitFor(() => expect(get).toHaveBeenLastCalledWith('t1', { subject: 'campaign_report', reportId: 'r1' }, 'technical', expect.anything()));
    expect(window.location.search).toBe('?subject=campaign_report&audience=technical&reportId=r1');
  });

  it('copies the facts as plain text and says when copying is not possible', async () => {
    const writeText = vi.fn(() => Promise.resolve());
    vi.stubGlobal('navigator', { ...navigator, clipboard: { writeText } });
    show(vi.fn(() => Promise.resolve(brief)));
    fireEvent.click(await screen.findByRole('button', { name: 'Copy as text' }));
    expect(await screen.findByText('Copied.')).toBeTruthy();
    const text = (writeText.mock.calls as unknown as string[][])[0]?.[0] ?? '';
    expect(text).toContain('Affected: 2\nUndecided: 3\nSettled: 7');
    expect(text).toContain(`SHA-256 ${brief.sha256 ?? ''}`);

    vi.stubGlobal('navigator', { ...navigator, clipboard: undefined });
    fireEvent.click(screen.getByRole('button', { name: 'Copy as text' }));
    expect(await screen.findByText(/Copying failed/)).toBeTruthy();
  });

  it('keeps the words of a model apart, names their sources and marks a number to check', async () => {
    const ai = aiClient(
      'report_narrative',
      aiAnswer(
        {
          summary: 'Two installations are still affected.',
          points: [
            { text: 'Five installations hold the closing up.', sources: ['closure'] },
            { text: 'There are 12 in scope.', sources: ['due'], review: 'number_source' },
          ],
        },
        { feature: 'report_narrative' },
        { sources: ['closure', 'due'].map((id) => ({ id, kind: 'report_fact', url: null, record: null })) },
      ),
    );
    show(
      vi.fn(() => Promise.resolve(brief)),
      ai,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Write a text' }));
    const first = (await screen.findByText(/hold the closing up/)).closest('li');
    expect(first?.textContent).toContain('Closing the campaign');
    expect(first?.textContent).not.toContain('Check this number');
    expect(screen.getByText(/There are 12 in scope/).closest('li')?.textContent).toContain('Check this number');
    expect(ai.requestAiTask).toHaveBeenCalledWith('t1', 'report_narrative', { audience: 'management', subject: 'campaign_report', reportId: 'r1' }, 'en');
  });

  it('says a report is not there without saying whose it is, and never calls an empty scope safe', async () => {
    const { unmount } = show(vi.fn(() => Promise.reject(new ApiError(404, 'Not found'))));
    expect((await screen.findByRole('alert')).textContent).toBe('Your organisation has no such record. Check the identifier and the scope.');
    unmount();
    show(
      vi.fn(() => Promise.resolve({ ...brief, outcome: 'no_data' as const, facts: [], limits: [{ code: 'integrity_failed', count: null }] })),
      aiClient('report_narrative', aiAnswer(null)),
      'pl',
    );
    expect(await screen.findByText(/To nie znaczy, że jest bezpiecznie/)).toBeTruthy();
    expect(screen.queryByText('Tekst podsumowania')).toBeNull();
  });

  it('reads only what an address may hold', () => {
    expect(readSummary('?subject=salaries')).toBeNull();
    expect(readSummary('?subject=vulnerability&vulnerabilityId=CVE-1&audience=boss&x=1')).toEqual({
      scope: { subject: 'vulnerability', vulnerabilityId: 'CVE-1' },
      audience: 'management',
    });
  });
});

describe('Proposed next steps', () => {
  const client = (value: RemediationAdvice) => ({
    getCampaignAdvice: vi.fn(() => Promise.resolve(value)),
    getVulnerabilityAdvice: vi.fn(() => Promise.resolve(value)),
  });

  it('gives each step its reason, its records and the screen where a person does it, and starts nothing', async () => {
    inside(<RemediationAdvicePanel tenant={member('viewer')} scope={{ vulnerabilityId: 'CVE-2026-0001' }} client={client(advice)} aiClient={noAi} />);
    const open = (await screen.findByText('Consider a campaign')).closest('li') as HTMLElement;
    expect(within(open).getByRole('link', { name: 'New campaign' }).getAttribute('href')).toBe('/campaigns?vulnerabilityId=CVE-2026-0001&productId=p1');
    const measure = screen.getByText('Measure what is really running').closest('li') as HTMLElement;
    expect(measure.textContent).toContain('and 6 more');
    expect(within(measure).getByRole('link', { name: 'nord-old' }).getAttribute('href')).toBe('/installations/i1');
    expect(screen.queryAllByRole('button')).toHaveLength(0);
  });

  it('never words an empty scope as safe', async () => {
    inside(
      <RemediationAdvicePanel tenant={member('viewer')} scope={{ campaignId: 'c1' }} client={client({ ...advice, inScope: 0, steps: [] })} aiClient={noAi} />,
      'pl',
    );
    expect(await screen.findByText(/To nie znaczy, że jest bezpiecznie/)).toBeTruthy();
  });

  it('leaves the whole list in place when a model explains only a part of it', async () => {
    const ai = aiClient(
      'remediation_advice',
      aiAnswer(
        { summary: 'Evidence comes first.', points: [{ text: 'Measure them before anything else.', sources: ['collect-runtime-evidence'] }] },
        { feature: 'remediation_advice' },
        { sources: [{ id: 'collect-runtime-evidence', kind: 'proposed_step', url: null, record: null }] },
      ),
    );
    inside(<RemediationAdvicePanel tenant={member('operator')} scope={{ campaignId: 'c1' }} client={client(advice)} aiClient={ai} aiPollMs={5} />);
    fireEvent.click(await screen.findByRole('button', { name: 'Explain the steps' }));
    expect((await screen.findByText(/before anything else/)).closest('li')?.textContent).toContain('Measure what is really running');
    expect(screen.getByText('Consider a campaign')).toBeTruthy();
    expect(ai.requestAiTask).toHaveBeenCalledWith('t1', 'remediation_advice', { campaignId: 'c1' }, 'en');
  });
});

describe('CRA material', () => {
  const show = (role: Membership['roles'][number], ai = noAi) => {
    const getCraMaterial = vi.fn((_: string, __: string, stage: CraMaterial['stage']) => Promise.resolve({ ...material, stage }));
    inside(<CraMaterialPanel tenant={member(role)} caseId="k1" client={{ getCraMaterial }} aiClient={ai} aiPollMs={5} />);
    return getCraMaterial;
  };

  it('tells recorded fields from missing ones and changes the stage', async () => {
    const get = show('viewer');
    expect((await screen.findByText('Member states')).closest('tr')?.textContent).toContain('Missing');
    fireEvent.click(screen.getByRole('button', { name: 'Final report' }));
    await waitFor(() => expect(get).toHaveBeenLastCalledWith('t1', 'k1', 'final_report', expect.anything()));
  });

  it('says which releases still need a decision and names the linked identifier', async () => {
    const open: CraMaterial = {
      ...material,
      linked: [{ vulnerabilityId: 'GHSA-xxxx-yyyy-zzzz', assessedReleases: 1 }],
      fields: [
        { key: 'versions', state: 'recorded', values: ['1.4.0'], record: null, toCheck: ['1.4.1 (app-b103)'] },
        { key: 'corrective_measure', state: 'recorded', values: ['1.4.1 (app-b102)'], record: null, toCheck: ['1.4.1 (app-b102)'] },
      ],
    };
    inside(<CraMaterialPanel tenant={member('viewer')} caseId="k1" client={{ getCraMaterial: () => Promise.resolve(open) }} aiClient={noAi} aiPollMs={5} />);
    expect(await screen.findByText(/No approved decision yet: 1\.4\.1 \(app-b103\)/)).toBeTruthy();
    expect(screen.getByText('No approved decision says that 1.4.1 (app-b102) is fixed.')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'GHSA-xxxx-yyyy-zzzz' })).toBeTruthy();
  });

  it('offers wording only to the roles that record the case', async () => {
    const answer = aiAnswer({ text: 'The case is about CVE-2026-0001.', notes: ['Check the dates.'] }, { feature: 'cra_draft' });
    show('operator', aiClient('cra_draft', answer));
    await screen.findByText('Member states');
    expect(screen.queryByText('Help with the wording')).toBeNull();
    cleanup();

    const ai = aiClient('cra_draft', answer);
    show('security-manager', ai);
    fireEvent.click(await screen.findByRole('button', { name: 'Draft the wording' }));
    const gaps = (await screen.findByText('Still to be written')).nextElementSibling;
    expect(gaps?.textContent).toBe('Member states');
    expect(ai.requestAiTask).toHaveBeenCalledWith('t1', 'cra_draft', { caseId: 'k1', stage: 'early_warning' }, 'en');
  });
});

describe('texts', () => {
  it('has words in both languages for every step, reason, fact and field the server may send', () => {
    const codes = {
      'advice.action.':
        'check_advisory assess_releases find_fixed_release open_campaign update_installations decide_new_installations collect_runtime_evidence identify_release confirm_topology compute_plan finish_overdue_tasks contact_customers review_exceptions check_reporting review_closure',
      'advice.reason.':
        'no_advisory no_fix_in_source advisory_withdrawn not_assessed review_required no_fixed_release no_open_campaign runs_affected_release new_installations evidence_missing restart_needed release_not_recognised topology_open no_plan plan_out_of_date tasks_overdue no_contact_recorded exceptions_ending known_exploited closure_holds',
      'summary.fact.':
        'customers state closure new_installations tasks due deadline support_ended exceptions target_release gap_reason nodes adoption evidence releases unassessed',
      'cra.field.':
        'vulnerability product versions member_states aware_at known_exploited description severity corrective_measure user_measures sensitivity users_informed impact actor',
    };
    for (const [prefix, list] of Object.entries(codes)) {
      for (const code of list.split(' ')) {
        expect(messages.en).toHaveProperty([`${prefix}${code}`]);
        expect(messages.pl).toHaveProperty([`${prefix}${code}`]);
      }
    }
  });
});
