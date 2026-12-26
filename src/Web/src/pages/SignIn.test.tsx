// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Me, SignInMethods } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { SessionProvider } from '../session/SessionProvider';
import { MyPassword, NewPassword } from './Password';
import { SignIn } from './SignIn';

afterEach(cleanup);

const clientWith = (methods: Partial<SignInMethods>) => ({
  openInvitation: vi.fn(() => Promise.resolve({ organisation: '', person: null, hasAccount: false })),
  fetchSignInMethods: vi.fn(() => Promise.resolve({ provider: false, password: false, passwordMinLength: 15, ...methods })),
  signInWithPassword: vi.fn(() => Promise.resolve()),
  registerWithInvitation: vi.fn(() => Promise.resolve()),
  resetPassword: vi.fn(() => Promise.resolve()),
  changePassword: vi.fn(() => Promise.resolve()),
  linkDomain: vi.fn(() => Promise.resolve()),
  leaveDomain: vi.fn(() => Promise.resolve()),
});

function renderSignIn(client: ReturnType<typeof clientWith>) {
  const onSignIn = vi.fn();
  const onSignedIn = vi.fn();
  render(
    <I18nProvider initialLocale="en">
      <SignIn failed={false} onSignIn={onSignIn} onSignedIn={onSignedIn} client={client} />
    </I18nProvider>,
  );
  return { onSignIn, onSignedIn };
}

const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });

describe('SignIn', () => {
  it('offers only the company account when the installation leaves sign-in to it', async () => {
    const { onSignIn } = renderSignIn(clientWith({ provider: true }));

    fireEvent.click(await screen.findByRole('button', { name: 'Sign in' }));

    expect(onSignIn).toHaveBeenCalledTimes(1);
    expect(screen.queryByLabelText('Password')).toBeNull();
  });

  it('signs in with an e-mail and a password', async () => {
    const client = clientWith({ password: true });
    const { onSignedIn } = renderSignIn(client);

    await screen.findByLabelText('E-mail or login');
    type('E-mail or login', 'anna@halvorn.example');
    type('Password', 'trzy koty i jedna drabina');
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    await waitFor(() => expect(onSignedIn).toHaveBeenCalledTimes(1));
    expect(client.signInWithPassword).toHaveBeenCalledWith('anna@halvorn.example', 'trzy koty i jedna drabina');
    expect(screen.queryByRole('button', { name: 'Sign in with your company account' })).toBeNull();
  });

  it('explains a refusal and too many attempts, and can show what was typed', async () => {
    const client = clientWith({ password: true, provider: true });
    client.signInWithPassword.mockRejectedValueOnce(new ApiError(401)).mockRejectedValueOnce(new ApiError(429));
    const { onSignedIn } = renderSignIn(client);

    await screen.findByLabelText('E-mail or login');
    type('E-mail or login', 'anna@halvorn.example');
    type('Password', 'wrong');
    expect(screen.getByLabelText('Password').getAttribute('type')).toBe('password');
    fireEvent.click(screen.getByLabelText('Show the password'));
    expect(screen.getByLabelText('Password').getAttribute('type')).toBe('text');
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    expect((await screen.findByRole('alert')).textContent).toMatch(/wrong/);
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    await waitFor(() => expect(screen.getByRole('alert').textContent).toMatch(/Too many attempts/));

    expect(onSignedIn).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: 'Sign in with your company account' })).toBeTruthy();
  });

  it('takes a Windows login in the same form, and says when the domain does not answer', async () => {
    const client = clientWith({ password: true, domain: true });
    client.signInWithPassword.mockRejectedValueOnce(new ApiError(503));
    const { onSignedIn } = renderSignIn(client);

    expect((await screen.findByLabelText('E-mail or Windows login')).getAttribute('type')).toBe('text');
    type('E-mail or Windows login', 'FIRMA\\anna');
    type('Password', 'Wiosna2026!');
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));
    expect((await screen.findByRole('alert')).textContent).toMatch(/domain does not answer/);
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }));

    await waitFor(() => expect(onSignedIn).toHaveBeenCalledTimes(1));
    expect(client.signInWithPassword).toHaveBeenLastCalledWith('FIRMA\\anna', 'Wiosna2026!');
  });

  it('says so when nothing is set up', async () => {
    renderSignIn(clientWith({}));

    expect(await screen.findByText(/No way to sign in is set up/)).toBeTruthy();
  });
});

describe('new password', () => {
  it('takes the link out of the address bar, says why a password is refused and leads in', async () => {
    window.history.replaceState(null, '', `/new-password#token=${'b'.repeat(43)}`);
    const client = clientWith({ password: true });
    client.resetPassword.mockRejectedValueOnce(new ApiError(400, undefined, { password: ['Too easy to guess: a common word.'] }));
    render(
      <I18nProvider initialLocale="en">
        <SessionProvider loadMe={() => Promise.reject(new ApiError(401))} redirect={vi.fn()}>
          <NewPassword client={client} />
        </SessionProvider>
      </I18nProvider>,
    );

    expect(window.location.hash).toBe('');
    type('New password', 'password password');
    fireEvent.click(screen.getByRole('button', { name: 'Save and sign in' }));
    expect((await screen.findByRole('alert')).textContent).toMatch(/too easy to guess/);
    type('New password', 'trzy koty i jedna drabina');
    fireEvent.click(screen.getByRole('button', { name: 'Save and sign in' }));

    await waitFor(() => expect(window.location.pathname).toBe('/'));
    expect(client.resetPassword).toHaveBeenLastCalledWith('b'.repeat(43), 'trzy koty i jedna drabina');
  });

  const me = { id: 'u1', displayName: 'Anna', email: 'anna@halvorn.example', signedInWith: 'password' as const, domainAccount: null };
  const renderMine = (client: ReturnType<typeof clientWith>, user: Me['user']) => {
    const loadMe = vi.fn(() => Promise.resolve({ user, memberships: [] }));
    render(
      <I18nProvider initialLocale="en">
        <SessionProvider loadMe={loadMe} redirect={vi.fn()}>
          <MyPassword user={user} client={client} />
        </SessionProvider>
      </I18nProvider>,
    );
    return loadMe;
  };

  it('changes one’s own password and says the other sessions ended', async () => {
    const client = clientWith({ password: true });
    client.changePassword.mockRejectedValueOnce(new ApiError(409, undefined, undefined, 'wrong_password'));
    renderMine(client, me);

    type('Current password', 'old');
    type('New password', 'trzy koty i jedna drabina');
    fireEvent.click(screen.getByRole('button', { name: 'Change the password' }));
    expect((await screen.findByRole('alert')).textContent).toMatch(/current password is wrong/);
    fireEvent.click(screen.getByRole('button', { name: 'Change the password' }));

    expect(await screen.findByText(/Other sessions have ended/)).toBeTruthy();
    expect((screen.getByLabelText('New password') as HTMLInputElement).value).toBe('');
    expect(screen.queryByText('Link to your Windows account')).toBeNull();
  });

  it('links the account to a Windows account with both passwords, and says why the domain refused', async () => {
    const client = clientWith({ password: true, domain: true });
    client.linkDomain.mockRejectedValueOnce(new ApiError(409, undefined, undefined, 'domain_refused')).mockRejectedValueOnce(new ApiError(503));
    const loadMe = renderMine(client, me);

    const link = within(await screen.findByRole('region', { name: 'Link to your Windows account' }));
    fireEvent.change(link.getByLabelText('Windows login'), { target: { value: 'anna' } });
    fireEvent.change(link.getByLabelText('Windows password'), { target: { value: 'Wiosna2026!' } });
    fireEvent.change(link.getByLabelText('Your current Aftory password'), { target: { value: 'trzy koty i jedna drabina' } });
    const press = () => fireEvent.click(link.getByRole('button', { name: 'Link the accounts' }));
    press();
    expect((await link.findByRole('alert')).textContent).toMatch(/does not accept/);
    press();
    await waitFor(() => expect(link.getByRole('alert').textContent).toMatch(/does not answer/));
    const asked = loadMe.mock.calls.length;
    press();

    expect(await screen.findByText(/From now on use your Windows password/)).toBeTruthy();
    expect(client.linkDomain).toHaveBeenLastCalledWith('trzy koty i jedna drabina', 'anna', 'Wiosna2026!');
    expect(loadMe.mock.calls.length).toBe(asked + 1);
  });

  it('shows the linked Windows account and the way back to a password in Aftory', async () => {
    const client = clientWith({ password: true, domain: true });
    client.leaveDomain.mockRejectedValueOnce(new ApiError(409, undefined, undefined, 'wrong_password'));
    renderMine(client, { ...me, signedInWith: 'domain', domainAccount: 'FIRMA\\anna' });

    expect(screen.getByText(/FIRMA\\anna/)).toBeTruthy();
    fireEvent.change(await screen.findByLabelText('Windows password'), { target: { value: 'Wiosna2026!' } });
    type('New password', 'trzy koty i jedna drabina');
    fireEvent.click(screen.getByRole('button', { name: 'Set the password and unlink' }));
    expect((await screen.findByRole('alert')).textContent).toMatch(/domain does not accept/);
    fireEvent.click(screen.getByRole('button', { name: 'Set the password and unlink' }));

    expect(await screen.findByText(/^Unlinked/)).toBeTruthy();
  });
});
