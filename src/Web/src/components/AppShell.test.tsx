// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Me, Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { inSettings, isWithin, menu, settings } from '../navigation';
import { AppShell, initials } from './AppShell';

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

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
  const names = (list: HTMLElement) =>
    within(list)
      .getAllByRole('link')
      .map((a) => a.textContent?.trim());
  const main = () => screen.getByRole('main');

  it('shows daily work in named groups, with the settings last, and marks where you are', () => {
    shell(['administrator']);
    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    expect(names(within(nav).getByRole('list', { name: 'Response' }))).toEqual([
      'Alerts',
      'Teams and on call',
      'Flows',
      'Vulnerabilities',
      'Campaigns',
      'Gap planner',
      'Drill',
    ]);
    expect(names(within(nav).getByRole('list', { name: 'Products and customers' }))).toEqual([
      'Products',
      'Customers',
      'Installations',
      'Installation reports',
    ]);
    expect(names(within(nav).getByRole('list', { name: 'Reporting duties' }))).toEqual([
      'Customer scans',
      'Customer notices',
      'Public advisories',
      'Reported vulnerabilities',
      'CRA reporting',
    ]);
    expect([names(nav)[0], names(nav).at(-1)]).toEqual(['Overview', 'Settings']);
    expect(within(nav).getByRole('link', { name: 'Campaigns' }).getAttribute('aria-current')).toBe('location');
    expect(within(nav).getByRole('link', { name: 'Overview' }).getAttribute('aria-current')).toBeNull();
  });

  it('says beside an entry how much waits there, and marks what is urgent or late', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      new Response(JSON.stringify({ alerts: { count: 120, urgent: 2 }, campaigns: { count: 3, urgent: 0 }, reports: null, cra: { count: 0, urgent: 0 } }), {
        headers: { 'Content-Type': 'application/json' },
      }),
    );
    shell(['administrator']);
    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    const alerts = await within(nav).findByRole('link', { name: 'Alerts Waiting: 120, urgent or late: 2' });
    expect(alerts.querySelector('.nav-count--urgent')?.textContent).toContain('99+');
    expect(within(nav).getByRole('link', { name: 'Campaigns Waiting: 3' }).querySelector('.nav-count--urgent')).toBeNull();
    expect(within(nav).getByRole('link', { name: 'CRA reporting' })).toBeTruthy();
  });

  it('puts the screens of one subject side by side and keeps the menu entry marked', () => {
    shell(['administrator'], '/installations/versions');
    const tabs = screen.getByRole('navigation', { name: 'Installations' });
    expect(names(tabs)).toEqual(['All installations', 'Versions in use', 'Upgrades', 'Offline reports']);
    expect(within(tabs).getByRole('link', { name: 'Versions in use' }).getAttribute('aria-current')).toBe('page');
    expect(within(tabs).getByRole('link', { name: 'All installations' }).getAttribute('aria-current')).toBeNull();
    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    expect(within(nav).getByRole('link', { name: 'Installations' }).getAttribute('aria-current')).toBe('location');
  });

  it('leaves the row out on a deeper page, which has its own way back', () => {
    shell(['administrator'], '/installations/i1');
    expect(screen.queryByRole('navigation', { name: 'Installations' })).toBeNull();
  });

  it('leaves out what the role does not see', () => {
    shell(['viewer'], '/installations', 'pl');
    const nav = screen.getByRole('navigation', { name: 'Nawigacja główna' });
    expect(within(nav).queryByRole('link', { name: 'Zgłoszenia podatności' })).toBeNull();
    expect(within(nav).getByRole('link', { name: 'Ustawienia' })).toBeTruthy();
    expect(names(screen.getByRole('navigation', { name: 'Instalacje' }))).toEqual(['Wszystkie instalacje', 'Wersje w użyciu', 'Aktualizacje']);
  });

  it('leads back to the settings from a page that belongs there', () => {
    shell(['administrator'], '/administration/audit');
    expect(within(main()).getByRole('link', { name: 'Settings' }).getAttribute('href')).toBe('/settings');
    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    expect(within(nav).getByRole('link', { name: 'Settings' }).getAttribute('aria-current')).toBe('location');
  });

  it('keeps questions about data one click away on every page', () => {
    shell(['viewer']);
    expect(screen.getByRole('link', { name: 'Ask' }).getAttribute('href')).toBe('/questions');
  });

  it('keeps every screen of the old menu within reach, each in one place', () => {
    const tabs = menu.flatMap((e) => e.tabs ?? [e]).map((e) => e.href);
    const all = [...tabs, ...settings.flatMap((g) => g.entries.map((e) => e.href))];
    expect(new Set(all).size).toBe(all.length);
    for (const old of [
      ...['/', '/products', '/installations', '/customers', '/fleet/reports', '/vulnerabilities', '/vulnerability-monitoring', '/security-alerts'],
      ...['/exploit-data', '/campaigns', '/customer-notices', '/public-advisories', '/vulnerability-reports', '/cra', '/integrations'],
      ...['/offline-reports', '/administration/members', '/administration/alert-rules', '/administration/ai'],
      ...['/api-tokens', '/administration/audit', '/account/alerts', '/administration/license', '/about'],
    ])
      expect(all, old).toContain(old);
    for (const href of all) expect(Number(inSettings(href)) + menu.filter((e) => isWithin(href, e)).length, href).toBe(1);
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

  it('offers no menu to a person without an organisation, only their account', () => {
    render(
      <I18nProvider initialLocale="en">
        <AppShell
          path="/"
          me={{ user: { id: 'u1', displayName: 'Alice', email: null }, memberships: [] }}
          tenant={null}
          onSelectTenant={vi.fn()}
          onSignOut={() => Promise.resolve()}
        >
          <p>content</p>
        </AppShell>
      </I18nProvider>,
    );
    expect(screen.queryByRole('navigation', { name: 'Main navigation' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Menu' })).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: /Signed in as/ }));
    expect(screen.getByRole('button', { name: 'Sign out' })).toBeTruthy();
  });
});
