// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../../api/client';
import type { Membership } from '../../api/identity';
import type { PatchBranch, PatchComparison, PatchComparisonDocument, PatchDecision, PatchEffort, PatchStrategy } from '../../api/patchStrategies';
import type { UpgradePolicy } from '../../api/upgrades';
import { I18nProvider } from '../../i18n/I18nProvider';
import { PatchStrategies, type PatchStrategiesClient, type StrategyCampaign } from './PatchStrategies';
import { draftOf, emptyBranch, requestOf } from './request';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
});

const tenant = (role: Membership['roles'][number]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] });
const subject = { kind: 'vulnerability' as const, id: 'v1', identifier: 'CVE-2031-0001', title: null };
const branch = (name: string, over: Partial<PatchBranch> = {}): PatchBranch => ({
  name,
  newest: false,
  lts: false,
  supported: true,
  supportUntil: null,
  releases: [{ id: `r-${name}`, releaseExternalId: `lab-${name}`, versionLabel: name }],
  installations: 2,
  fix: 'possible',
  fixNote: null,
  target: {
    releaseId: null,
    label: `${name}.1`,
    planned: true,
    basedOn: { id: `r-${name}`, releaseExternalId: `lab-${name}`, versionLabel: name },
    assumed: true,
  },
  ...over,
});
const effort = (from: number, to = from, missing: PatchEffort['missing'] = []): PatchEffort => ({ from, to, missing });
const strategy = (key: 'newest_only' | 'every_supported', over: Partial<PatchStrategy> = {}): PatchStrategy => ({
  key,
  name: null,
  template: key,
  branches: [
    { branch: '5.x', action: 'fix_here', moveTo: null, reason: null },
    { branch: '4.x', action: key === 'every_supported' ? 'fix_here' : 'move_to', moveTo: key === 'every_supported' ? null : '5.x', reason: null },
  ],
  groups: { covered_in_branch: 3, not_covered: 1 },
  covered: 3,
  coveredProduction: 2,
  coveredCustomers: 2,
  coveredDeclared: 1,
  afterEnvironment: 0,
  engineering: effort(20, 30),
  maintenance: effort(0),
  rollout: effort(8),
  service: effort(0, 0, [{ item: 'customer_service', branch: null }]),
  total: effort(28, 38, [{ item: 'customer_service', branch: null }]),
  time: { weeksFrom: 1, weeksTo: 1.5, missingCapacity: [], deadline: 'misses' },
  fixedBranches: 1,
  dominated: false,
  productionLeft: 1,
  open: [
    {
      installationId: 'i4',
      installationExternalId: 'inst-south',
      customerName: 'Hospital South',
      production: true,
      group: 'not_covered',
      reason: 'path_not_described',
      gap: null,
      branch: '4.x',
      target: null,
    },
  ],
  reached: [{ releaseId: null, label: '5.x.1', planned: true, installationIds: ['i1', 'i2'] }],
  ...over,
});
const document: PatchComparisonDocument = {
  schemaVersion: 1,
  evaluatedAt: '2031-01-02T10:00:00Z',
  algorithm: 'patch-strategy-v1',
  product: { id: 'p1', externalId: 'lab-app', name: 'Lab App' },
  subject,
  title: 'CVE-2031-0001 in Lab App',
  startsOn: '2031-01-02',
  deadline: null,
  undecidedLimitPercent: 20,
  lifecycleRevision: 1,
  upgradePolicyRevision: 2,
  scope: { installations: 4, production: 3, customers: 2, leftOut: 0, truncated: false, installationIds: ['i1', 'i4'] },
  branches: [branch('5.x', { newest: true }), branch('4.x')],
  strategies: [strategy('newest_only'), strategy('every_supported', { covered: 4, productionLeft: 0, open: [] })],
  notBuilt: [{ template: 'newest_and_lts', reason: 'no_lts_channel', sameAs: null }],
  verdict: 'trade_off',
  recommended: null,
  missing: ['estimate_missing'],
  comparisons: [
    { key: 'newest_only', other: 'every_supported', aspect: 'effort', answer: 'better' },
    { key: 'newest_only', other: 'every_supported', aspect: 'coverage', answer: 'worse' },
    { key: 'every_supported', other: 'newest_only', aspect: 'effort', answer: 'worse' },
  ],
  assumptions: ['no_calendar'],
  request: { productId: 'p1', vulnerabilityId: 'CVE-2031-0001', startsOn: '2031-01-02', branches: [], undecidedLimitPercent: 20 },
  inputSha256: 'abc',
};
const decision: PatchDecision = {
  id: 'd1',
  comparisonId: 'k1',
  comparisonTitle: 'January',
  campaignId: 'c1',
  strategyKey: 'newest_only',
  strategyName: null,
  template: 'newest_only',
  reason: 'One release to test.',
  wasRecommended: false,
  replacesId: null,
  createdAt: '2031-01-03T10:00:00Z',
  createdByName: 'Dana',
};
const saved = (over: Partial<PatchComparison> = {}): PatchComparison => ({
  summary: {
    id: 'k1',
    productId: 'p1',
    productName: 'Lab App',
    subject,
    title: 'January',
    inputSha256: 'abc',
    sha256: 'def',
    dataChanged: false,
    createdAt: '2031-01-02T10:00:00Z',
    createdByName: 'Dana',
  },
  document,
  decisions: [],
  runningCampaignId: 'c1',
  ...over,
});
const campaign: StrategyCampaign = {
  id: 'c1',
  dueAt: null,
  running: true,
  installations: [
    { id: 'i1', externalId: 'inst-north', customerName: 'Hospital North', done: false },
    { id: 'i2', externalId: 'inst-fixed', customerName: 'Hospital East', done: true },
    { id: 'i4', externalId: 'inst-south', customerName: 'Hospital South', done: false },
    { id: 'i9', externalId: 'inst-added-later', customerName: 'Hospital West', done: false },
  ],
};
const policy: UpgradePolicy = {
  revision: 2,
  releases: [
    {
      releaseId: 'r-4.x',
      complete: true,
      needs: [{ role: null, anyOf: [{ componentKey: 'postgresql', componentName: 'PostgreSQL', from: '14', below: null, versions: null }] }],
      products: [],
      hiddenProducts: 0,
    },
  ],
  transitions: [],
  note: null,
  createdAt: null,
  approvedByName: null,
};
const client = (over: Partial<PatchStrategiesClient> = {}): PatchStrategiesClient => ({
  previewPatchStrategies: vi.fn(() => Promise.resolve(document)),
  savePatchComparison: vi.fn(() => Promise.resolve(saved())),
  listPatchComparisons: vi.fn(() => Promise.resolve([])),
  getPatchComparison: vi.fn(() => Promise.resolve(saved())),
  downloadPatchComparison: vi.fn(() => Promise.resolve()),
  approvePatchStrategy: vi.fn(() => Promise.resolve({ decision, campaignId: 'c1', campaignCreated: false, targetsSet: 3, waiting: 2, outsideCampaign: 0 })),
  listPatchDecisions: vi.fn(() => Promise.resolve([])),
  addPatchDecisionTasks: vi.fn(),
  getUpgradePolicy: vi.fn(() => Promise.resolve({ policy, revisions: [] })),
  getEnvironmentComponents: vi.fn(() =>
    Promise.resolve({
      revision: 1,
      sourceDays: 30,
      declaredDays: 365,
      updatedAt: null,
      components: [{ id: 'e1', key: 'postgresql', name: 'PostgreSQL', kind: 'database' as const, comparison: 'dotted' as const }],
    }),
  ),
  ...over,
});
const show = (
  role: Membership['roles'][number],
  api: PatchStrategiesClient,
  over: { campaign?: StrategyCampaign; onDecided?: () => void; at?: string } = {},
) => {
  window.history.replaceState(null, '', over.at ?? '/campaigns/c1?tab=strategies');
  render(
    <I18nProvider initialLocale="en">
      <PatchStrategies tenant={tenant(role)} productId="p1" subject={subject} campaign={over.campaign} onDecided={over.onDecided} client={api} />
    </I18nProvider>,
  );
  return api;
};

describe('the question about strategies', () => {
  it('does not turn an empty field into zero, and one end of a range is enough', () => {
    const draft = draftOf(null, '2031-01-02', null);
    draft.source = 'platform team';
    draft.costs = { ...draft.costs, rolloutDirect: { from: '2', to: '' } };
    const request = requestOf(draft, 'p1', subject, document);
    expect(request.costs).toMatchObject({ rolloutDirect: { from: 2, to: 2, source: 'platform team' }, customerService: null });
    expect(request.capacity).toEqual({ development: null, testing: null, rollout: null, service: null });
    expect(request.vulnerabilityId).toBe('CVE-2031-0001');
    expect(request.strategies).toBeNull();
  });

  it('writes the ready strategies out beside an own one, and leaves out the one that cannot be made any more', () => {
    const draft = draftOf(null, '2031-01-02', null);
    draft.own = [{ row: 0, name: 'Ours', plans: { '5.x': { action: 'fix_here', moveTo: null, reason: null } } }];
    expect(requestOf(draft, 'p1', subject, document).strategies?.map((s) => s?.key ?? s?.name)).toEqual(['newest_only', 'every_supported', 'Ours']);
    draft.branches = { '4.x': { ...emptyBranch, fix: 'not_possible' } };
    expect(requestOf(draft, 'p1', subject, document).strategies?.map((s) => s?.key ?? s?.name)).toEqual(['newest_only', 'Ours']);
    // A channel nobody planned in an own strategy says so instead of disappearing.
    expect(requestOf(draft, 'p1', subject, document).strategies?.[1]?.branches?.[1]).toMatchObject({ branch: '4.x', action: 'not_covered' });
  });

  it('says that nobody chose a channel, chose none, or chose one', () => {
    const draft = draftOf(null, '2031-01-02', '2031-02-01T22:59:59Z');
    expect(requestOf(draft, 'p1', subject, document)).toMatchObject({ ltsBranch: null, newestBranch: null, noDeadline: false });
    const none = requestOf({ ...draft, lts: '', newest: '4.x', deadline: '' }, 'p1', subject, document);
    expect(none).toMatchObject({ ltsBranch: '', newestBranch: '4.x', deadline: null, noDeadline: true });
    // Opened again, "none" stays none and no deadline does not turn into the one of the campaign.
    expect(draftOf(none, '', '2031-02-01T22:59:59Z')).toMatchObject({ lts: '', newest: '4.x', deadline: '' });
  });

  it('comes back from a saved request with the same numbers', () => {
    const draft = draftOf(null, '2031-01-02', '2031-02-01T22:59:59Z');
    draft.source = 'platform team';
    draft.capacity = { ...draft.capacity, testing: '16' };
    draft.own = [{ row: 0, name: 'Ours', plans: { '5.x': { action: 'fix_here', moveTo: null, reason: null } } }];
    const request = requestOf(draft, 'p1', subject, document);
    expect(
      requestOf(draftOf({ ...request, costs: { rolloutDirect: { from: 1, to: 1, source: 'platform team' } } }, '', null), 'p1', subject, document),
    ).toMatchObject({
      deadline: request.deadline,
      capacity: request.capacity,
      strategies: request.strategies,
    });
  });
});

describe('PatchStrategies', () => {
  it('compares, says what is missing and saves what was compared', async () => {
    const api = show('operator', client(), { campaign });
    fireEvent.click(await screen.findByRole('button', { name: 'New comparison' }));
    const form = (await screen.findByRole('button', { name: 'Compare' })).closest('form') as HTMLElement;
    fireEvent.change(within(form).getByLabelText('Testing'), { target: { value: '16' } });
    fireEvent.click(within(form).getByRole('button', { name: 'Compare' }));

    expect(await screen.findByText('No strategy wins in every respect. The choice depends on what matters more to you.')).toBeTruthy();
    expect(screen.getByText('Some hours are not entered.')).toBeTruthy();
    expect(screen.getAllByText(/missing: contact with a customer/).length).toBeGreaterThan(0);
    expect(screen.getByText('Newest channel and long support: no long-support channel is chosen.')).toBeTruthy();
    // The installation the strategy leaves, with the reason.
    expect(screen.getByRole('link', { name: 'inst-south' })).toBeTruthy();
    expect(screen.getByText('Nobody described the way to the release with the fix.')).toBeTruthy();

    // Another number makes the result old, and an old result cannot be saved.
    const save = screen.getByRole<HTMLButtonElement>('button', { name: 'Save the comparison' });
    expect(save.disabled).toBe(false);
    fireEvent.change(within(form).getByLabelText('Testing'), { target: { value: '8' } });
    expect(save.disabled).toBe(true);
    fireEvent.click(within(form).getByRole('button', { name: 'Compare' }));
    await waitFor(() => expect(save.disabled).toBe(false));
    fireEvent.click(save);
    await waitFor(() =>
      expect(api.savePatchComparison).toHaveBeenCalledWith('t1', expect.objectContaining({ capacity: expect.objectContaining({ testing: 8 }) as unknown })),
    );
    // The saved one opens at once.
    expect(await screen.findByRole('heading', { name: 'January' })).toBeTruthy();
  });

  it('builds the ready strategies again for the form as it is now before it adds an own one', async () => {
    const api = show('operator', client(), { campaign });
    fireEvent.click(await screen.findByRole('button', { name: 'New comparison' }));
    const form = (await screen.findByRole('button', { name: 'Compare' })).closest('form') as HTMLElement;
    fireEvent.click(within(form).getByRole('button', { name: 'Add your own strategy' }));
    fireEvent.change(within(form).getByLabelText('Name of the strategy'), { target: { value: 'Ours' } });
    vi.mocked(api.previewPatchStrategies).mockClear();
    fireEvent.submit(form);
    await waitFor(() => expect(api.previewPatchStrategies).toHaveBeenCalledTimes(2));
    const [ready, all] = vi.mocked(api.previewPatchStrategies).mock.calls.map((c) => c[1].strategies);
    expect(ready).toBeNull();
    expect(all?.map((s) => s?.key ?? s?.name)).toEqual([...document.strategies.filter((s) => s.template).map((s) => s.key), 'Ours']);
  });

  it('lets a person say that the release with the fix will need something else, starting from what is written down', async () => {
    const api = show('operator', client(), { campaign });
    fireEvent.click(await screen.findByRole('button', { name: 'New comparison' }));
    fireEvent.click(await screen.findByRole('checkbox', { name: 'Its requirements will differ from release 4.x' }));
    fireEvent.change(screen.getByRole('textbox', { name: 'From version' }), { target: { value: '16' } });
    const older = screen.getByRole('group', { name: '4.x' });
    fireEvent.click(within(older).getByRole('checkbox', { name: 'Only chosen releases can be updated straight to it' }));
    fireEvent.click(screen.getByRole('button', { name: 'Compare' }));
    await waitFor(() =>
      expect(api.previewPatchStrategies).toHaveBeenLastCalledWith(
        't1',
        expect.objectContaining({
          branches: [
            expect.objectContaining({ name: '5.x', planned: null }),
            expect.objectContaining({
              name: '4.x',
              planned: {
                label: null,
                basedOnReleaseId: null,
                complete: true,
                needs: [{ role: null, anyOf: [{ componentKey: 'postgresql', from: '16', below: null }] }],
                fromReleaseIds: ['r-4.x'],
              },
            }),
          ] as unknown,
        }),
      ),
    );
    // Asked again later, the question says the same.
    const request = vi.mocked(api.previewPatchStrategies).mock.lastCall?.[1];
    if (!request) throw new Error('not asked');
    expect(requestOf(draftOf(request, '', null), 'p1', subject, document).branches).toEqual(request.branches);
  });

  it('leads to the channels when the product has none', async () => {
    show('operator', client({ previewPatchStrategies: vi.fn(() => Promise.reject(new ApiError(409, 'No channels', undefined, 'no_branches'))) }));
    fireEvent.click(await screen.findByRole('button', { name: 'New comparison' }));
    expect((await screen.findByRole('link', { name: 'Set the channels and support of releases' })).getAttribute('href')).toBe('/products/p1');
  });

  it('shows the grounds: what each strategy gains, what people entered, and where to go next', async () => {
    const own = saved();
    own.document = {
      ...document,
      subject: { ...subject, kind: 'known_issue' },
      strategies: [
        strategy('newest_only', {
          open: (['release_not_assessed', 'no_branch'] as const).map((reason) => ({
            installationId: reason,
            installationExternalId: `inst-${reason}`,
            customerName: 'Hospital South',
            production: true,
            group: 'undecided' as const,
            reason,
            gap: null,
            branch: null,
            target: null,
          })),
        }),
        strategy('every_supported'),
      ],
      request: {
        ...document.request,
        branches: [{ name: '4.x', fix: 'possible', development: { from: 8, to: 12, source: 'platform team' }, maintenanceMonths: 6 }],
        capacity: { testing: 16 },
      },
    };
    show('viewer', client({ getPatchComparison: vi.fn(() => Promise.resolve(own)) }), { campaign, at: '/campaigns/c1?comparison=k1' });
    const against = (await screen.findByText('What each strategy gains and loses', { selector: 'summary' })).closest('details') as HTMLElement;
    expect(within(against).getByText('better: effort')).toBeTruthy();
    expect(within(against).getByText('worse: installations reached')).toBeTruthy();
    const inputs = screen.getByText('What people entered', { selector: 'summary' }).closest('details') as HTMLElement;
    expect(within(inputs).getByText('8–12 h')).toBeTruthy();
    expect(within(inputs).getByText('platform team')).toBeTruthy();
    expect(within(inputs).getByText('Testing, hours a week').nextSibling?.textContent).toBe('16 h');
    expect(screen.getAllByRole('link', { name: /CVE-2031-0001/ }).some((l) => l.getAttribute('href') === '/known-issues/v1')).toBe(true);
    expect(screen.getByRole('link', { name: 'Set the channels and support of releases' }).getAttribute('href')).toBe('/products/p1');
  });

  it('decides with a reason, warns about what the strategy leaves, and tells the campaign', async () => {
    const onDecided = vi.fn();
    const api = show('security-manager', client(), { campaign, onDecided, at: '/campaigns/c1?tab=strategies&comparison=k1' });
    fireEvent.click(await screen.findByText('Choose a strategy', { selector: 'summary' }));
    fireEvent.change(screen.getByRole('combobox', { name: 'Strategy' }), { target: { value: 'newest_only' } });
    expect(screen.getByText('This strategy does not meet the deadline.')).toBeTruthy();
    expect(screen.getByText('This strategy leaves 1 production installation without the fix for now.')).toBeTruthy();
    fireEvent.change(screen.getByRole('textbox', { name: 'Reason' }), { target: { value: ' One release to test. ' } });
    fireEvent.click(screen.getByRole('button', { name: 'Choose a strategy' }));
    await waitFor(() =>
      expect(api.approvePatchStrategy).toHaveBeenCalledWith('t1', 'k1', {
        strategyKey: 'newest_only',
        reason: 'One release to test.',
        inputSha256: 'abc',
        replacesDecisionId: null,
      }),
    );
    await waitFor(() => expect(onDecided).toHaveBeenCalled());
    // What the decision did is said, also where a person still has something to set.
    expect(screen.getByText(/3 installations got a target release\. 2 wait for a release that is only planned/)).toBeTruthy();
  });

  it('asks who leads the campaign when there is none, and goes to it', async () => {
    const api = show('security-manager', client({ getPatchComparison: vi.fn(() => Promise.resolve(saved({ runningCampaignId: null }))) }), {
      at: '/patch-strategies?comparison=k1',
    });
    fireEvent.click(await screen.findByText('Choose a strategy', { selector: 'summary' }));
    fireEvent.change(screen.getByRole('combobox', { name: 'Strategy' }), { target: { value: 'every_supported' } });
    fireEvent.change(screen.getByRole('textbox', { name: 'Reason' }), { target: { value: 'All get it' } });
    fireEvent.change(screen.getByRole('textbox', { name: /Who will lead the campaign/ }), { target: { value: 'security-lead' } });
    fireEvent.click(screen.getByRole('button', { name: 'Choose a strategy' }));
    await waitFor(() => expect(api.approvePatchStrategy).toHaveBeenCalledWith('t1', 'k1', expect.objectContaining({ campaignOwnerRef: 'security-lead' })));
    await waitFor(() => expect(window.location.pathname).toBe('/campaigns/c1'));
  });

  it('does not let anybody decide on data that changed, nor a person without the right', async () => {
    const changed = saved();
    changed.summary = { ...changed.summary, dataChanged: true };
    show('security-manager', client({ getPatchComparison: vi.fn(() => Promise.resolve(changed)) }), { campaign, at: '/campaigns/c1?comparison=k1' });
    expect(await screen.findByText(/The data changed after this comparison was saved/)).toBeTruthy();
    expect(screen.queryByText('Choose a strategy', { selector: 'summary' })).toBeNull();
    cleanup();

    show('viewer', client(), { campaign, at: '/campaigns/c1?comparison=k1' });
    expect(await screen.findByRole('heading', { name: 'January' })).toBeTruthy();
    expect(screen.queryByText('Choose a strategy', { selector: 'summary' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'New comparison' })).toBeNull();
    // Everybody who sees a comparison may take it along.
    expect(screen.getByRole('button', { name: 'Download PDF' })).toBeTruthy();
  });

  it('adds tasks only for installations the decision reaches, after a preview', async () => {
    const row = { title: 'Update inst-north to 5.x.1', type: 'update', status: 'new', installationId: 'i1', installationExternalId: 'inst-north' };
    const addPatchDecisionTasks = vi
      .fn()
      .mockResolvedValueOnce({ campaignId: 'c1', rows: [row], new: 1, previewSha256: 'sha' })
      .mockResolvedValueOnce({ campaignId: 'c1', rows: [{ ...row, status: 'created' }], new: 1, previewSha256: 'sha' });
    show('operator', client({ listPatchDecisions: vi.fn(() => Promise.resolve([decision])), addPatchDecisionTasks }), { campaign });
    expect(await screen.findByRole('heading', { name: 'Decision: Only the newest channel' })).toBeTruthy();
    expect(screen.getByText(/It was not the recommended one/)).toBeTruthy();
    fireEvent.click(screen.getByText('Add tasks from this decision', { selector: 'summary' }));
    const north = await screen.findByRole('checkbox', { name: /inst-north/ });
    // It says where each goes. Not reached by the strategy, already fixed and added after the comparison: no task.
    expect(screen.getByText('Hospital North, 5.x.1')).toBeTruthy();
    expect(screen.queryByRole('checkbox', { name: /inst-fixed/ })).toBeNull();
    expect(screen.queryByRole('checkbox', { name: /inst-south/ })).toBeNull();
    expect(screen.queryByRole('checkbox', { name: /inst-added-later/ })).toBeNull();
    fireEvent.click(north);
    fireEvent.click(screen.getByRole('button', { name: 'Show the tasks' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Add the tasks' }));
    await waitFor(() =>
      expect(addPatchDecisionTasks).toHaveBeenLastCalledWith('t1', 'd1', { backports: true, installationIds: ['i1'], lang: 'en', previewSha256: 'sha' }),
    );
  });
});
