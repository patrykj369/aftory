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
  const groupButton = (name: string) => screen.getByRole('button', { name });
  const names = (list: HTMLElement) =>
    within(list)
      .getAllByRole('link')
      .map((a) => a.textContent);

  it('opens only the group of the page you are on', () => {
    shell(['administrator']);
    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    expect(names(nav)).toEqual(['Overview', 'Ask about data', 'Verification plan', 'Campaigns']);
    expect(within(nav).getByRole('link', { name: 'Campaigns' }).getAttribute('aria-current')).toBe('location');
    expect(
      within(nav)
        .getAllByRole('button')
        .map((b) => [b.textContent, b.getAttribute('aria-expanded')]),
    ).toEqual([
      ['Products and fleet', 'false'],
      ['Vulnerabilities and alerts', 'false'],
      ['Planning and campaigns', 'true'],
      ['Notices and reports', 'false'],
      ['Evidence sources', 'false'],
      ['Organisation', 'false'],
    ]);
  });

  it('opens and folds a group by its name and says when your page is inside a folded one', () => {
    shell(['administrator']);
    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    fireEvent.click(groupButton('Notices and reports'));
    expect(names(within(nav).getByRole('list', { name: 'Notices and reports' }))).toEqual([
      'Customer notices',
      'Public advisories',
      'Vulnerability reports',
      'CRA reporting',
    ]);
    const planning = groupButton('Planning and campaigns');
    // Opening one leaves the other as it was, so nothing moves under the pointer.
    expect(planning.getAttribute('aria-expanded')).toBe('true');
    expect(planning.getAttribute('aria-current')).toBeNull();
    fireEvent.click(planning);
    expect(within(nav).queryByRole('link', { name: 'Campaigns' })).toBeNull();
    expect(planning.getAttribute('aria-current')).toBe('true');
  });

  it('folds the other groups again when you go somewhere', () => {
    const t = tenant(['administrator']);
    const at = (path: string) => (
      <I18nProvider initialLocale="en">
        <AppShell path={path} me={me(t)} tenant={t} onSelectTenant={vi.fn()} onSignOut={() => Promise.resolve()}>
          <p>content</p>
        </AppShell>
      </I18nProvider>
    );
    const { rerender } = render(at('/campaigns'));
    fireEvent.click(groupButton('Products and fleet'));
    rerender(at('/releases/r1'));
    expect(groupButton('Products and fleet').getAttribute('aria-expanded')).toBe('true');
    expect(groupButton('Planning and campaigns').getAttribute('aria-expanded')).toBe('false');
    rerender(at('/'));
    expect(groupButton('Products and fleet').getAttribute('aria-expanded')).toBe('false');
  });

  it('leaves out what the role does not see and shows a single entry without a group', () => {
    shell(['viewer'], '/', 'pl');
    const nav = screen.getByRole('navigation', { name: 'Nawigacja główna' });
    expect(names(nav)).toEqual(['Przegląd', 'Pytania o dane', 'Tokeny API']);
    expect(within(nav).queryByRole('button', { name: 'Źródła dowodów' })).toBeNull();
    expect(within(nav).queryByRole('button', { name: 'Organizacja' })).toBeNull();
    fireEvent.click(groupButton('Komunikaty i zgłoszenia'));
    expect(within(nav).queryByRole('link', { name: 'Zgłoszenia podatności' })).toBeNull();
    expect(within(nav).getByRole('link', { name: 'Przegląd' }).getAttribute('aria-current')).toBe('page');
  });

  it('keeps every entry within reach of an administrator, none twice', () => {
    shell(['administrator'], '/');
    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    within(nav)
      .getAllByRole('button')
      .forEach((b) => fireEvent.click(b));
    fireEvent.click(screen.getByRole('button', { name: /Signed in as/ }));
    const all = [...names(nav), ...names(screen.getByRole('list', { name: 'Your settings and version' }))];
    expect(all).toHaveLength(26);
    expect(new Set(all).size).toBe(26);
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
