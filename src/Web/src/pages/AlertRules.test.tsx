// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AlertingStatus, AlertRule, AlertRuleInput } from '../api/alerts';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { TeamList } from '../api/teams';
import { I18nProvider } from '../i18n/I18nProvider';
import { AlertRules, type AlertRulesClient } from './AlertRules';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const rule: AlertRule = {
  id: 'r1',
  name: 'Night duty',
  enabled: true,
  productIds: ['p1'],
  minPriority: 'immediate',
  roles: ['security-manager'],
  userIds: [],
  channels: ['in_app', 'sms'],
  fallback: 'email',
  teamIds: [],
  responsibleTeam: false,
  reach: 'on_call',
  escalation: [{ afterMinutes: 30, roles: ['administrator'], userIds: [], teamIds: [], responsibleTeam: false, reach: 'lead' }],
  quietFrom: null,
  quietTo: null,
  timeZone: 'Europe/Warsaw',
  revision: 3,
  updatedAt: '2026-12-19T10:00:00Z',
};

const status: AlertingStatus = {
  channels: [
    { channel: 'in_app', available: true, sent: 0, failed: 0, unavailable: 0, waiting: 0 },
    { channel: 'webhook', available: true, sent: 0, failed: 0, unavailable: 0, waiting: 0 },
    { channel: 'email', available: true, sent: 0, failed: 0, unavailable: 0, waiting: 0 },
    { channel: 'sms', available: false, sent: 0, failed: 0, unavailable: 0, waiting: 0 },
  ],
  rules: 1,
  enabledRules: 1,
  webhookEndpoints: 0,
  open: { immediate: 0, high: 0, normal: 0 },
};

const client = (over: Partial<AlertRulesClient> = {}): AlertRulesClient => ({
  listRules: vi.fn(() => Promise.resolve({ items: [rule], maxRules: 50 })),
  createRule: vi.fn((_t, input) => Promise.resolve({ ...rule, ...input, id: 'r2', fallback: null, quietFrom: null, quietTo: null })),
  updateRule: vi.fn((_t, _id, input) => Promise.resolve({ ...rule, ...input } as AlertRule)),
  removeRule: vi.fn(() => Promise.resolve(undefined)),
  getAlertingStatus: vi.fn(() => Promise.resolve(status)),
  listTeams: vi.fn(() => Promise.resolve({ items: [], productsWithoutTeam: [], maxTeams: 100 })),
  listMembers: vi.fn(() =>
    Promise.resolve([
      {
        userId: 'u1',
        displayName: 'Alice',
        email: null,
        roles: ['administrator' as const],
        status: 'active' as const,
        joinedAt: '',
        revokedAt: null,
        source: 'invitation' as const,
      },
    ]),
  ),
  listProducts: vi.fn(() =>
    Promise.resolve({
      items: [{ id: 'p1', externalId: 'billing', name: 'Billing', archived: false, createdAt: '', archivedAt: null }],
      nextCursor: null,
    }),
  ) as unknown as AlertRulesClient['listProducts'],
  ...over,
});

describe('AlertRules', () => {
  it('shows which channels the operator set up and what each rule covers', async () => {
    render(
      <I18nProvider initialLocale="en">
        <AlertRules tenant={tenant(['security-manager'])} client={client()} />
      </I18nProvider>,
    );
    const row = (await screen.findByText('Night duty')).closest('tr') as HTMLElement;
    expect(within(row).getByText('Billing')).toBeTruthy();
    expect(within(row).getByText('After 30 min without acknowledgement: Administrator')).toBeTruthy();
    expect(within(row).getByText('If a channel is missing: E-mail')).toBeTruthy();
    expect(screen.getByText(/AFTORY_ALERT_SMS_URL/)).toBeTruthy();
    // A Security Manager reads; only an administrator edits.
    expect(screen.queryByRole('button', { name: 'Add a rule' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
  });

  it('lets an administrator add a rule and switch one off with its revision', async () => {
    const c = client();
    render(
      <I18nProvider initialLocale="en">
        <AlertRules tenant={tenant(['administrator'])} client={c} />
      </I18nProvider>,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Switch off' }));
    await waitFor(() => expect(c.updateRule).toHaveBeenCalledWith('t1', 'r1', { enabled: false, revision: 3 }));
    fireEvent.click(await screen.findByRole('button', { name: 'Add a rule' }));
    fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'Weekend' } });
    fireEvent.click(screen.getByRole('checkbox', { name: /^SMS/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Add a step' }));
    fireEvent.change(screen.getByLabelText('Minutes without acknowledgement'), { target: { value: '15' } });
    fireEvent.click(screen.getByRole('button', { name: 'Add a step' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save rule' }));
    await waitFor(() => expect(c.createRule).toHaveBeenCalled());
    const input = vi.mocked(c.createRule).mock.calls[0]?.[1] as AlertRuleInput;
    expect(input.name).toBe('Weekend');
    expect(input.channels).toEqual(['in_app', 'email', 'sms']);
    expect(input.escalation.map((s) => [s.afterMinutes, s.roles])).toEqual([
      [15, ['administrator']],
      [30, ['administrator']],
    ]);
    expect(await screen.findByText('Rule “Weekend” saved.')).toBeTruthy();
  });

  it('tells the team on call first once there are teams, and its leader when nobody acknowledges', async () => {
    const team = { id: 'x1', name: 'PSIRT' } as TeamList['items'][number];
    const c = client({ listTeams: vi.fn(() => Promise.resolve({ items: [team], productsWithoutTeam: [], maxTeams: 100 })) });
    render(
      <I18nProvider initialLocale="en">
        <AlertRules tenant={tenant(['administrator'])} client={c} />
      </I18nProvider>,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Add a rule' }));
    fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'Team' } });
    fireEvent.click(screen.getByRole('button', { name: 'Add a step' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save rule' }));
    await waitFor(() => expect(c.createRule).toHaveBeenCalled());
    const input = vi.mocked(c.createRule).mock.calls[0]?.[1] as AlertRuleInput;
    expect(input).toMatchObject({ roles: [], responsibleTeam: true, reach: 'on_call' });
    expect(input.escalation).toMatchObject([{ afterMinutes: 30, responsibleTeam: true, reach: 'lead', roles: [] }]);
  });

  it('does not start a new rule with e-mail when no mail server is set up, and says so next to the channel', async () => {
    const channels = status.channels.map((c) => (c.channel === 'email' ? { ...c, available: false } : c));
    const c = client({ getAlertingStatus: vi.fn(() => Promise.resolve({ ...status, channels })) });
    render(
      <I18nProvider initialLocale="en">
        <AlertRules tenant={tenant(['administrator'])} client={c} />
      </I18nProvider>,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Add a rule' }));
    const box = (name: RegExp) => screen.getByRole<HTMLInputElement>('checkbox', { name });
    expect(box(/^In the app/i).checked).toBe(true);
    expect(box(/^E-?mail.*Not set up/i).checked).toBe(false);
    expect(screen.queryByRole('checkbox', { name: /^Webhook.*Not set up/ })).toBeNull();
  });

  it('reports a rule changed by someone else', async () => {
    const c = client({ updateRule: vi.fn(() => Promise.reject(new ApiError(409))) });
    render(
      <I18nProvider initialLocale="pl">
        <AlertRules tenant={tenant(['administrator'])} client={c} />
      </I18nProvider>,
    );
    fireEvent.click(await screen.findByRole('button', { name: 'Wyłącz' }));
    expect(await screen.findByText(/Ktoś w międzyczasie zmienił tę regułę/)).toBeTruthy();
  });
});
