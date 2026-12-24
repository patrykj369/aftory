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

const open = (path: string, role: string) => {
  const me = {
    user: { id: 'u1', displayName: 'Alice', email: null },
    memberships: [{ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] }],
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

it.each([
  ['/planner?campaignId=c1', '/campaigns/c1?tab=plan'],
  ['/planner', '/campaigns'],
])('leads the old address %s to %s', async (from, to) => {
  open(from, 'operator');
  await vi.waitFor(() => expect(window.location.pathname + window.location.search).toBe(to));
});
