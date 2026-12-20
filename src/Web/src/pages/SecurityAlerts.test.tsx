// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AlertDetail, AlertingStatus, SecurityAlert } from '../api/alerts';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { SecurityAlertDetail, SecurityAlerts, type AlertsClient } from './SecurityAlerts';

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
  acknowledgedAt: null,
  resolvedAt: null,
  resolvedReason: null,
  productId: 'p1',
  productName: 'Billing',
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
  scope: [{ matchId: 'm1', releaseId: 'r1', releaseExternalId: 'billing-2.4.1', componentName: 'parser', componentVersion: '1.0.0', state: 'matched' }],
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
    expect(within(row).getByText('3 releases · 2 matched · 1 to review')).toBeTruthy();
    expect(c.listAlerts).toHaveBeenCalledWith('t1', ['new', 'acknowledged'], expect.anything());
    fireEvent.click(screen.getByRole('button', { name: 'Resolved' }));
    await waitFor(() => expect(c.listAlerts).toHaveBeenCalledWith('t1', ['resolved'], expect.anything()));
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
        <SecurityAlertDetail tenant={tenant(['operator'])} alertId={alert.id} client={c} />
      </I18nProvider>,
    );
    expect(await screen.findByRole('heading', { name: 'CVE-2026-0001' })).toBeTruthy();
    expect(screen.getByText('No channel')).toBeTruthy();
    expect(screen.getByText(/instead of SMS/)).toBeTruthy();
    expect(screen.getByText('billing-2.4.1')).toBeTruthy();
    // An operator may acknowledge but not close.
    expect(screen.queryByRole('button', { name: 'Close the alert' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Acknowledge' }));
    await waitFor(() => expect(c.acknowledgeAlert).toHaveBeenCalledWith('t1', alert.id, false));
  });

  it('closes only with a note and reports a conflict', async () => {
    const c = client({ resolveAlert: vi.fn(() => Promise.reject(new ApiError(409))) });
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlertDetail tenant={tenant(['security-manager'])} alertId={alert.id} client={c} />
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

  it('gives a viewer no actions', async () => {
    render(
      <I18nProvider initialLocale="en">
        <SecurityAlertDetail tenant={tenant(['viewer'])} alertId={alert.id} client={client()} />
      </I18nProvider>,
    );
    await screen.findByRole('heading', { name: 'CVE-2026-0001' });
    expect(screen.queryByRole('button', { name: 'Acknowledge' })).toBeNull();
  });
});
