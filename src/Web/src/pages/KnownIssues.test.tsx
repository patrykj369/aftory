// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { Installation } from '../api/installedBase';
import type {
  KnownIssue,
  KnownIssueAssessment,
  KnownIssueCounts,
  KnownIssueDetail,
  KnownIssueImpact,
  KnownIssueInstallation,
  KnownIssueRelease,
} from '../api/knownIssues';
import type { Page, Product } from '../api/products';
import { InstallationIssuesPanel } from '../components/KnownIssuePanels';
import { I18nProvider } from '../i18n/I18nProvider';
import { AddKnownIssue, type AddKnownIssueClient } from './AddKnownIssue';
import { KnownIssuePage, type KnownIssueClient } from './KnownIssueDetail';
import { KnownIssues } from './KnownIssues';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
});

const tenant = (role: Membership['roles'][number]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] });
const page = <T,>(items: T[]): Page<T> => ({ items, page: { total: items.length, nextCursor: null } });
const issue = (over: Partial<KnownIssue> = {}): KnownIssue => ({
  id: 'k1',
  externalId: 'KI-7',
  product: { id: 'p1', name: 'Lab App' },
  status: 'approved',
  revision: 2,
  approvedRevision: 2,
  changesWaiting: false,
  content: {
    category: 'regression',
    severity: 'high',
    title: 'Export stops halfway',
    symptoms: 'The file ends after 1000 rows.',
    businessImpact: null,
    workaround: 'none',
    workaroundText: null,
    componentPurls: [],
    conditionNote: null,
    conditions: [],
  },
  createdAt: '2031-01-01T10:00:00Z',
  updatedAt: '2031-01-02T10:00:00Z',
  withdrawnAt: null,
  withdrawnReason: null,
  ...over,
});
const counts: KnownIssueCounts = {
  installations: { in_scope: 2, possibly_in_scope: 1, insufficient_data: 3, out_of_scope: 0 },
  customers: { in_scope: 1, possibly_in_scope: 1, insufficient_data: 1, out_of_scope: 0 },
  nodes: {},
};
const installation = (name: string, over: Partial<KnownIssueInstallation> = {}): KnownIssueInstallation => ({
  installationId: `i-${name}`,
  installationExternalId: `inst-${name}`,
  customer: { id: 'c1', name: 'Hospital North' },
  environment: 'production',
  group: 'in_scope',
  reason: 'release_with_issue',
  evidenceState: 'affected',
  gaps: [],
  releases: [{ id: 'r1', releaseExternalId: 'lab-5.0', versionLabel: '5.0' }],
  assessmentRevisions: [1],
  observedAt: null,
  validUntil: null,
  declaredVersions: [],
  nodesInScope: 1,
  inputObservationIds: [],
  conditions: [],
  ...over,
});
const impact = (items: KnownIssueInstallation[]): KnownIssueImpact => ({
  issueId: 'k1',
  externalId: 'KI-7',
  issueRevision: 2,
  counts,
  total: items.length,
  truncated: false,
  items,
  nextCursor: null,
  algorithm: 'known-issue-impact-v1',
  policyRevision: 1,
  evaluatedAt: '2031-01-02T10:00:00Z',
});
const assessment = (over: Partial<KnownIssueAssessment> = {}): KnownIssueAssessment => ({
  id: 'a1',
  releaseId: 'r1',
  revision: 1,
  outcome: 'affected',
  reason: 'Test 41',
  status: 'approved',
  createdAt: '2031-01-02T10:00:00Z',
  approvedAt: '2031-01-02T10:00:00Z',
  reviewReason: null,
  reviewRequiredAt: null,
  supersededAt: null,
  ...over,
});
const release = (id: string, label: string, over: Partial<KnownIssueRelease> = {}): KnownIssueRelease => ({
  releaseId: id,
  releaseExternalId: `lab-${label}`,
  versionLabel: label,
  publishedAt: null,
  registeredAt: '2031-01-01T10:00:00Z',
  counting: null,
  draft: null,
  latestRevision: 0,
  containsComponent: null,
  ...over,
});
const detail = (over: Partial<KnownIssue> = {}): KnownIssueDetail => ({ issue: issue(over), waiting: null, related: [], relatedElsewhere: 0, references: [] });

const client = (over: Partial<KnownIssueClient> = {}): KnownIssueClient => ({
  getKnownIssue: vi.fn(() => Promise.resolve(detail())),
  reviseKnownIssue: vi.fn(),
  approveKnownIssue: vi.fn(() => Promise.resolve(issue())),
  withdrawKnownIssue: vi.fn(() => Promise.resolve(issue({ status: 'withdrawn' }))),
  getIssueImpact: vi.fn(() => Promise.resolve(impact([installation('north')]))),
  downloadIssueImpact: vi.fn(() => Promise.resolve()),
  getIssueHistory: vi.fn(() => Promise.resolve({ revisions: [], assessments: [] })),
  listIssueStatements: vi.fn(() => Promise.resolve({ confirmed: 0, stillOccurs: 0, reported: 0, items: [], toReview: [] })),
  addIssueStatement: vi.fn(() => Promise.reject(new Error('unused'))),
  addIssueReference: vi.fn(),
  removeIssueReference: vi.fn(),
  listIssueReleases: vi.fn(() => Promise.resolve({ items: [release('r1', '5.0'), release('r2', '5.1')] })),
  assessIssueReleases: vi.fn(() => Promise.resolve({ items: [assessment()] })) as KnownIssueClient['assessIssueReleases'],
  approveIssueAssessments: vi.fn(() => Promise.resolve({ items: [assessment()] })),
  reviewIssueAssessment: vi.fn(() => Promise.resolve(assessment({ status: 'review_required' }))),
  listKnownIssues: vi.fn(() => Promise.resolve({ items: [], total: 0, moreThanListed: false, nextCursor: null })),
  getEnvironmentComponents: vi.fn(() => Promise.resolve({ revision: 1, components: [] } as never)),
  listCampaigns: vi.fn(() => Promise.resolve({ items: [] })) as unknown as KnownIssueClient['listCampaigns'],
  listProductInstallations: vi.fn(() => Promise.resolve([{ id: 'i-north', externalId: 'inst-north', customerName: 'Hospital North' } as Installation])),
  listEveryCustomer: vi.fn(() => Promise.resolve([{ id: 'c1', name: 'Hospital North' }])),
  ...over,
});
const show = (children: ReactNode, at = '/known-issues/k1') => {
  window.history.replaceState(null, '', at);
  render(<I18nProvider initialLocale="en">{children}</I18nProvider>);
};
const open = (role: Membership['roles'][number], api: KnownIssueClient, tab = '') => {
  show(
    <KnownIssuePage
      tenant={tenant(role)}
      issueId="k1"
      client={api}
      noticeClient={{ listNotices: vi.fn(() => Promise.resolve({ items: [] })) as never, createNotice: vi.fn() }}
    />,
    `/known-issues/k1${tab && `?tab=${tab}`}`,
  );
  return api;
};

describe('KnownIssues', () => {
  it('says how many installations have each fault, and does not count a draft', async () => {
    show(
      <KnownIssues
        tenant={tenant('operator')}
        client={{
          listKnownIssues: vi.fn(() =>
            Promise.resolve({
              items: [
                { issue: issue(), counts, campaign: { id: 'c9', title: 'Fix the export' } },
                { issue: issue({ id: 'k2', externalId: 'KI-8', status: 'draft', approvedRevision: null }), counts: null, campaign: null },
                { issue: issue({ id: 'k3', externalId: 'KI-9', status: 'withdrawn' }), counts: null, campaign: null },
                { issue: issue({ id: 'k4', externalId: 'KI-10' }), counts: null, campaign: null },
              ],
              total: 4,
              moreThanListed: false,
              nextCursor: null,
            }),
          ),
          listProducts: vi.fn(() => Promise.resolve(page([{ id: 'p1', name: 'Lab App' } as Product]))),
        }}
      />,
      '/known-issues',
    );
    const [, first, second, third, fourth] = await screen.findAllByRole('row');
    expect(within(first as HTMLElement).getByText(/Export stops halfway/)).toBeTruthy();
    expect(within(second as HTMLElement).getByText('Counted after approval')).toBeTruthy();
    expect(within(third as HTMLElement).getByText('Withdrawn, so not counted')).toBeTruthy();
    expect(within(fourth as HTMLElement).getByText('Too many installations to count in this list')).toBeTruthy();
    expect(
      within(first as HTMLElement)
        .getByRole('link', { name: 'Fix the export' })
        .getAttribute('href'),
    ).toBe('/campaigns/c9');
    expect(screen.getByRole('link', { name: 'Add a known issue' })).toBeTruthy();
  });
});

describe('KnownIssuePage', () => {
  it('shows the four groups with a reason and narrows the list to one of them', async () => {
    const api = open('viewer', client());
    expect(await screen.findByText('It runs a release with this fault.')).toBeTruthy();
    expect(screen.getByRole('button', { name: /Not enough data/ })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: /Not enough data/ }));
    await waitFor(() =>
      expect(api.getIssueImpact).toHaveBeenLastCalledWith('t1', 'k1', { group: 'insufficient_data', customerId: undefined }, null, expect.anything()),
    );
    // A reader changes nothing and starts nothing.
    for (const name of ['Withdraw', 'Approve']) expect(screen.queryByRole('button', { name })).toBeNull();
    expect(screen.queryByRole('link', { name: 'Start a campaign' })).toBeNull();
  });

  it('opens a draft on its releases, and one click decides and approves', async () => {
    const api = open('security-manager', client({ getKnownIssue: vi.fn(() => Promise.resolve(detail({ status: 'draft', approvedRevision: null }))) }));
    expect(await screen.findByText(/This is a draft/)).toBeTruthy();
    expect(api.getIssueImpact).not.toHaveBeenCalled();
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Select release lab-5.0' }));
    fireEvent.change(screen.getByRole('textbox', { name: /How you know/ }), { target: { value: 'Test 41' } });
    // The server wants at least 10 characters, so the button says so before the request does.
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Save and approve with the issue' }).disabled).toBe(true);
    fireEvent.change(screen.getByRole('textbox', { name: /How you know/ }), { target: { value: 'Test 41 failed' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save and approve with the issue' }));
    await waitFor(() =>
      expect(api.assessIssueReleases).toHaveBeenCalledWith(
        't1',
        'k1',
        [{ releaseId: 'r1', revision: 0, outcome: 'affected', reason: 'Test 41 failed' }],
        true,
        2,
      ),
    );
    expect(await screen.findByText('Decisions saved.')).toBeTruthy();
  });

  it('lets an operator save only drafts of decisions', async () => {
    open('operator', client(), 'releases');
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Select release lab-5.0' }));
    expect(screen.getByRole('button', { name: 'Save as a draft' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Save and approve/ })).toBeNull();
  });

  it('offers nothing the server would refuse for a draft and a withdrawn issue', async () => {
    const as = (status: KnownIssue['status']) => client({ getKnownIssue: vi.fn(() => Promise.resolve(detail({ status }))) });
    open('operator', as('withdrawn'), 'releases');
    expect(await screen.findByText(/lab-5\.0/)).toBeTruthy();
    expect(screen.queryByRole('checkbox', { name: /Select release/ })).toBeNull();
    cleanup();
    open('operator', as('draft'), 'customers');
    expect(await screen.findByText('What customers say can be written down for an approved issue.')).toBeTruthy();
    expect(screen.queryByText('Write down what a customer said')).toBeNull();
  });

  it('keeps the relations of a waiting change, and leaves those of the other issue there', async () => {
    const link = (id: string, own: boolean, waiting: boolean) => ({
      id,
      externalId: id.toUpperCase(),
      title: 'The same fault',
      product: { id: 'p2', name: 'Lab Hub' },
      status: 'approved' as const,
      own,
      waiting,
    });
    const reviseKnownIssue = vi.fn(() => Promise.resolve(issue()));
    const linked = { ...detail({ changesWaiting: true }), waiting: issue().content, related: [link('hub-1', true, true), link('hub-2', false, false)] };
    open('operator', client({ reviseKnownIssue, getKnownIssue: vi.fn(() => Promise.resolve(linked)) }), 'description');
    expect(await screen.findByText(/Lab Hub, approved, waits for approval/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Change the description' }));
    expect(await screen.findByText('Linked on the other issue, so it is removed there: HUB-2')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Remove HUB-2' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Save the changes' }));
    await waitFor(() => expect(reviseKnownIssue).toHaveBeenCalledWith('t1', 'k1', 2, expect.objectContaining({ relatedIssueIds: ['hub-1'] })));
  });

  it('withdraws only with a reason, and shows why it was refused', async () => {
    const api = open('security-manager', client({ withdrawKnownIssue: vi.fn(() => Promise.reject(new ApiError(412))) }));
    fireEvent.click(await screen.findByRole('button', { name: 'Withdraw' }));
    const panel = screen.getByRole('region', { name: 'Withdraw' });
    expect(within(panel).getByRole<HTMLButtonElement>('button', { name: 'Withdraw' }).disabled).toBe(true);
    fireEvent.change(within(panel).getByLabelText('Why'), { target: { value: 'It was the network' } });
    fireEvent.click(within(panel).getByRole('button', { name: 'Withdraw' }));
    await waitFor(() => expect(api.withdrawKnownIssue).toHaveBeenCalledWith('t1', 'k1', 'It was the network'));
    expect(await screen.findByText(/Someone changed this issue in the meantime/)).toBeTruthy();
  });

  it('writes down what a customer said and points at a decision it contradicts', async () => {
    const addIssueStatement = vi.fn(() => Promise.resolve({} as never));
    open(
      'operator',
      client({
        addIssueStatement,
        listIssueStatements: vi.fn(() =>
          Promise.resolve({
            confirmed: 0,
            stillOccurs: 1,
            reported: 0,
            items: [],
            toReview: [
              {
                issueId: 'k1',
                issueNumber: 'KI-7',
                statementId: 's1',
                installationId: 'i-north',
                installationExternalId: 'inst-north',
                customerName: 'Hospital North',
                statedAt: '2031-01-03T10:00:00Z',
                releaseIds: ['r2'],
              },
            ],
          }),
        ),
      }),
      'customers',
    );
    expect(await screen.findByText(/Check that decision: Hospital North, inst-north/)).toBeTruthy();
    const box = screen.getByText('Write down what a customer said').closest('details') as HTMLDetailsElement;
    box.open = true;
    fireEvent(box, new Event('toggle'));
    fireEvent.change(await screen.findByRole('combobox', { name: 'Installation' }), { target: { value: 'i-north' } });
    fireEvent.change(screen.getByRole('combobox', { name: 'What they said' }), { target: { value: 'still_occurs' } });
    fireEvent.change(screen.getByRole('textbox', { name: /Where from/ }), { target: { value: 'phone call' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() =>
      expect(addIssueStatement).toHaveBeenCalledWith(
        't1',
        'k1',
        expect.objectContaining({ installationId: 'i-north', kind: 'still_occurs', source: 'phone call', note: null }),
      ),
    );
  });

  it('says when the issue is not there or not visible', async () => {
    open('viewer', client({ getKnownIssue: vi.fn(() => Promise.reject(new ApiError(404))) }));
    expect(await screen.findByText(/There is no such known issue, or you do not have access to its product/)).toBeTruthy();
  });
});

describe('AddKnownIssue', () => {
  const adding = (over: Partial<AddKnownIssueClient> = {}): AddKnownIssueClient => ({
    ...client(),
    createKnownIssue: vi.fn(() => Promise.resolve(issue({ status: 'draft' }))),
    listProducts: vi.fn(() => Promise.resolve(page([{ id: 'p1', name: 'Lab App' } as Product]))),
    ...over,
  });

  it('creates the draft and goes on to the releases', async () => {
    const api = adding({ getEnvironmentComponents: vi.fn(() => Promise.resolve({ revision: 1, components: [] } as never)) });
    show(<AddKnownIssue tenant={tenant('operator')} client={api} />, '/known-issues/new?productId=p1');
    fireEvent.change(await screen.findByLabelText(/^Number/), { target: { value: 'KI-7' } });
    fireEvent.change(screen.getByLabelText(/^Title/), { target: { value: 'Export stops halfway' } });
    fireEvent.change(screen.getByLabelText(/^Symptoms/), { target: { value: 'The file ends after 1000 rows.' } });
    fireEvent.submit(screen.getByLabelText(/^Symptoms/).closest('form') as HTMLElement);
    await waitFor(() =>
      expect(api.createKnownIssue).toHaveBeenCalledWith(
        't1',
        expect.objectContaining({ productId: 'p1', externalId: 'KI-7', content: expect.objectContaining({ title: 'Export stops halfway' }) as unknown }),
      ),
    );
    await waitFor(() => expect(window.location.search).toBe('?issueId=k1'));
  });

  it('does not offer it to a reader', () => {
    show(<AddKnownIssue tenant={tenant('viewer')} client={adding()} />, '/known-issues/new');
    expect(screen.getByText('Your role can read known issues, but not add them.')).toBeTruthy();
    expect(screen.queryByRole('textbox')).toBeNull();
  });
});

describe('InstallationIssuesPanel', () => {
  it('folds away the faults that do not concern the installation', async () => {
    const items = [
      { issue: issue(), state: installation('north', { group: 'out_of_scope', reason: 'release_fixed' }) },
      { issue: issue({ id: 'k2', externalId: 'KI-9' }), state: installation('north') },
    ];
    show(
      <InstallationIssuesPanel
        tenant={tenant('viewer')}
        installationId="i-north"
        client={{ listInstallationIssues: vi.fn(() => Promise.resolve({ items })) }}
      />,
    );
    expect(await screen.findByText(/KI-9/)).toBeTruthy();
    expect(screen.queryByText(/KI-7/)).toBeNull();
  });
});
