// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Me, Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { AppShell, initials } from './AppShell';

afterEach(cleanup);

const tenant = (roles: Membership['roles']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });
const me = (m: Membership): Me => ({ user: { id: 'u1', displayName: 'Alice', email: null }, memberships: [m] });

const shell = (roles: Membership['roles'], path = '/campaigns/c1', locale: 'en' | 'pl' = 'en') => {
  const t = tenant(roles);
  return render(
    <I18nProvider initialLocale={locale}>
      <AppShell path={path} me={me(t)} tenant={t} onSelectTenant={vi.fn()} onSignOut={() => Promise.resolve()}>
        <p>content</p>
      </AppShell>
    </I18nProvider>,
  );
};

describe('AppShell', () => {
  it('groups the navigation by the work and marks where you are', () => {
    shell(['administrator']);
    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    const security = within(nav).getByRole('list', { name: 'Security' });
    expect(
      within(security)
        .getAllByRole('link')
        .map((a) => a.textContent),
    ).toEqual([
      'Vulnerabilities',
      'Security alerts',
      'Advisory monitoring',
      'Gap Planner',
      'Campaigns',
      'Customer notices',
      'Public advisories',
      'Vulnerability reports',
      'CRA reporting',
      'Exploit data',
    ]);
    expect(within(security).getByRole('link', { name: 'Campaigns' }).getAttribute('aria-current')).toBe('location');
    expect(within(nav).getByRole('list', { name: 'Products and fleet' })).toBeTruthy();
    expect(within(nav).getByRole('list', { name: 'Evidence sources' })).toBeTruthy();
    expect(within(nav).getByRole('list', { name: 'Organisation' })).toBeTruthy();
    // No disabled placeholders: every entry leads somewhere.
    expect(nav.querySelector('[aria-disabled]')).toBeNull();
  });

  it('leaves out a group whose entries the role does not see', () => {
    shell(['viewer'], '/', 'pl');
    const nav = screen.getByRole('navigation', { name: 'Nawigacja główna' });
    expect(within(nav).queryByRole('list', { name: 'Źródła dowodów' })).toBeNull();
    expect(within(nav).queryByRole('link', { name: 'Członkowie' })).toBeNull();
    expect(within(nav).getByRole('link', { name: 'Przegląd' }).getAttribute('aria-current')).toBe('page');
  });

  it('keeps name, language and sign-out behind the avatar, closed by Escape or a click elsewhere', async () => {
    const t = tenant(['viewer']);
    const signOut = vi.fn(() => Promise.resolve());
    render(
      <I18nProvider initialLocale="en">
        <AppShell
          path="/"
          me={{ ...me(t), user: { id: 'u1', displayName: 'Alice Admin', email: 'alice@example.test' } }}
          tenant={t}
          onSelectTenant={vi.fn()}
          onSignOut={signOut}
        >
          <p>content</p>
        </AppShell>
      </I18nProvider>,
    );
    const account = screen.getByRole('button', { name: /Signed in as\s+Alice Admin/ });
    expect(account.textContent).toContain('AA');
    expect(screen.queryByRole('button', { name: 'Sign out' })).toBeNull();
    fireEvent.click(account);
    expect(screen.getByText('alice@example.test')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'PL' }));
    expect(await screen.findByRole('button', { name: 'Wyloguj' })).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Wyloguj' }));
    expect(signOut).toHaveBeenCalled();
    fireEvent.pointerDown(document.body);
    expect(screen.queryByRole('button', { name: 'Wyloguj' })).toBeNull();
    fireEvent.click(account);
    fireEvent.keyDown(window, { key: 'Escape' });
    expect(screen.queryByRole('button', { name: 'Wyloguj' })).toBeNull();
    expect(document.activeElement).toBe(account);
  });

  it('makes avatar initials from the first two words or the first two letters', () => {
    expect(initials('Alice Admin')).toBe('AA');
    expect(initials('jan.kowalski@example.test')).toBe('JK');
    expect(initials('olga')).toBe('OL');
  });

  it('opens the phone menu with a button and closes it with Escape, returning focus to the button', () => {
    shell(['viewer']);
    const toggle = screen.getByRole('button', { name: 'Menu' });
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(toggle.getAttribute('aria-controls')).toBe('app-menu');
    fireEvent.click(toggle);
    expect(screen.getByRole('button', { name: 'Close' }).getAttribute('aria-expanded')).toBe('true');
    fireEvent.keyDown(window, { key: 'Escape' });
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    expect(document.activeElement).toBe(toggle);
  });
});
