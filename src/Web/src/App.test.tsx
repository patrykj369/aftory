// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { App } from './App';
import { I18nProvider } from './i18n/I18nProvider';
import { SessionProvider } from './session/SessionProvider';

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  window.history.replaceState(null, '', '/');
});

const open = (path: string, role: string, products: { id: string; name: string }[] | null = null) => {
  const me = {
    user: { id: 'u1', displayName: 'Alice', email: null },
    memberships: [{ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role], products }],
  };
  vi.stubGlobal(
    'fetch',
    vi.fn((url: string) => Promise.resolve(url.endsWith('/me') ? Response.json(me) : Response.json({}, { status: 404 }))),
  );
  window.history.replaceState(null, '', path);
  render(
    <I18nProvider initialLocale="en">
      <SessionProvider>
        <App />
      </SessionProvider>
    </I18nProvider>,
  );
};

it('shows a page to an administrator without two parts of it sharing one React key', async () => {
  const errors = vi.spyOn(console, 'error').mockImplementation(() => undefined);
  open('/vulnerabilities', 'administrator');
  expect(await screen.findByRole('heading', { level: 1 })).toBeTruthy();
  expect(errors.mock.calls.filter(([m]) => String(m).includes('same key'))).toEqual([]);
});

it.each([
  ['/no-such-page', 'administrator'],
  ['/integrations', 'viewer'],
])('says that %s is not here for the %s instead of showing the overview', async (path, role) => {
  open(path, role);
  expect(await screen.findByRole('heading', { level: 1, name: 'This page is not here' })).toBeTruthy();
  expect(screen.getByRole('link', { name: 'Go to the overview' }).getAttribute('href')).toBe('/');
});

it.each([['/planner?campaignId=c1', '/campaigns/c1?tab=plan']])('leads the old address %s to %s', async (from, to) => {
  open(from, 'operator');
  await vi.waitFor(() => expect(window.location.pathname + window.location.search).toBe(to));
});

// PSCP-149 (docs/104): the server decides; the screens say that a limit holds and do not lead where it is closed.
const desk = [{ id: 'p1', name: 'Halvorn Desk' }];

it('says on a screen with data that it covers chosen products, and leaves out what belongs to the whole organisation', async () => {
  open('/campaigns', 'security-manager', desk);
  expect((await screen.findByRole('note')).textContent).toBe(
    'In your products: Halvorn Desk. Numbers, lists and reports leave out the rest of the organisation.',
  );
  const menu = screen.getByRole('navigation', { name: 'Main navigation' });
  expect(menu.textContent).toContain('Campaigns');
  for (const closed of ['Flows', 'Vulnerability reports']) expect(menu.textContent).not.toContain(closed);
});

it.each(['/flows', '/integrations', '/administration/members', '/installations/import'])('explains why %s is closed to a limited person', async (path) => {
  open(path, 'security-manager', desk);
  expect(await screen.findByRole('heading', { level: 1, name: 'This part belongs to the whole organisation' })).toBeTruthy();
  expect(screen.queryByRole('note')).toBeNull();
});
