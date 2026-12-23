// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { questionHref, type DataAnswer } from '../api/questions';
import type { AiAssistClient } from '../components/AiAssist';
import { recordHref } from '../components/DataRows';
import { I18nProvider } from '../i18n/I18nProvider';
import type { Locale } from '../i18n/messages';
import { aiAnswer, aiClient, noAi } from '../testing/ai';
import { Questions, readQuestion, type QuestionsClient } from './Questions';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
});

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['operator'] };

const affected: DataAnswer = {
  question: 'affected_customers',
  outcome: 'found',
  unit: 'installations',
  inScope: 5,
  found: 1,
  undecided: 1,
  clear: 3,
  breakdown: { affected: 1, fixed: 3, stale: 1 },
  scope: [{ kind: 'vulnerability', id: 'CVE-2026-0001', name: 'CVE-2026-0001' }],
  facts: { customersFound: '1', vulnerabilities: '1' },
  totalRows: 2,
  rows: [
    {
      ref: 'row-abcdefgh',
      standing: 'found',
      records: [
        { kind: 'installation', id: 'i1', name: 'nord-prod' },
        { kind: 'customer', id: 'c1', name: 'Nordwind' },
        { kind: 'vulnerability', id: 'CVE-2026-0001', name: 'CVE-2026-0001' },
      ],
      cells: {
        customer: 'Nordwind',
        installation: 'nord-prod',
        vulnerability: 'CVE-2026-0001',
        state: 'affected',
        reason: 'node_affected',
        release: 'billing-1 (1.0)',
        fixedRelease: null,
      },
    },
    {
      ref: 'row-bcdefghi',
      standing: 'undecided',
      records: [{ kind: 'installation', id: 'i2', name: 'sued-prod' }],
      cells: {
        customer: 'Südwind',
        installation: 'sued-prod',
        vulnerability: 'CVE-2026-0001',
        state: 'stale',
        reason: 'node_stale',
        release: null,
        fixedRelease: null,
      },
    },
  ],
  limits: [{ code: 'unassessed_vulnerabilities', count: 4 }],
  algorithm: 'installation-v1',
  policyRevision: 2,
  asOf: '2026-12-22T17:00:00Z',
};

const client = (answer: DataAnswer | Error = affected): QuestionsClient => ({
  answerQuestion: vi.fn(() => (answer instanceof Error ? Promise.reject(answer) : Promise.resolve(answer))),
  listProducts: vi.fn(() => Promise.resolve({ items: [], page: { total: 0, nextCursor: null } })),
  listCustomers: vi.fn(() => Promise.resolve({ items: [], page: { total: 0, nextCursor: null } })),
  getInstallation: vi.fn(() => Promise.reject(new Error('not expected'))),
  listCampaigns: vi.fn(() => Promise.resolve({ items: [], sort: 'newest', exploitSources: { kev: null, epss: null } })) as never,
});

const show = (c: QuestionsClient, ai: AiAssistClient = noAi, locale: Locale = 'en', address = '/questions') => {
  window.history.replaceState(null, '', address);
  return render(
    <I18nProvider initialLocale={locale}>
      <Questions tenant={tenant} client={c} aiClient={ai} aiPollMs={5} />
    </I18nProvider>,
  );
};

describe('Questions', () => {
  it('answers a linked question with its scope, what is undecided, its limits and a link to each record, with AI off', async () => {
    const c = client();
    show(c, noAi, 'en', questionHref('affected_customers', { vulnerabilityId: 'CVE-2026-0001' }));

    expect(await screen.findByText('1 of 5 installations match the question. Undecided: 1.')).toBeTruthy();
    expect(c.answerQuestion).toHaveBeenCalledWith('t1', 'affected_customers', { vulnerabilityId: 'CVE-2026-0001' }, expect.anything());
    expect(screen.getByRole('link', { name: 'nord-prod' }).getAttribute('href')).toBe('/installations/i1');
    expect(screen.getByRole('link', { name: 'Nordwind' }).getAttribute('href')).toBe('/customers/c1');
    expect(screen.getByText('Vulnerabilities reported by scanners but not assessed yet: 4. They are not part of this answer.')).toBeTruthy();
    expect(screen.getByText(/policy revision 2/)).toBeTruthy();
    expect(screen.queryByText('In plain words')).toBeNull();
  });

  it('never words an undecided answer or an empty scope as a no', async () => {
    const { unmount } = show(
      client({ ...affected, outcome: 'undecided', found: 0, undecided: 2, rows: [], totalRows: 0 }),
      noAi,
      'en',
      '/questions?question=affected_customers',
    );
    expect(await screen.findByText('Nothing matches so far, but 2 of 5 installations are undecided, so this is not a "no".')).toBeTruthy();
    unmount();

    show(
      client({ ...affected, outcome: 'no_data', inScope: 0, found: 0, undecided: 0, clear: 0, rows: [], totalRows: 0 }),
      aiClient('data_answer', aiAnswer(null)),
      'pl',
      '/questions?question=affected_customers',
    );
    expect(await screen.findByText('W tym zakresie Aftory nie ma z czego odpowiedzieć. To nie znaczy, że jest bezpiecznie.')).toBeTruthy();
    expect(screen.queryByText('Prostymi słowami')).toBeNull();
  });

  it('asks only when the question has what it needs, and only with the fields it takes', async () => {
    const c = client();
    show(c, noAi, 'en', '/questions?question=affected_customers&campaignId=x&productId=p1');
    await screen.findByText(/match the question/);
    expect(c.answerQuestion).toHaveBeenLastCalledWith('t1', 'affected_customers', { productId: 'p1' }, expect.anything());

    fireEvent.change(screen.getByLabelText('Question'), { target: { value: 'release_assessments' } });
    const button = screen.getByRole<HTMLButtonElement>('button', { name: 'Show answer' });
    expect(button.disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('Vulnerability'), { target: { value: ' CVE-2026-0002 ' } });
    fireEvent.click(button);
    await waitFor(() =>
      expect(c.answerQuestion).toHaveBeenLastCalledWith('t1', 'release_assessments', { productId: 'p1', vulnerabilityId: 'CVE-2026-0002' }, expect.anything()),
    );
    expect(window.location.search).toBe('?question=release_assessments&productId=p1&vulnerabilityId=CVE-2026-0002');
  });

  it('says a record is not there without saying whose it is', async () => {
    show(client(new ApiError(404, 'Not found')), noAi, 'en', '/questions?question=campaign_blockers&campaignId=c9');
    expect((await screen.findByRole('alert')).textContent).toBe('Your organisation has no such record. Check the identifier and the scope.');
  });

  it('sends the same question and the own text to the local model and links what it cites', async () => {
    const ai = aiClient(
      'data_answer',
      aiAnswer(
        {
          answered: true,
          summary: 'One installation is affected and one is undecided.',
          points: [{ text: 'nord-prod runs an affected release.', sources: ['row-abcdefgh', 'result'] }],
          unknowns: ['Whether sued-prod still runs it.'],
        },
        { feature: 'data_answer' },
        {
          sources: [
            { id: 'row-abcdefgh', kind: 'data_row', url: null, record: { kind: 'installation', id: 'i1' } },
            { id: 'result', kind: 'data_result', url: null, record: null },
          ],
        },
      ),
    );
    show(client(), ai, 'en', '/questions?question=affected_customers&vulnerabilityId=CVE-2026-0001');

    fireEvent.change(await screen.findByLabelText('Your own question about this answer (optional)'), { target: { value: ' which run in production? ' } });
    fireEvent.click(screen.getByRole('button', { name: 'Put into words' }));

    const point = (await screen.findByText(/runs an affected release/)).closest<HTMLElement>('li');
    expect(
      within(point ?? document.body)
        .getByRole('link', { name: 'nord-prod' })
        .getAttribute('href'),
    ).toBe('/installations/i1');
    expect(point?.textContent).toContain('the result above');
    expect(ai.requestAiTask).toHaveBeenCalledWith(
      't1',
      'data_answer',
      { question: 'affected_customers', vulnerabilityId: 'CVE-2026-0001', text: 'which run in production?' },
      'en',
    );
  });

  it('shows none of the words when the data does not hold the answer', async () => {
    show(
      client(),
      aiClient('data_answer', aiAnswer({ answered: false, summary: 'I guess all is fine.', points: [] }, { feature: 'data_answer' })),
      'en',
      '/questions?question=affected_customers',
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Put into words' }));
    expect(await screen.findByText(/does not hold the answer to your question/)).toBeTruthy();
    expect(screen.queryByText(/all is fine/)).toBeNull();
  });
});

describe('question addresses', () => {
  it('falls back to the first question and ignores what it does not take', () => {
    expect(readQuestion('?question=drop_table&productId=p1&reportId=r1')).toEqual({ question: 'affected_customers', scope: { productId: 'p1' }, given: false });
    expect(readQuestion('?question=report_review&reportKind=fleet_report&reportId=r1')).toEqual({
      question: 'report_review',
      scope: { reportKind: 'fleet_report', reportId: 'r1' },
      given: true,
    });
  });

  it('links records only to pages of the app', () => {
    expect(recordHref({ kind: 'vulnerability', id: 'CVE-2026-0001' })).toBe('/vulnerabilities?vulnerabilityId=CVE-2026-0001');
    expect(recordHref({ kind: 'installation', id: '../x' })).toBe('/installations/..%2Fx');
    expect(recordHref({ kind: 'finding_import', id: 'f1' })).toBeNull();
  });
});
