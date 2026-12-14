// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Membership } from '../api/identity';
import type { Webhook, WebhookList } from '../api/webhooks';
import { I18nProvider } from '../i18n/I18nProvider';
import { Notifications, type WebhooksClient } from './Notifications';

afterEach(cleanup);

const tenant: Membership = {
  tenantId: 't1',
  slug: 'acme',
  name: 'Acme',
  roles: ['administrator'],
};

const delivery = {
  id: 'd1',
  eventType: 'alert.raised',
  status: 'failed' as const,
  attempts: 8,
  createdAt: '2026-12-14T09:10:00Z',
  lastAttemptAt: '2026-12-14T09:40:00Z',
  lastStatusCode: 503,
  lastError: 'HTTP 503.',
  deliveredAt: null,
};

const hook = (over: Partial<Webhook> = {}): Webhook => ({
  id: 'w1',
  name: 'Security channel',
  urlHint: 'https://hooks.slack.com/…',
  host: 'hooks.slack.com',
  format: 'slack',
  language: 'en',
  topics: ['alerts', 'reports'],
  enabled: true,
  hostAllowed: true,
  createdAt: '2026-12-14T09:00:00Z',
  updatedAt: '2026-12-14T09:00:00Z',
  secretRotatedAt: '2026-12-14T09:00:00Z',
  lastDelivery: {
    id: 'd1',
    eventType: 'alert.raised',
    status: 'failed',
    attempts: 8,
    createdAt: '2026-12-14T09:10:00Z',
    lastAttemptAt: '2026-12-14T09:40:00Z',
    lastStatusCode: 503,
    lastError: 'HTTP 503.',
    deliveredAt: null,
  },
  ...over,
});

const list = (over: Partial<WebhookList> = {}): WebhookList => ({
  items: [hook()],
  allowedHosts: ['hooks.slack.com', '*.webhook.office.com'],
  allowHttp: false,
  linksConfigured: true,
  maxEndpoints: 10,
  ...over,
});

const client = (over: Partial<WebhooksClient> = {}): WebhooksClient => ({
  listWebhooks: vi.fn(() => Promise.resolve(list())),
  createWebhook: vi.fn(() =>
    Promise.resolve({
      webhook: hook({ id: 'w2', name: 'Teams' }),
      secret: 'whsec_once',
    }),
  ),
  updateWebhook: vi.fn(() => Promise.resolve(hook({ enabled: false }))),
  removeWebhook: vi.fn(() => Promise.resolve()),
  rotateWebhookSecret: vi.fn(() => Promise.resolve({ webhook: hook(), secret: 'whsec_rotated' })),
  testWebhook: vi.fn(() => Promise.resolve(delivery)),
  listWebhookDeliveries: vi.fn(() => Promise.resolve([delivery])),
  retryWebhookDelivery: vi.fn(() => Promise.resolve({ ...delivery, status: 'queued' as const })),
  ...over,
});

const renderPage = (c: WebhooksClient) =>
  render(
    <I18nProvider>
      <Notifications tenant={tenant} client={c} />
    </I18nProvider>,
  );

describe('Notifications', () => {
  it('lists webhooks with the address hint, topics and the last delivery as text', async () => {
    renderPage(client());
    expect(await screen.findByRole('heading', { name: 'Security channel' })).toBeTruthy();
    expect(screen.getByText('https://hooks.slack.com/…')).toBeTruthy();
    expect(screen.getByText(/Alerts, New reports/)).toBeTruthy();
    expect(screen.getByText('Failed')).toBeTruthy();
    expect(screen.getByText('hooks.slack.com')).toBeTruthy();
  });

  it('adds a webhook and shows its secret once', async () => {
    const c = client();
    renderPage(c);
    await screen.findByRole('heading', { name: 'Add a webhook' });
    fireEvent.change(screen.getByLabelText('Name'), {
      target: { value: 'Teams' },
    });
    fireEvent.change(screen.getByLabelText('Address (URL)'), {
      target: { value: 'https://prod.webhook.office.com/x' },
    });
    fireEvent.change(screen.getByLabelText('Format'), {
      target: { value: 'teams' },
    });
    fireEvent.click(screen.getByLabelText(/New reports/));
    fireEvent.click(screen.getByRole('button', { name: 'Add webhook' }));
    expect(await screen.findByDisplayValue('whsec_once')).toBeTruthy();
    expect(c.createWebhook).toHaveBeenCalledWith('t1', {
      name: 'Teams',
      url: 'https://prod.webhook.office.com/x',
      format: 'teams',
      language: 'en',
      topics: ['alerts', 'reports'],
    });
  });

  it('sends a test, switches off and retries a failed delivery', async () => {
    const c = client();
    renderPage(c);
    fireEvent.click(await screen.findByRole('button', { name: 'Send test message' }));
    await waitFor(() => expect(c.testWebhook).toHaveBeenCalledWith('t1', 'w1'));
    fireEvent.click(screen.getByRole('button', { name: 'Switch off' }));
    await waitFor(() =>
      expect(c.updateWebhook).toHaveBeenCalledWith('t1', 'w1', {
        enabled: false,
      }),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Deliveries' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Send again' }));
    await waitFor(() => expect(c.retryWebhookDelivery).toHaveBeenCalledWith('t1', 'w1', 'd1'));
  });

  it('removes only after a second click', async () => {
    const c = client();
    renderPage(c);
    fireEvent.click(await screen.findByRole('button', { name: 'Remove' }));
    expect(c.removeWebhook).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Remove for good' }));
    await waitFor(() => expect(c.removeWebhook).toHaveBeenCalledWith('t1', 'w1'));
  });

  it('says that the operator has to allow hosts before anything can be added', async () => {
    renderPage(
      client({
        listWebhooks: vi.fn(() => Promise.resolve(list({ items: [], allowedHosts: [], linksConfigured: false }))),
      }),
    );
    expect(await screen.findByText(/operator of this installation lists the hosts/)).toBeTruthy();
    expect(screen.getByText(/AFTORY_PUBLIC_URL/)).toBeTruthy();
    expect(screen.queryByRole('heading', { name: 'Add a webhook' })).toBeNull();
  });
});
