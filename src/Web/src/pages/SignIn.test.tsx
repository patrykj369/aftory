// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { SignInMethods } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { SessionProvider } from '../session/SessionProvider';
import { MyPassword, NewPassword } from './Password';
import { SignIn } from './SignIn';

afterEach(cleanup);

const clientWith = (methods: Partial<SignInMethods>) => ({
  fetchSignInMethods: vi.fn(() => Promise.resolve({ provider: false, password: false, passwordMinLength: 15, ...methods })),
  signInWithPassword: vi.fn(() => Promise.resolve()),
  registerWithInvitation: vi.fn(() => Promise.resolve()),
  resetPassword: vi.fn(() => Promise.resolve()),
  changePassword: vi.fn(() => Promise.resolve()),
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

    await screen.findByLabelText('E-mail');
    type('E-mail', 'anna@halvorn.example');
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

    await screen.findByLabelText('E-mail');
    type('E-mail', 'anna@halvorn.example');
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

  it('changes one’s own password and says the other sessions ended', async () => {
    const client = clientWith({ password: true });
    client.changePassword.mockRejectedValueOnce(new ApiError(409, undefined, undefined, 'wrong_password'));
    render(
      <I18nProvider initialLocale="en">
        <MyPassword client={client} />
      </I18nProvider>,
    );

    type('Current password', 'old');
    type('New password', 'trzy koty i jedna drabina');
    fireEvent.click(screen.getByRole('button', { name: 'Change the password' }));
    expect((await screen.findByRole('alert')).textContent).toMatch(/current password is wrong/);
    fireEvent.click(screen.getByRole('button', { name: 'Change the password' }));

    expect(await screen.findByText(/Other sessions have ended/)).toBeTruthy();
    expect((screen.getByLabelText('New password') as HTMLInputElement).value).toBe('');
  });
});
