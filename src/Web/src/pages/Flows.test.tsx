// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import type { Flow } from '../api/flows';
import type { Member, Membership, Role } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { Flows, type FlowsClient } from './Flows';

afterEach(cleanup);

const tenant = (role: Role): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] });
const triggers = ['raised', 'deadline_missed', 'resolved'];
const flow: Flow = {
  id: 'f1',
  name: 'Late alerts',
  enabled: true,
  triggers: ['deadline_missed'],
  minPriority: 'high',
  productIds: ['p1'],
  teamIds: [],
  onlyKev: true,
  actions: [{ kind: 'hand_over', teamId: 'x1' }, { kind: 'webhook', webhookId: 'gone' }, { kind: 'propose_notice' }],
  revision: 3,
  updatedAt: '2026-12-24T08:00:00Z',
  runsIn30Days: 2,
  lastRunAt: '2026-12-24T09:00:00Z',
};
const client = (over: Record<string, unknown> = {}) =>
  ({
    listFlows: vi.fn(() => Promise.resolve({ items: [flow], triggers, maxFlows: 50 })),
    saveFlow: vi.fn(() => Promise.resolve(flow)),
    removeFlow: vi.fn(() => Promise.resolve(undefined)),
    listFlowRuns: vi.fn(() =>
      Promise.resolve({
        items: [
          {
            id: 'r1',
            at: '2026-12-24T09:00:00Z',
            trigger: 'deadline_missed',
            alertId: 'a1',
            vulnerabilityId: 'CVE-2026-1',
            productName: 'Desk',
            results: [
              { kind: 'hand_over', outcome: 'done', people: 1, reason: null },
              { kind: 'webhook', outcome: 'skipped', people: 0, reason: 'webhook_off' },
            ],
          },
        ],
      }),
    ),
    previewFlow: vi.fn(() => Promise.resolve({ eventsIn30Days: 4 })),
    listMembers: vi.fn(() => Promise.resolve([] as Member[])),
    listProducts: vi.fn(() => Promise.resolve({ items: [{ id: 'p1', name: 'Desk' }], nextCursor: null })),
    listTeams: vi.fn(() => Promise.resolve({ items: [{ id: 'x1', name: 'Support' }], productsWithoutTeam: [], maxTeams: 100 })),
    listWebhooks: vi.fn(() => Promise.resolve({ items: [{ id: 'w1', name: 'Pager' }] })),
    ...over,
  }) as unknown as FlowsClient;
const show = (role: Role, c: FlowsClient) =>
  render(
    <I18nProvider>
      <Flows tenant={tenant(role)} client={c} />
    </I18nProvider>,
  );

it('reads as when, if, then, says what is gone, and tells on request what the flow did and why not', async () => {
  show('administrator', client());
  const card = await screen.findByRole('region', { name: 'Late alerts' });
  for (const text of ['a deadline is missed', 'Products: Desk', 'exploited in attacks (CISA KEV)', 'Support', 'no longer exists', /Ran 2 times in 30 days/])
    expect(within(card).getByText(text)).toBeTruthy();
  fireEvent.click(within(card).getByRole('button', { name: 'Show what it did' }));
  expect((await within(card).findByRole('link', { name: 'CVE-2026-1' })).getAttribute('href')).toContain('/security-alerts/a1');
  expect(within(card).getByText(/Send to a webhook: skipped, the webhook is off or removed/)).toBeTruthy();
  expect(within(card).getByText(/Hand the alert over: done, reached: 1/)).toBeTruthy();
});

it('switches a flow off with the version it was read in', async () => {
  const c = client();
  show('administrator', c);
  fireEvent.click(await screen.findByRole('button', { name: 'Switch off' }));
  await waitFor(() => expect(c.saveFlow).toHaveBeenCalledWith('t1', 'f1', { enabled: false, revision: 3 }));
});

it('starts from an example, says how often it would have run and saves what was chosen', async () => {
  const c = client();
  show('administrator', c);
  fireEvent.click(await screen.findByRole('button', { name: 'Add a flow' }));
  const form = screen.getByRole('region', { name: 'Add a flow' });
  fireEvent.click(within(form).getByRole('button', { name: 'Alert closed: send to our system' }));
  expect(await within(form).findByText('In the last 30 days it would have run 4 times.')).toBeTruthy();
  fireEvent.change(within(form).getByRole('combobox', { name: 'Webhook' }), { target: { value: 'w1' } });
  fireEvent.click(within(form).getByRole('button', { name: 'Save the flow' }));
  await waitFor(() =>
    expect(c.saveFlow).toHaveBeenCalledWith(
      't1',
      null,
      expect.objectContaining({ name: 'Alert closed: send to our system', triggers: ['resolved'], actions: [{ kind: 'webhook', webhookId: 'w1' }] }),
    ),
  );
  expect(await screen.findByText(/It reacts to what happens from now on/)).toBeTruthy();
});

it('is read only for the Security Manager and does not ask for webhooks', async () => {
  const c = client();
  show('security-manager', c);
  await screen.findByRole('region', { name: 'Late alerts' });
  expect(screen.queryByRole('button', { name: 'Add a flow' })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
  expect(c.listWebhooks).not.toHaveBeenCalled();
});
