// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AlertContact } from '../api/alerts';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { MyAlerts, type MyAlertsClient } from './MyAlerts';

afterEach(cleanup);

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] };

const client = (contacts: AlertContact[], over: Partial<MyAlertsClient> = {}): MyAlertsClient => ({
  listContacts: vi.fn(() => Promise.resolve({ items: contacts })),
  setContact: vi.fn(() => Promise.resolve(contacts[0] as AlertContact)),
  confirmContact: vi.fn(() => Promise.resolve(contacts[0] as AlertContact)),
  testContact: vi.fn(() => Promise.resolve(undefined)),
  removeContact: vi.fn(() => Promise.resolve(undefined)),
  getPreferences: vi.fn(() => Promise.resolve({ channels: ['email'] })),
  setPreferences: vi.fn((_t, channels: string[]) => Promise.resolve({ channels })),
  ...over,
});

describe('MyAlerts', () => {
  it('adds an address, asks for the code and confirms it', async () => {
    const c = client([{ channel: 'email', hint: 'a•••@example.test', verifiedAt: null, codePending: true, available: true }]);
    render(
      <I18nProvider initialLocale="en">
        <MyAlerts tenant={tenant} client={c} />
      </I18nProvider>,
    );
    expect(await screen.findByText('a•••@example.test')).toBeTruthy();
    expect(screen.getByText('Not confirmed')).toBeTruthy();
    // Not confirmed yet: no test message.
    expect(screen.queryByRole('button', { name: 'Send a test' })).toBeNull();
    fireEvent.change(screen.getByLabelText('Code'), { target: { value: '123456' } });
    fireEvent.click(screen.getByRole('button', { name: 'Confirm' }));
    await waitFor(() => expect(c.confirmContact).toHaveBeenCalledWith('email', '123456'));
    expect(await screen.findByText('Confirmed.')).toBeTruthy();

    fireEvent.change(screen.getByLabelText('Phone number with country code'), { target: { value: '+48 600 000 000' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Send code' })[0] as HTMLElement);
    await waitFor(() => expect(c.setContact).toHaveBeenCalledWith('sms', '+48 600 000 000'));
  });

  it('keeps in-app alerts on and saves the other channels for this organisation', async () => {
    const c = client([{ channel: 'email', hint: 'a•••@example.test', verifiedAt: '2026-12-19T10:00:00Z', codePending: false, available: true }]);
    render(
      <I18nProvider initialLocale="pl">
        <MyAlerts tenant={tenant} client={c} />
      </I18nProvider>,
    );
    const inApp = (await screen.findByRole('checkbox', { name: /W aplikacji/ })) as HTMLInputElement;
    expect(inApp.checked && inApp.disabled).toBe(true);
    fireEvent.click(screen.getByRole('checkbox', { name: /^SMS/ }));
    await waitFor(() => expect(c.setPreferences).toHaveBeenCalledWith('t1', ['email', 'sms']));
    fireEvent.click(screen.getByRole('button', { name: 'Wyślij test' }));
    await waitFor(() => expect(c.testContact).toHaveBeenCalledWith('email'));
  });

  it('says when the installation has no such channel', async () => {
    const c = client([], { setContact: vi.fn(() => Promise.reject(new ApiError(409))) });
    render(
      <I18nProvider initialLocale="en">
        <MyAlerts tenant={tenant} client={c} />
      </I18nProvider>,
    );
    fireEvent.change(await screen.findByLabelText('E-mail address'), { target: { value: 'me@example.test' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Send code' })[0] as HTMLElement);
    expect(await screen.findByText('This channel is not set up on this installation.')).toBeTruthy();
  });

  it('treats a channel without an address as empty, and keeps a refused number to be corrected', async () => {
    const c = client(
      [
        { channel: 'email', hint: '', verifiedAt: null, codePending: false, available: true },
        { channel: 'sms', hint: '', verifiedAt: null, codePending: false, available: true },
      ],
      { setContact: vi.fn(() => Promise.reject(new ApiError(400, undefined, { address: ['A phone number.'] }))) },
    );
    render(
      <I18nProvider initialLocale="en">
        <MyAlerts tenant={tenant} client={c} />
      </I18nProvider>,
    );
    const phone = (await screen.findByLabelText('Phone number with country code')) as HTMLInputElement;
    expect(screen.queryByText('Not confirmed')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Remove' })).toBeNull();
    fireEvent.change(phone, { target: { value: '600' } });
    fireEvent.click(screen.getAllByRole('button', { name: 'Send code' })[1] as HTMLElement);
    expect((await screen.findByRole('alert')).textContent).toBe('A phone number.');
    expect(phone.value).toBe('600');
  });
});
