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

it('shows a page to an administrator without two parts of it sharing one React key', async () => {
  const errors = vi.spyOn(console, 'error').mockImplementation(() => undefined);
  const me = {
    user: { id: 'u1', displayName: 'Alice', email: null },
    memberships: [{ tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['administrator'] }],
  };
  vi.stubGlobal(
    'fetch',
    vi.fn((url: string) => Promise.resolve(url.endsWith('/me') ? Response.json(me) : Response.json({}, { status: 404 }))),
  );
  window.history.replaceState(null, '', '/vulnerabilities');
  render(
    <I18nProvider initialLocale="en">
      <SessionProvider>
        <App />
      </SessionProvider>
    </I18nProvider>,
  );
  expect(await screen.findByRole('heading', { level: 1 })).toBeTruthy();
  expect(errors.mock.calls.filter(([m]) => String(m).includes('same key'))).toEqual([]);
});
