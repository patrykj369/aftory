// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Me } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { SessionProvider } from '../session/SessionProvider';
import { AcceptInvitation } from './AcceptInvitation';

const token = 'a'.repeat(43);
const me: Me = { user: { id: 'u1', displayName: 'Olga', email: null }, memberships: [] };

beforeEach(() => {
  window.sessionStorage.clear();
  window.history.replaceState(null, '', `/invite#token=${token}`);
});
afterEach(cleanup);

function renderPage(
  loadMe: () => Promise<Me>,
  accept = vi.fn(() => Promise.resolve({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['operator' as const] })),
) {
  const redirect = vi.fn();
  render(
    <I18nProvider initialLocale="en">
      <SessionProvider loadMe={loadMe} redirect={redirect}>
        <AcceptInvitation accept={accept} />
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
});
