// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Mailbox, MailSettings as Settings } from '../api/mailbox';
import { I18nProvider } from '../i18n/I18nProvider';
import { MailSettings } from './MailSettings';

afterEach(cleanup);

const mailbox: Mailbox = {
  host: 'smtp.acme.example',
  port: 587,
  startTls: true,
  userName: 'aftory',
  passwordSet: true,
  fromAddress: 'aftory@acme.example',
  fromName: 'Acme',
  replyTo: null,
  updatedAt: '2026-12-26T10:00:00Z',
};
const none: Settings = {
  mailbox: null,
  installationSender: null,
  linksReady: true,
};

function show(settings: Settings, overrides: Partial<Parameters<typeof MailSettings>[0]['client']> = {}) {
  const client = {
    getMailbox: vi.fn(() => Promise.resolve(settings)),
    saveMailbox: vi.fn(() => Promise.resolve({ ...settings, mailbox })),
    removeMailbox: vi.fn(() => Promise.resolve(undefined)),
    ...overrides,
  };
  render(
    <I18nProvider initialLocale="en">
      <MailSettings
        tenant={{
          tenantId: 't1',
          slug: 'acme',
          name: 'Acme',
          roles: ['administrator'],
        }}
        email="anna@acme.example"
        client={client}
      />
    </I18nProvider>,
  );
  return client;
}

const type = (label: string | RegExp, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });
const save = () => fireEvent.click(screen.getByRole('button', { name: 'Check and save' }));

describe('MailSettings', () => {
  it('saves a mailbox with a test message to the signed-in administrator', async () => {
    const api = show(none);

    expect(await screen.findByText(/No mailbox is set up/)).toBeTruthy();
    type('SMTP server', ' smtp.acme.example ');
    type('User name', 'aftory');
    type('Password', 'app password');
    type('Sender address', 'aftory@acme.example');
    save();

    expect(await screen.findByText(/took the test message to anna@acme.example/)).toBeTruthy();
    expect(api.saveMailbox).toHaveBeenCalledWith('t1', {
      host: 'smtp.acme.example',
      port: 587,
      startTls: true,
      userName: 'aftory',
      password: 'app password',
      fromAddress: 'aftory@acme.example',
      fromName: undefined,
      replyTo: undefined,
      testTo: 'anna@acme.example',
      language: 'en',
    });
    expect(screen.getByText('Messages go out from aftory@acme.example.')).toBeTruthy();
    expect(screen.getByLabelText<HTMLInputElement>('Password').value).toBe('');
  });

  it('says what the mail server or the form had against it, and keeps what was typed', async () => {
    const refusals = [
      new ApiError(502, undefined, undefined, 'auth'),
      new ApiError(400, undefined, { password: ['x'] }),
      new ApiError(502, undefined, undefined, 'new'),
    ];
    show(none, { saveMailbox: vi.fn(() => Promise.reject(refusals.shift())) });
    await screen.findByText(/No mailbox is set up/);
    type('SMTP server', 'smtp.acme.example');
    type('Sender address', 'aftory@acme.example');

    for (const text of [/did not accept the user name and password/, /Give the password of this mailbox/, /refused the message/]) {
      save();
      expect(await screen.findByText(text)).toBeTruthy();
    }
    expect(screen.getByLabelText<HTMLInputElement>('SMTP server').value).toBe('smtp.acme.example');
  });

  it('keeps a saved password only for the same server and user', async () => {
    show({ ...none, mailbox });

    await screen.findByText('Messages go out from aftory@acme.example.');
    expect(screen.getByPlaceholderText('Saved; leave empty to keep it')).toBeTruthy();
    type('SMTP server', 'mail.elsewhere.example');
    expect(screen.queryByPlaceholderText('Saved; leave empty to keep it')).toBeNull();
  });

  it('removes a mailbox after a confirmation and falls back to the sender of the installation', async () => {
    const api = show({
      mailbox,
      installationSender: 'noreply@host.example',
      linksReady: false,
    });

    fireEvent.click(await screen.findByRole('button', { name: 'Remove the mailbox' }));
    expect(api.removeMailbox).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Confirm removing' }));

    expect(await screen.findByText(/go out from noreply@host.example/)).toBeTruthy();
    expect(screen.getByText(/AFTORY_PUBLIC_URL/)).toBeTruthy();
  });
});
