// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { ApiToken, ApiTokenList } from '../api/apiTokens';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { ApiTokens, type ApiTokensClient } from './ApiTokens';

afterEach(cleanup);

const member = (roles: Membership['roles']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const token = (over: Partial<ApiToken> = {}): ApiToken => ({
  id: 'k1',
  ownerId: 'u1',
  ownerName: 'Ola Operator',
  mine: true,
  name: 'Nightly export',
  prefix: 'aft_pat_Ab3x',
  scope: 'read',
  createdAt: '2026-12-01T08:00:00Z',
  expiresAt: '2099-03-01T08:00:00Z',
  lastUsedAt: null,
  revokedAt: null,
  revokedReason: null,
  active: true,
  ...over,
});

const list = (items: ApiToken[], over: Partial<ApiTokenList> = {}): ApiTokenList => ({
  items,
  lifetimeDays: [7, 30, 90, 180, 365],
  defaultLifetimeDays: 90,
  scopes: ['read'],
  maxActive: 10,
  ...over,
});

const client = (over: Partial<ApiTokensClient> = {}): ApiTokensClient => ({
  listApiTokens: vi.fn((_t: string, all: boolean) =>
    Promise.resolve(
      all
        ? list([token(), token({ id: 'k2', ownerId: 'u2', ownerName: 'Vera Viewer', mine: false, name: 'Dashboard', prefix: 'aft_pat_Zz90' })])
        : list([token(), token({ id: 'k3', name: 'Old script', revokedAt: '2026-12-02T08:00:00Z', revokedReason: 'administrator', active: false })]),
    ),
  ),
  createApiToken: vi.fn(() => Promise.resolve({ apiToken: token({ id: 'k9', name: 'CI check' }), token: 'aft_pat_shown_once' })),
  revokeApiToken: vi.fn(() => Promise.resolve(token({ revokedAt: '2026-12-14T08:00:00Z', revokedReason: 'owner', active: false }))),
  ...over,
});

const renderPage = (c: ApiTokensClient, roles: Membership['roles'] = ['operator']) =>
  render(
    <I18nProvider>
      <ApiTokens tenant={member(roles)} client={c} />
    </I18nProvider>,
  );

describe('ApiTokens', () => {
  it('lists own tokens with prefix and state as text, never the token', async () => {
    const c = client();
    renderPage(c);
    const mine = await screen.findByRole('table', { name: 'Your tokens here' });
    expect(within(mine).getAllByText('aft_pat_Ab3x…')).toHaveLength(2);
    expect(within(mine).getByText('Active')).toBeTruthy();
    expect(within(mine).getByText('Revoked by an administrator')).toBeTruthy();
    expect(within(mine).getAllByText('Not used yet')).toHaveLength(2);
    expect(c.listApiTokens).toHaveBeenCalledWith('t1', false, expect.anything());
    expect(screen.queryByRole('heading', { name: 'All tokens in the organisation' })).toBeNull();
  });

  it('issues a token with the chosen lifetime and shows it once', async () => {
    const c = client();
    renderPage(c);
    await screen.findByRole('heading', { name: 'New token' });
    fireEvent.change(screen.getByLabelText('Name'), { target: { value: ' CI check ' } });
    fireEvent.change(screen.getByLabelText('Expires after'), { target: { value: '30' } });
    fireEvent.click(screen.getByRole('button', { name: 'Issue token' }));
    expect(await screen.findByDisplayValue('aft_pat_shown_once')).toBeTruthy();
    expect(c.createApiToken).toHaveBeenCalledWith('t1', 'CI check', 30);
    expect(screen.getByText(/is not shown again/)).toBeTruthy();
  });

  it('revokes a token after a confirmation', async () => {
    const c = client();
    renderPage(c);
    fireEvent.click(await screen.findByRole('button', { name: 'Revoke: Nightly export' }));
    expect(c.revokeApiToken).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Revoke now' }));
    await vi.waitFor(() => expect(c.revokeApiToken).toHaveBeenCalledWith('t1', 'k1'));
  });

  it('shows an administrator every token of the organisation with its owner', async () => {
    const c = client();
    renderPage(c, ['administrator']);
    const all = await screen.findByRole('table', { name: 'All tokens in the organisation' });
    expect(within(all).getByText('Vera Viewer')).toBeTruthy();
    expect(c.listApiTokens).toHaveBeenCalledWith('t1', true, expect.anything());
  });

  it('offers no new token at the limit', async () => {
    const c = client({ listApiTokens: vi.fn(() => Promise.resolve(list([token()], { maxActive: 1 }))) });
    renderPage(c);
    expect(await screen.findByText(/the most allowed/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Issue token' })).toBeNull();
  });

  it('is in Polish too', async () => {
    window.localStorage.setItem('aftory.locale', 'pl');
    renderPage(client());
    expect(await screen.findByRole('heading', { name: 'Tokeny API' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Wydaj token' })).toBeTruthy();
    window.localStorage.removeItem('aftory.locale');
  });
});
