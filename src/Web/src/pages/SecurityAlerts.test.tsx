// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import * as alertApi from '../api/alerts';
import type { AlertDetail, AlertingStatus, SecurityAlert } from '../api/alerts';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { ExposurePage } from '../api/impact';
import type { Team } from '../api/teams';
import { I18nProvider } from '../i18n/I18nProvider';
import { aiAnswer, aiClient, noAi } from '../testing/ai';
import { SecurityAlertDetail, SecurityAlerts, type AlertsClient, type HandOverClient } from './SecurityAlerts';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const alert: SecurityAlert = {
  id: 'a0000000-0000-0000-0000-000000000001',
  vulnerabilityId: 'CVE-2026-0001',
  priority: 'immediate',
  priorityReasons: ['cvss_critical', 'kev'],
  state: 'new',
  revision: 2,
  releases: 3,
  matched: 2,
  candidates: 1,
  kev: true,
  raisedAt: '2026-12-19T02:00:00Z',
  revisedAt: '2026-12-19T03:00:00Z',
  evaluatedAt: '2026-12-19T03:00:00Z',
  ownerId: null,
  ownerName: null,
  teamId: 't-a',
  teamName: 'PSIRT',
  acknowledgedAt: null,
  resolvedAt: null,
  resolvedReason: null,
  productId: 'p1',
  productName: 'Billing',
  deadlines: [],
  customers: { affected: 2, undecided: 1, total: 4 },
  advisory: {
    id: 'adv1',
    identifier: 'GHSA-xxxx-yyyy-zzzz',
    aliases: ['CVE-2026-0001'],
    summary: 'Remote code execution in parser',
    severity: 'critical',
    cvssScore: 9.8,
    url: null,
    withdrawnAt: null,
  },
};

const status = (enabledRules = 1): AlertingStatus => ({
  channels: [
    { channel: 'in_app', available: true, sent: 4, failed: 0, unavailable: 0, waiting: 0 },
    { channel: 'webhook', available: true, sent: 1, failed: 0, unavailable: 0, waiting: 0 },
    { channel: 'email', available: true, sent: 2, failed: 1, unavailable: 0, waiting: 0 },
    { channel: 'sms', available: false, sent: 0, failed: 0, unavailable: 1, waiting: 0 },
  ],
  rules: enabledRules,
  enabledRules,
  webhookEndpoints: 1,
  open: { immediate: 1, high: 0, normal: 0 },
});

const detail: AlertDetail = {
  alert,
  events: [{ at: '2026-12-19T02:00:00Z', kind: 'raised', revision: 1, priority: 'high', reasons: ['cvss_high'], releases: 2, actor: null, note: null }],
  deliveries: [
    {
      id: 'd1',
      revision: 1,
      stage: 'initial',
      channel: 'sms',
      userId: 'u1',
      recipient: 'Alice',
      webhookEndpointId: null,
      webhookName: null,
      status: 'unavailable',
      attempts: 0,
      createdAt: '2026-12-19T02:00:00Z',
      notBefore: null,
      sentAt: null,
      lastError: null,
      fallbackFor: null,
    },
    {
      id: 'd2',
      revision: 1,
      stage: 'initial',
      channel: 'email',
      userId: 'u1',
      recipient: 'Alice',
      webhookEndpointId: null,
      webhookName: null,
      status: 'sent',
      attempts: 1,
      createdAt: '2026-12-19T02:00:00Z',
      notBefore: null,
      sentAt: '2026-12-19T02:00:05Z',
      lastError: null,
      fallbackFor: 'd1',
    },
  ],
  scope: [
    {
      matchId: 'm1',
      releaseId: 'r1',
      releaseExternalId: 'billing-2.4.1',
      componentName: 'parser',
      componentVersion: '1.0.0',
      state: 'matched',
      assessment: 'unassessed',
      outcome: 'unknown',
    },
  ],
  facts: {
    packages: [{ ecosystem: 'npm', package: 'parser', introduced: ['0'], fixed: ['1.0.1'], lastAffected: [], listedVersions: 0 }],
    fixInSource: true,
    related: [
      {
        identifier: 'CVE-2026-0001',
        severity: 'high',
        cvssScore: 7.5,
        withdrawnAt: null,
        packages: [{ ecosystem: 'npm', package: 'parser', introduced: ['0'], fixed: ['1.1.0'], lastAffected: [], listedVersions: 0 }],
      },
    ],
    conflicts: [
      { code: 'severity_differs', advisory: 'CVE-2026-0001', package: null },
      { code: 'fix_differs', advisory: 'CVE-2026-0001', package: 'parser' },
    ],
    assessments: { affected: 0, fixed: 0, notAffected: 0, unknown: 0, reviewRequired: 0, notAssessed: 1 },
    gaps: ['versions_to_review', 'not_assessed'],
  },
};

const client = (over: Partial<AlertsClient> = {}): AlertsClient => ({
  listAlerts: vi.fn(() => Promise.resolve({ items: [alert], total: 1 })),
  getAlert: vi.fn(() => Promise.resolve(detail)),
  acknowledgeAlert: vi.fn(() => Promise.resolve({ ...alert, state: 'acknowledged' as const })),
  resolveAlert: vi.fn(() => Promise.resolve({ ...alert, state: 'resolved' as const })),
  getAlertingStatus: vi.fn(() => Promise.resolve(status())),
  ...over,
});

describe('SecurityAlerts', () => {
  it('keeps its filters in the address, so a search result or a link opens exactly the alerts it names', async () => {
    const other = {
      ...alert,
      id: 'a0000000-0000-0000-0000-000000000002',
      vulnerabilityId: 'CVE-2026-0002',
      priority: 'high' as const,
      ownerId: 'u1',
      ownerName: 'Alice',
    };
    window.history.replaceState(null, '', '/security-alerts?priority=immediate');
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlerts
          tenant={tenant(['viewer'])}
          client={{ ...alertApi, listAlerts: () => Promise.resolve({ items: [alert, other], total: 2 }), getAlertingStatus: () => Promise.resolve(status()) }}
        />
      </I18nProvider>,
    );
    expect(await screen.findByRole('link', { name: 'CVE-2026-0001' })).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'CVE-2026-0002' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Show all' }));
    expect(window.location.search).toBe('');
    fireEvent.change(screen.getByRole('combobox', { name: 'Owner' }), { target: { value: 'none' } });
    expect(screen.queryByRole('link', { name: 'CVE-2026-0002' })).toBeNull();
    window.history.replaceState(null, '', '/');
  });

  it('lists open alerts with priority, reasons and scope, and switches to resolved ones', async () => {
    const c = client();
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlerts tenant={tenant(['viewer'])} client={c} />
      </I18nProvider>,
    );
    const row = (await screen.findByRole('link', { name: 'CVE-2026-0001' })).closest('tr') as HTMLElement;
    expect(within(row).getByText('Immediate')).toBeTruthy();
    expect(within(row).getByText('CVSS 9.0 or more, exploited (CISA KEV)')).toBeTruthy();
    expect(within(row).getByText('3 releases · matched: 2 · to review: 1')).toBeTruthy();
    expect(within(row).getByText('2 affected')).toBeTruthy();
    expect(within(row).getByText('1 to verify')).toBeTruthy();
    expect(within(row).getByText('of 4 customers')).toBeTruthy();
    expect(c.listAlerts).toHaveBeenCalledWith('t1', ['new', 'acknowledged'], expect.anything());
    fireEvent.click(screen.getByRole('button', { name: 'Resolved' }));
    await waitFor(() => expect(c.listAlerts).toHaveBeenCalledWith('t1', ['resolved'], expect.anything()));
  });

  it('shows twenty alerts at a time', async () => {
    const items = Array.from({ length: 25 }, (_, i) => ({ ...alert, id: `a${i}`, vulnerabilityId: `CVE-2026-10${i}` }));
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlerts tenant={tenant(['viewer'])} client={client({ listAlerts: () => Promise.resolve({ items, total: 25 }) })} />
      </I18nProvider>,
    );
    expect(await screen.findAllByRole('link', { name: /^CVE-2026-10/ })).toHaveLength(20);
    fireEvent.click(screen.getByRole('button', { name: 'Show more' }));
    expect(screen.getAllByRole('link', { name: /^CVE-2026-10/ })).toHaveLength(25);
  });

  it('shows what is overdue first, counts it and filters by it', async () => {
    const late = { ...alert, deadlines: [{ step: 'acknowledge' as const, dueAt: '2026-12-01T08:00:00Z', state: 'missed' as const }] };
    const fine = {
      ...alert,
      id: 'a0000000-0000-0000-0000-000000000003',
      vulnerabilityId: 'CVE-2026-0003',
      deadlines: [
        { step: 'acknowledge' as const, dueAt: '2026-12-01T08:00:00Z', state: 'done' as const },
        { step: 'assess' as const, dueAt: '2026-12-31T08:00:00Z', state: 'on_time' as const },
      ],
    };
    window.history.replaceState(null, '', '/security-alerts');
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlerts tenant={tenant(['viewer'])} client={client({ listAlerts: () => Promise.resolve({ items: [late, fine], total: 2 }) })} />
      </I18nProvider>,
    );
    const row = (await screen.findByRole('link', { name: 'CVE-2026-0001' })).closest('tr') as HTMLElement;
    expect(within(row).getByText('Overdue')).toBeTruthy();
    expect(within((await screen.findByRole('link', { name: 'CVE-2026-0003' })).closest('tr') as HTMLElement).getByText('Assess the releases')).toBeTruthy();
    fireEvent.change(screen.getByRole('combobox', { name: 'Deadline' }), { target: { value: 'missed' } });
    expect(screen.queryByRole('link', { name: 'CVE-2026-0003' })).toBeNull();
    window.history.replaceState(null, '', '/');
  });

  it('says plainly when no rule sends alerts anywhere, in Polish too', async () => {
    render(
      <I18nProvider initialLocale="pl">
        <SecurityAlerts tenant={tenant(['security-manager'])} client={client({ getAlertingStatus: vi.fn(() => Promise.resolve(status(0))) })} />
      </I18nProvider>,
    );
    expect(await screen.findByText(/Żadna reguła alertów nie jest włączona/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Ustaw reguły alertów' }).getAttribute('href')).toBe('/administration/alert-rules');
  });
});

describe('SecurityAlertDetail', () => {
  it('shows who was told on which channel, including the fallback, and lets an operator acknowledge', async () => {
    const c = client();
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlertDetail tenant={tenant(['operator'])} alertId={alert.id} client={c} aiClient={noAi} />
      </I18nProvider>,
    );
    expect(await screen.findByRole('heading', { name: 'CVE-2026-0001' })).toBeTruthy();
    // The list of attempts is folded; what did not arrive is said without opening it.
    expect(screen.getByText('2 notifications').textContent).toContain('did not arrive: 1');
    expect(screen.getByText('No channel')).toBeTruthy();
    expect(screen.getByText(/instead of SMS/)).toBeTruthy();
    expect(screen.getByText('billing-2.4.1')).toBeTruthy();
    // An operator may acknowledge but not close.
    expect(screen.queryByRole('button', { name: 'Close the alert' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Acknowledge' }));
    await waitFor(() => expect(c.acknowledgeAlert).toHaveBeenCalledWith('t1', alert.id, false));
  });

  it('says who hears about it next, and hands the alert over to another team with a reason', async () => {
    const team = (id: string, name: string, person: string) => ({ id, name, shifts: [{ person: { id: person, name: person } }] }) as unknown as Team;
    const handOver: HandOverClient = {
      listTeams: vi.fn(() => Promise.resolve({ items: [team('t-a', 'PSIRT', 'Ann'), team('t-b', 'Support', 'Bob')], productsWithoutTeam: [], maxTeams: 100 })),
      handOverAlert: vi.fn(() => Promise.resolve(alert)),
    };
    const upcoming = [
      { rule: 'Urgent', step: 1, at: '2026-12-09T09:00:00Z', people: ['Carol'] },
      { rule: 'Urgent', step: 2, at: '2026-12-09T11:00:00Z', people: [] },
    ];
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlertDetail
          tenant={tenant(['operator'])}
          alertId={alert.id}
          client={client({ getAlert: () => Promise.resolve({ ...detail, upcoming }) })}
          aiClient={noAi}
          handOverClient={handOver}
        />
      </I18nProvider>,
    );
    expect(await screen.findByText(/Carol/)).toBeTruthy();
    expect(screen.getByText(/this step reaches no one/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Hand over' }));
    const choice = await screen.findByRole('combobox', { name: 'To which team' });
    // The team that has it is not on offer.
    await waitFor(() => expect(within(choice).queryByRole('option', { name: /Support/ })).toBeTruthy());
    expect(within(choice).queryByRole('option', { name: /PSIRT/ })).toBeNull();
    fireEvent.change(choice, { target: { value: 't-b' } });
    expect(screen.getByText(/On call there now: Bob/)).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Why they should take it'), { target: { value: 'Dates to agree' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Hand over' }).at(-1) as HTMLElement);
    await waitFor(() => expect(handOver.handOverAlert).toHaveBeenCalledWith('t1', alert.id, 't-b', 'Dates to agree'));
  });

  it('proposes to close an alert that concerns no customer, and leaves the decision to a person', async () => {
    const show = (customers: SecurityAlert['customers'], role: Role = 'security-manager') => {
      const c = client({ getAlert: vi.fn(() => Promise.resolve({ ...detail, alert: { ...alert, customers } })) });
      render(
        <I18nProvider initialLocale="en">
          <SecurityAlertDetail tenant={tenant([role])} alertId={alert.id} client={c} aiClient={noAi} />
        </I18nProvider>,
      );
      return c;
    };
    const c = show({ affected: 0, undecided: 0, total: 3 });
    fireEvent.click(await screen.findByRole('button', { name: 'Close with this reason' }));
    expect(c.resolveAlert).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Close' }));
    await waitFor(() => expect(c.resolveAlert).toHaveBeenCalledWith('t1', alert.id, 'No customer is affected: every installation is fixed or not affected.'));
    cleanup();

    // Undecided is not "nobody": missing data never invites to close.
    show({ affected: 0, undecided: 1, total: 3 });
    await screen.findByRole('button', { name: 'Close the alert' });
    expect(screen.queryByRole('button', { name: 'Close with this reason' })).toBeNull();
    cleanup();

    show(null);
    await screen.findByRole('button', { name: 'Close the alert' });
    expect(screen.queryByText(/You can close this alert/)).toBeNull();
    cleanup();

    show({ affected: 0, undecided: 0, total: 0 }, 'viewer');
    expect(await screen.findByText(/No customer has this product, so nobody is affected/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Close with this reason' })).toBeNull();
  });

  it('closes only with a note and reports a conflict', async () => {
    const c = client({ resolveAlert: vi.fn(() => Promise.reject(new ApiError(409))) });
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlertDetail tenant={tenant(['security-manager'])} alertId={alert.id} client={c} aiClient={noAi} />
      </I18nProvider>,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Close the alert' }));
    const close = screen.getByRole('button', { name: 'Close' }) as HTMLButtonElement;
    expect(close.disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('Why it can be closed'), { target: { value: 'Not shipped to customers' } });
    fireEvent.click(close);
    await waitFor(() => expect(c.resolveAlert).toHaveBeenCalledWith('t1', alert.id, 'Not shipped to customers'));
    expect(await screen.findByText(/Someone changed this alert/)).toBeTruthy();
  });

  it('says at how many customers the library runs, and nothing when that cannot be read (PSCP-166)', async () => {
    const totals = { loaded: 2, unknown: 3, too_early: 0, not_seen: 1 };
    const libraryUse = { libraries: ['log4j-core 2.14.1'], totals, loadedCustomers: 1, enoughDays: 7, algorithm: 'library-use-v1' };
    const listExposures = vi.fn(() => Promise.resolve({ libraryUse } as ExposurePage));
    const show = (impact: { listExposures: typeof listExposures }) =>
      render(
        <I18nProvider initialLocale="en">
          <SecurityAlertDetail tenant={tenant(['viewer'])} alertId={alert.id} client={client()} impact={impact} aiClient={noAi} />
        </I18nProvider>,
      );
    const first = show({ listExposures });
    expect(await screen.findByText(/Loaded in installations: 2, at customers: 1\. Start with them\. Not known: 3/)).toBeTruthy();
    expect(listExposures).toHaveBeenCalledWith(
      't1',
      { vulnerabilityId: alert.vulnerabilityId, productId: alert.productId, concerned: true },
      null,
      expect.anything(),
    );
    first.unmount();

    const failing = vi.fn(() => Promise.reject(new ApiError(503)));
    show({ listExposures: failing });
    await screen.findByRole('heading', { name: alert.vulnerabilityId });
    await vi.waitFor(() => expect(failing).toHaveBeenCalled());
    expect(screen.queryByRole('group', { name: 'Does the library run at customers?' })).toBeNull();
  });

  it('gives a viewer no actions', async () => {
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlertDetail tenant={tenant(['viewer'])} alertId={alert.id} client={client()} aiClient={noAi} />
      </I18nProvider>,
    );
    await screen.findByRole('heading', { name: 'CVE-2026-0001' });
    expect(screen.queryByRole('button', { name: 'Acknowledge' })).toBeNull();
  });

  it('leads from each matched release to its assessment', async () => {
    const show = (over: object, roles: Membership['roles'] = ['security-manager']) => {
      const c = client({ getAlert: vi.fn(() => Promise.resolve({ ...detail, scope: detail.scope.map((s) => ({ ...s, ...over })) })) });
      render(
        <I18nProvider initialLocale="en">
          <SecurityAlertDetail tenant={tenant(roles)} alertId={alert.id} client={c} aiClient={noAi} />
        </I18nProvider>,
      );
    };
    show({});
    const decide = await screen.findByRole('link', { name: 'Decide' });
    expect(decide.getAttribute('href')).toBe(`/releases/r1?assess=${alert.vulnerabilityId}&alert=${alert.id}`);
    expect(screen.getByText('Not assessed')).toBeTruthy();
    cleanup();

    show({ assessment: 'approved', outcome: 'affected' });
    expect(await screen.findByText(/Every matched release is assessed, and some are affected/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'See which installations run them' }).getAttribute('href')).toContain('/vulnerabilities?vulnerabilityId=');
    expect(screen.queryByRole('link', { name: 'Decide' })).toBeNull();
    cleanup();

    show({}, ['viewer']);
    await screen.findByText('Not assessed');
    expect(screen.queryByRole('link', { name: 'Decide' })).toBeNull();
  });

  it('shows what the sources say by rules, with AI off, to a viewer too', async () => {
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlertDetail tenant={tenant(['viewer'])} alertId={alert.id} client={client()} aiClient={noAi} />
      </I18nProvider>,
    );
    expect(await screen.findByRole('heading', { name: 'What the sources say' })).toBeTruthy();
    expect(screen.getByText('parser (npm): fixed in 1.0.1')).toBeTruthy();
    expect(screen.getByText('CVE-2026-0001 gives a different severity.')).toBeTruthy();
    expect(screen.getByText('CVE-2026-0001 names other fixed versions for parser.')).toBeTruthy();
    expect(screen.getByText('Some releases in scope have no approved assessment.')).toBeTruthy();
    expect(screen.queryByRole('heading', { name: 'Explanation' })).toBeNull();
    expect(noAi.getAiStatus).not.toHaveBeenCalled();
  });

  it('explains the alert with AI when the organisation switched it on, citing the data', async () => {
    const ai = aiClient(
      'alert_explain',
      aiAnswer({
        summary: 'Two advisories disagree on the fixed version of parser.',
        points: [{ text: 'GHSA-xxxx-yyyy-zzzz names 1.0.1.', sources: ['advisory'] }],
        unknowns: [],
        missing: ['Which fixed version the vendor ships.'],
        limitations: ['Runtime evidence is not part of this explanation.'],
      }),
    );
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlertDetail tenant={tenant(['operator'])} alertId={alert.id} client={client()} aiClient={ai} aiPollMs={0} />
      </I18nProvider>,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Explain this alert' }));
    expect(await screen.findByText('Two advisories disagree on the fixed version of parser.')).toBeTruthy();
    expect(ai.requestAiTask).toHaveBeenCalledWith('t1', 'alert_explain', { alertId: alert.id }, 'en');
    expect(screen.getByText('Written by AI')).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Still to establish before assessing' })).toBeTruthy();
    expect(screen.getByText('Which fixed version the vendor ships.')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'advisory' }).getAttribute('href')).toBe('https://osv.dev/vulnerability/GHSA-xxxx-yyyy-zzzz');
    expect(screen.getByRole('button', { name: 'Ask again' })).toBeTruthy();
  });

  it('says why an answer was refused, and why the help is unavailable, in plain words', async () => {
    const refused = aiClient('alert_explain', aiAnswer(null, { state: 'failed', reason: 'invalid_output:unknown_number' }));
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlertDetail tenant={tenant(['security-manager'])} alertId={alert.id} client={client()} aiClient={refused} aiPollMs={0} />
      </I18nProvider>,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Explain this alert' }));
    expect(await screen.findByText(/it named a number or version that is not in the data/)).toBeTruthy();
    cleanup();

    const blocked = aiClient('alert_explain', aiAnswer(null), 'consent_needed');
    render(
      <I18nProvider initialLocale="pl">
        <SecurityAlertDetail tenant={tenant(['administrator'])} alertId={alert.id} client={client()} aiClient={blocked} />
      </I18nProvider>,
    );
    expect(await screen.findByRole('heading', { name: 'Objaśnienie' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Objaśnij alert' })).toBeNull();
    expect(screen.getByRole('heading', { name: 'Co mówią źródła' })).toBeTruthy();
  });
});
