// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Me, OpenInvitation, SignInMethods } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { SessionProvider } from '../session/SessionProvider';
import { AcceptInvitation } from './AcceptInvitation';

const provider: SignInMethods = { provider: true, password: false, passwordMinLength: 15 };
const token = 'a'.repeat(43);
const nobody: OpenInvitation = {
  organisation: 'Acme',
  person: null,
  hasAccount: false,
};
const jan: OpenInvitation = {
  organisation: 'Acme',
  person: {
    firstName: 'Jan',
    lastName: 'Kowalski',
    email: 'jan@acme.example',
    login: 'jkowalski',
  },
  hasAccount: false,
};
const local: SignInMethods = {
  provider: false,
  password: true,
  passwordMinLength: 15,
};
const me: Me = { user: { id: 'u1', displayName: 'Olga', email: null }, memberships: [] };

beforeEach(() => {
  window.sessionStorage.clear();
  window.history.replaceState(null, '', `/invite#token=${token}`);
});
afterEach(cleanup);

const passwords = (methods = provider, invitation: OpenInvitation = nobody) => ({
  fetchSignInMethods: vi.fn(() => Promise.resolve(methods)),
  openInvitation: vi.fn(() => Promise.resolve(invitation)),
  signInWithPassword: vi.fn(() => Promise.resolve()),
  registerWithInvitation: vi.fn(() => Promise.resolve()),
  resetPassword: vi.fn(() => Promise.resolve()),
  changePassword: vi.fn(() => Promise.resolve()),
  linkDomain: vi.fn(() => Promise.resolve()),
  leaveDomain: vi.fn(() => Promise.resolve()),
});

function renderPage(
  loadMe: () => Promise<Me>,
  accept = vi.fn(() => Promise.resolve({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['operator' as const] })),
  client = passwords(),
) {
  const redirect = vi.fn();
  render(
    <I18nProvider initialLocale="en">
      <SessionProvider loadMe={loadMe} redirect={redirect}>
        <AcceptInvitation accept={accept} client={client} />
      </SessionProvider>
    </I18nProvider>,
  );
  return { accept, redirect };
}

describe('AcceptInvitation', () => {
  it('takes the token out of the address bar and accepts it once signed in', async () => {
    const { accept } = renderPage(() => Promise.resolve(me));

    expect(window.location.hash).toBe('');
    expect(await screen.findByText('Acme')).toBeTruthy();
    expect(accept).toHaveBeenCalledTimes(1);
    expect(accept).toHaveBeenCalledWith(token);
    expect(window.sessionStorage.getItem('aftory.pendingInvitation')).toBeNull();
  });

  it('keeps the token across the login round trip', async () => {
    const { accept, redirect } = renderPage(() => Promise.reject(new ApiError(401)));

    fireEvent.click(await screen.findByRole('button', { name: 'Sign in' }));

    expect(redirect).toHaveBeenCalledWith('/api/v1/auth/login?returnUrl=%2Finvite');
    expect(window.sessionStorage.getItem('aftory.pendingInvitation')).toBe(token);
    expect(accept).not.toHaveBeenCalled();
  });

  it('says plainly when the invitation is invalid or used', async () => {
    renderPage(
      () => Promise.resolve(me),
      vi.fn(() => Promise.reject(new ApiError(400))),
    );

    expect(await screen.findByText(/invalid, already used or expired/)).toBeTruthy();
  });

  it('lets a person without a company sign-in create an account, which uses the invitation', async () => {
    const client = passwords({ provider: false, password: true, passwordMinLength: 15 });
    let signedIn = false;
    client.registerWithInvitation.mockImplementation(() => {
      signedIn = true;
      return Promise.resolve();
    });
    const { accept } = renderPage(() => (signedIn ? Promise.resolve(me) : Promise.reject(new ApiError(401))), undefined, client);

    fireEvent.change(await screen.findByLabelText('Name'), { target: { value: 'Anna Nowak' } });
    fireEvent.change(screen.getByLabelText('E-mail'), { target: { value: 'anna@halvorn.example' } });
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'trzy koty i jedna drabina' } });
    expect(screen.queryByRole('button', { name: 'Sign in' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Create the account and join' }));

    await waitFor(() => expect(window.location.pathname).toBe('/'));
    expect(client.registerWithInvitation).toHaveBeenCalledWith({
      token,
      displayName: 'Anna Nowak',
      login: 'anna@halvorn.example',
      password: 'trzy koty i jedna drabina',
    });
    expect(accept).not.toHaveBeenCalled();
    expect(window.sessionStorage.getItem('aftory.pendingInvitation')).toBeNull();
  });

  it('accepts the invitation after signing in with an account the person already has', async () => {
    const client = passwords({ provider: false, password: true, passwordMinLength: 15 });
    let signedIn = false;
    client.signInWithPassword.mockImplementation(() => {
      signedIn = true;
      return Promise.resolve();
    });
    const { accept } = renderPage(() => (signedIn ? Promise.resolve(me) : Promise.reject(new ApiError(401))), undefined, client);

    fireEvent.click(await screen.findByRole('button', { name: 'I already have an account' }));
    fireEvent.change(screen.getByLabelText('E-mail or login'), {
      target: { value: 'anna@halvorn.example' },
    });
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'trzy koty i jedna drabina' } });
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('Acme')).toBeTruthy();
    expect(accept).toHaveBeenCalledTimes(1);
  });

  it('lets a person of the Windows domain join with the login they have', async () => {
    const client = passwords({ provider: false, password: true, domain: true, passwordMinLength: 15 });
    let signedIn = false;
    client.signInWithPassword.mockImplementation(() => {
      signedIn = true;
      return Promise.resolve();
    });
    const { accept } = renderPage(() => (signedIn ? Promise.resolve(me) : Promise.reject(new ApiError(401))), undefined, client);

    fireEvent.click(await screen.findByRole('button', { name: 'I have an Aftory account or a Windows login' }));
    fireEvent.change(screen.getByLabelText('E-mail or Windows login'), { target: { value: 'olga' } });
    fireEvent.change(screen.getByLabelText('Password'), { target: { value: 'Wiosna2026!' } });
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('Acme')).toBeTruthy();
    expect(accept).toHaveBeenCalledWith(token);
  });

  it('asks a named person for a password and nothing else', async () => {
    const client = passwords(local, jan);
    let signedIn = false;
    client.registerWithInvitation.mockImplementation(() => {
      signedIn = true;
      return Promise.resolve();
    });
    renderPage(() => (signedIn ? Promise.resolve(me) : Promise.reject(new ApiError(401))), undefined, client);

    expect(await screen.findByRole('heading', { name: 'Join Acme' })).toBeTruthy();
    expect(screen.getByText('Hello Jan Kowalski!')).toBeTruthy();
    const login = await screen.findByLabelText<HTMLInputElement>('Login');
    expect([login.value, login.readOnly]).toEqual(['jkowalski', true]);
    expect(screen.queryByLabelText('Name')).toBeNull();
    expect(screen.queryByLabelText('E-mail')).toBeNull();
    fireEvent.change(screen.getByLabelText('New password'), {
      target: { value: 'trzy koty i jedna drabina' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Set the password and join' }));

    await waitFor(() => expect(window.location.pathname).toBe('/'));
    expect(client.registerWithInvitation).toHaveBeenCalledWith({
      token,
      password: 'trzy koty i jedna drabina',
    });
  });

  it('sends a person who already has an account to sign in with it', async () => {
    renderPage(() => Promise.reject(new ApiError(401)), undefined, passwords(local, { ...jan, hasAccount: true }));

    expect((await screen.findByLabelText<HTMLInputElement>('E-mail or login')).value).toBe('jkowalski');
    expect(screen.getByText(/already have an account in Aftory/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Set the password and join' })).toBeNull();
  });

  it('does not use up an invitation for somebody else when its author opens it', async () => {
    const { accept } = renderPage(() => Promise.resolve(me), undefined, passwords(local, jan));

    expect(await screen.findByText('This invitation is for Jan Kowalski, and you are signed in as Olga.')).toBeTruthy();
    expect(accept).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Join as Olga' }));

    expect(await screen.findByText('Acme')).toBeTruthy();
    expect(accept).toHaveBeenCalledWith(token);
  });

  it('accepts at once for the invited person, and after coming back from signing in', async () => {
    const first = renderPage(
      () =>
        Promise.resolve({
          ...me,
          user: { ...me.user, email: 'Jan@acme.example' },
        }),
      undefined,
      passwords(local, jan),
    );
    await waitFor(() => expect(first.accept).toHaveBeenCalledTimes(1));
    cleanup();

    window.history.replaceState(null, '', '/invite');
    window.sessionStorage.setItem('aftory.pendingInvitation', token);
    const second = renderPage(() => Promise.resolve(me), undefined, passwords(provider, jan));
    await waitFor(() => expect(second.accept).toHaveBeenCalledTimes(1));
  });

  it('does not offer a password for an invitation that no longer works', async () => {
    const client = passwords(local);
    client.openInvitation.mockImplementation(() => Promise.reject(new ApiError(400)));
    renderPage(() => Promise.reject(new ApiError(401)), undefined, client);

    expect(await screen.findByText(/invalid, already used or expired/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Create the account and join' })).toBeNull();
  });
});
