// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { IdpRoleMapping, Member, Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { Members } from './Members';

afterEach(cleanup);

function rowOf(el: HTMLElement): HTMLElement {
  const row = el.closest('tr');
  if (!row) throw new Error('not in a table row');
  return row;
}

const tenant = (roles: Membership['roles']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });
const alice: Member = {
  userId: 'u1',
  displayName: 'Alice',
  email: 'alice@example.test',
  roles: ['administrator'],
  status: 'active',
  joinedAt: '2026-12-01T10:00:00Z',
  revokedAt: null,
  source: 'invitation',
};
const olga: Member = {
  userId: 'u2',
  displayName: 'Olga',
  email: 'olga@example.test',
  roles: ['operator', 'viewer'],
  status: 'active',
  joinedAt: '2026-12-01T10:00:00Z',
  revokedAt: null,
  source: 'invitation',
};

const noMapping: IdpRoleMapping = { revision: 0, issuer: null, groupsClaim: 'groups', rules: [], updatedAt: null, updatedBy: null, updatedByName: null };

function client(overrides: Partial<Parameters<typeof Members>[0]['client']> = {}) {
  return {
    listMembers: vi.fn(() => Promise.resolve([alice, olga])),
    listInvitations: vi.fn(() => Promise.resolve([])),
    createInvitation: vi.fn(() => Promise.resolve({ id: 'i1', token: 'T'.repeat(43), roles: ['viewer' as const], expiresAt: '2026-12-08T10:00:00Z' })),
    changeRoles: vi.fn(() => Promise.resolve(olga)),
    revokeMember: vi.fn(() => Promise.resolve({ ...olga, status: 'revoked' as const })),
    invitationLink: (token: string) => `https://aftory.test/invite#token=${token}`,
    issuePasswordLink: vi.fn(() => Promise.resolve({ userId: 'u2', token: 'P'.repeat(43), expiresAt: '2026-12-08T10:00:00Z' })),
    passwordLink: (token: string) => `https://aftory.test/new-password#token=${token}`,
    getIdpMapping: vi.fn(() => Promise.resolve(noMapping)),
    saveIdpMapping: vi.fn(() => Promise.reject(new Error('not expected'))),
    ...overrides,
  };
}

const renderMembers = (roles: Membership['roles'], api = client(), onOwnRolesChanged?: () => void) => {
  render(
    <I18nProvider initialLocale="en">
      <Members tenant={tenant(roles)} currentUserId="u1" client={api} onOwnRolesChanged={onOwnRolesChanged} />
    </I18nProvider>,
  );
  return api;
};

describe('Members', () => {
  it('lists members with roles and status as text, and marks the current user', async () => {
    renderMembers(['administrator']);

    const row = rowOf(await screen.findByText('Olga'));
    expect(within(row).getByText('Operator, Viewer')).toBeTruthy();
    expect(within(row).getByText('Active')).toBeTruthy();
    expect(within(rowOf(screen.getByText('Alice'))).getByText('you')).toBeTruthy();
  });

  it('lets the first administrator take the security manager role too, and tells the session', async () => {
    const own = vi.fn();
    const api = renderMembers(['administrator'], client(), own);

    fireEvent.click(within(rowOf(await screen.findByText('Alice'))).getByRole('button', { name: 'Change roles' }));
    const form = screen.getByRole('group', { name: 'Roles of Alice' });
    expect((within(form).getByLabelText('Administrator') as HTMLInputElement).checked).toBe(true);
    fireEvent.click(within(form).getByLabelText('Security manager'));
    fireEvent.click(screen.getByRole('button', { name: 'Save roles' }));

    expect(await screen.findByText(/Roles saved/)).toBeTruthy();
    expect(api.changeRoles).toHaveBeenCalledWith('t1', 'u1', ['administrator', 'security-manager']);
    expect(own).toHaveBeenCalledOnce();
    expect(screen.queryByRole('group', { name: 'Roles of Alice' })).toBeNull();
  });

  it('does not save an empty set of roles and explains a refused change', async () => {
    const api = renderMembers(['administrator'], client({ changeRoles: vi.fn(() => Promise.reject(new ApiError(409, 'x'))) }));

    fireEvent.click(within(rowOf(await screen.findByText('Alice'))).getByRole('button', { name: 'Change roles' }));
    const form = screen.getByRole('group', { name: 'Roles of Alice' });
    fireEvent.click(within(form).getByLabelText('Administrator'));
    const save = screen.getByRole('button', { name: 'Save roles' }) as HTMLButtonElement;
    expect(save.disabled).toBe(true);
    fireEvent.click(within(form).getByLabelText('Viewer'));
    fireEvent.click(save);
    expect(await screen.findByText('An organisation must keep at least one active administrator.')).toBeTruthy();
    expect(api.changeRoles).toHaveBeenCalledOnce();
  });

  it('sends administrators to the identity provider for roles that come from its groups', async () => {
    renderMembers(['administrator'], client({ listMembers: vi.fn(() => Promise.resolve([alice, { ...olga, source: 'idp-mapping' as const }])) }));

    fireEvent.click(within(rowOf(await screen.findByText('Olga'))).getByRole('button', { name: 'Change roles' }));
    expect(screen.getByText(/come from the groups in your identity provider/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Save roles' })).toBeNull();
  });

  it('shows no invite form or revoke buttons to a security manager', async () => {
    renderMembers(['security-manager']);

    await screen.findByText('Olga');
    expect(screen.queryByRole('heading', { name: 'Invite a member' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Revoke access' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Change roles' })).toBeNull();
  });

  it('gives a link for a new password to people with an account in Aftory only, and shows a lock', async () => {
    const members = [alice, { ...olga, signsInWith: 'password' as const, lockedUntil: '2026-12-08T10:15:00Z' }];
    const api = renderMembers(['administrator'], client({ listMembers: vi.fn(() => Promise.resolve(members)) }));

    const row = rowOf(await screen.findByText('Olga'));
    expect(within(row).getByText(/Locked until/)).toBeTruthy();
    expect(within(rowOf(screen.getByText('Alice'))).queryByRole('button', { name: 'Link for a new password' })).toBeNull();
    fireEvent.click(within(row).getByRole('button', { name: 'Link for a new password' }));

    expect(((await screen.findByLabelText(/Link for a new password for Olga/)) as HTMLInputElement).value).toBe(
      `https://aftory.test/new-password#token=${'P'.repeat(43)}`,
    );
    expect(api.issuePasswordLink).toHaveBeenCalledWith('t1', 'u2');
  });

  it('says who can help when the person belongs to another organisation too', async () => {
    renderMembers(
      ['administrator'],
      client({
        listMembers: vi.fn(() => Promise.resolve([alice, { ...olga, signsInWith: 'password' as const }])),
        issuePasswordLink: vi.fn(() => Promise.reject(new ApiError(409, undefined, undefined, 'other_organisation'))),
      }),
    );

    fireEvent.click(await screen.findByRole('button', { name: 'Link for a new password' }));

    expect(await screen.findByText(/also belongs to another organisation/)).toBeTruthy();
  });

  it('asks for confirmation before revoking, then reloads', async () => {
    const api = renderMembers(['administrator']);
    const row = rowOf(await screen.findByText('Olga'));

    fireEvent.click(within(row).getByRole('button', { name: 'Revoke access' }));
    expect(api.revokeMember).not.toHaveBeenCalled();
    fireEvent.click(within(row).getByRole('button', { name: 'Confirm revoke' }));

    await vi.waitFor(() => expect(api.revokeMember).toHaveBeenCalledWith('t1', 'u2'));
    await vi.waitFor(() => expect(api.listMembers).toHaveBeenCalledTimes(2));
  });

  it('explains the last-administrator rule when the API refuses', async () => {
    renderMembers(['administrator'], client({ revokeMember: vi.fn(() => Promise.reject(new ApiError(409))) }));
    const row = rowOf(await screen.findByText('Alice'));

    fireEvent.click(within(row).getByRole('button', { name: 'Revoke access' }));
    fireEvent.click(within(row).getByRole('button', { name: 'Confirm revoke' }));

    expect(await screen.findByText(/at least one active administrator/)).toBeTruthy();
  });

  it('creates an invitation and shows the one-time link', async () => {
    const api = renderMembers(['administrator']);
    await screen.findByText('Olga');

    fireEvent.click(screen.getByLabelText('Operator'));
    fireEvent.click(screen.getByRole('button', { name: 'Create invitation link' }));

    await vi.waitFor(() => expect(api.createInvitation).toHaveBeenCalledWith('t1', { roles: ['viewer', 'operator'], note: undefined, expiresInDays: 7 }));
    expect(((await screen.findByLabelText(/shown only now/)) as HTMLInputElement).value).toBe(`https://aftory.test/invite#token=${'T'.repeat(43)}`);
  });

  it('refuses an invitation without roles before calling the API', async () => {
    const api = renderMembers(['administrator']);
    await screen.findByText('Olga');

    fireEvent.click(screen.getByLabelText('Viewer'));
    fireEvent.click(screen.getByRole('button', { name: 'Create invitation link' }));

    expect(await screen.findByText('Choose at least one role.')).toBeTruthy();
    expect(api.createInvitation).not.toHaveBeenCalled();
  });
});
