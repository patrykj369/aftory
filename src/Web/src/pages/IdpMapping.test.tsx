// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { IdpRoleMapping, Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { IdpMapping, type IdpMappingApi } from './IdpMapping';

afterEach(cleanup);

function second(list: HTMLElement[]): HTMLElement {
  const el = list[1];
  if (!el) throw new Error('expected a second element');
  return el;
}

const tenant = (roles: Membership['roles']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });
const mapping: IdpRoleMapping = {
  revision: 3,
  issuer: 'https://idp.test/realms/acme',
  groupsClaim: 'groups',
  rules: [{ group: 'aftory-ops', roles: ['operator'] }],
  updatedAt: '2026-12-11T09:00:00Z',
  updatedBy: 'u1',
  updatedByName: 'Alice',
};

function renderPanel(roles: Membership['roles'], client: IdpMappingApi, onSaved = vi.fn()) {
  render(
    <I18nProvider initialLocale="en">
      <IdpMapping tenant={tenant(roles)} client={client} products={[{ id: 'p1', name: 'Desk' }]} onSaved={onSaved} />
    </I18nProvider>,
  );
  return onSaved;
}

describe('IdpMapping', () => {
  it('shows the rules read-only to a security manager', async () => {
    renderPanel(['security-manager'], { getIdpMapping: vi.fn(() => Promise.resolve(mapping)), saveIdpMapping: vi.fn() });

    expect(await screen.findByText('aftory-ops')).toBeTruthy();
    expect(screen.getByText('On')).toBeTruthy();
    expect(screen.getByText('https://idp.test/realms/acme')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Save mapping' })).toBeNull();
  });

  it('says plainly when the mapping is off', async () => {
    renderPanel(['administrator'], {
      getIdpMapping: vi.fn(() => Promise.resolve({ ...mapping, revision: 0, issuer: null, rules: [], updatedAt: null })),
      saveIdpMapping: vi.fn(),
    });

    expect(await screen.findByText('Off: only invitations give access')).toBeTruthy();
    expect(screen.getByText('No rules. Add a group to switch the mapping on.')).toBeTruthy();
  });

  it('asks for groups of the Windows domain in its own words, without the ID token', async () => {
    renderPanel(['administrator'], {
      getIdpMapping: vi.fn(() => Promise.resolve({ ...mapping, issuer: 'aftory:domain', source: 'domain' as const })),
      saveIdpMapping: vi.fn(),
    });

    expect(await screen.findByLabelText(/name in the domain/)).toBeTruthy();
    expect(screen.queryByText('Groups claim in the ID token')).toBeNull();
    expect(screen.queryByText('aftory:domain')).toBeNull();
  });

  it('offers no rules where nothing knows groups', async () => {
    renderPanel(['administrator'], {
      getIdpMapping: vi.fn(() => Promise.resolve({ ...mapping, revision: 0, issuer: null, rules: [], updatedAt: null, source: 'none' as const })),
      saveIdpMapping: vi.fn(),
    });

    expect(await screen.findByText(/This server has neither for your account/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Save mapping' })).toBeNull();
  });

  it('saves the whole rule list on the revision it was loaded from and reports what changed', async () => {
    const saveIdpMapping = vi.fn(() =>
      Promise.resolve({
        mapping: { ...mapping, revision: 4, rules: [...mapping.rules, { group: 'aftory-sec', roles: ['security-manager' as const] }] },
        granted: 2,
        changed: 0,
        revoked: 1,
      }),
    );
    const onSaved = renderPanel(['administrator'], { getIdpMapping: vi.fn(() => Promise.resolve(mapping)), saveIdpMapping });

    await screen.findByDisplayValue('aftory-ops');
    fireEvent.click(screen.getByRole('button', { name: 'Add group' }));
    const inputs = screen.getAllByLabelText('Group (exact value from the claim)');
    fireEvent.change(second(inputs), { target: { value: ' aftory-sec ' } });
    const checks = screen.getAllByLabelText('Security manager');
    fireEvent.click(second(checks));
    fireEvent.click(second(screen.getAllByLabelText('Viewer')));
    fireEvent.click(second(screen.getAllByLabelText('Only chosen products')));
    fireEvent.click(screen.getByLabelText('Desk'));
    fireEvent.click(screen.getByRole('button', { name: 'Save mapping' }));

    expect(await screen.findByText('Saved and applied: 2 granted, 0 changed, 1 revoked.')).toBeTruthy();
    expect(saveIdpMapping).toHaveBeenCalledWith('t1', 3, [
      { group: 'aftory-ops', roles: ['operator'], productIds: null },
      { group: 'aftory-sec', roles: ['security-manager'], productIds: ['p1'] },
    ]);
    expect(onSaved).toHaveBeenCalled();
  });

  it('refuses an incomplete rule before sending and explains a refused last administrator', async () => {
    const saveIdpMapping = vi.fn(() => Promise.reject(new ApiError(409)));
    renderPanel(['administrator'], { getIdpMapping: vi.fn(() => Promise.resolve(mapping)), saveIdpMapping });

    await screen.findByDisplayValue('aftory-ops');
    fireEvent.click(screen.getByRole('button', { name: 'Add group' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save mapping' }));
    expect(await screen.findByText(/Each rule needs a group name and at least one role/)).toBeTruthy();
    expect(saveIdpMapping).not.toHaveBeenCalled();

    fireEvent.click(second(screen.getAllByRole('button', { name: 'Remove' })));
    fireEvent.click(screen.getByRole('button', { name: 'Save mapping' }));
    expect(await screen.findByText('This mapping would leave the organisation without an active administrator.')).toBeTruthy();
  });
});
