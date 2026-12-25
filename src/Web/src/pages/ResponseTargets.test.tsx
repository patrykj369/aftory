// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { ResponseTargets, type ResponseTargetsClient } from './ResponseTargets';

afterEach(cleanup);

const tenant = (role: Role): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] });
const nothing = { items: [], revision: 0, updatedAt: null };
const show = (client: ResponseTargetsClient, role: Role = 'administrator') =>
  render(
    <I18nProvider initialLocale="en">
      <ResponseTargets tenant={tenant(role)} client={client} />
    </I18nProvider>,
  );

it('says that nothing is measured, suggests times and saves only what the administrator confirms', async () => {
  const client = {
    getResponseTargets: vi.fn(() => Promise.resolve(nothing)),
    setResponseTargets: vi.fn<ResponseTargetsClient['setResponseTargets']>((_, input) => Promise.resolve({ ...input, revision: 1, updatedAt: null })),
  };
  show(client);
  expect(await screen.findByText(/No deadlines are set/)).toBeTruthy();
  fireEvent.click(screen.getByRole('button', { name: 'Set deadlines' }));
  const urgent = screen.getByRole('group', { name: 'Immediate' });
  expect(within(urgent).getByText('7 days')).toBeTruthy();
  fireEvent.change(within(urgent).getByRole('spinbutton', { name: /Close the alert/ }), { target: { value: '' } });
  expect(within(urgent).getByText('No deadline')).toBeTruthy();
  expect(client.setResponseTargets).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Save deadlines' }));
  await waitFor(() => expect(client.setResponseTargets).toHaveBeenCalled());
  const input = client.setResponseTargets.mock.calls[0]?.[1];
  expect(input?.revision).toBe(0);
  expect(input?.items[0]).toEqual({ priority: 'immediate', acknowledgeHours: 4, assessHours: 24, closeHours: null });
  expect(await screen.findByText(/Deadlines saved/)).toBeTruthy();
  expect(screen.getByRole('table')).toBeTruthy();
});

it('explains a refusal, and gives a security manager the times without a way to change them', async () => {
  const client = {
    getResponseTargets: vi.fn(() => Promise.resolve(nothing)),
    setResponseTargets: vi.fn(() => Promise.reject(new ApiError(400, undefined))),
  };
  show(client);
  fireEvent.click(await screen.findByRole('button', { name: 'Set deadlines' }));
  fireEvent.click(screen.getByRole('button', { name: 'Save deadlines' }));
  expect((await screen.findByRole('alert')).textContent).toContain('no step earlier');
  cleanup();
  show(client, 'security-manager');
  expect(await screen.findByText(/No deadlines are set/)).toBeTruthy();
  expect(screen.queryByRole('button')).toBeNull();
});
