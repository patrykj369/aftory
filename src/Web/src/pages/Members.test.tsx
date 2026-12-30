// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { IdpRoleMapping, IssuedInvitation, LinkMail, Member, Membership } from '../api/identity';
import type { Product } from '../api/products';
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

const jan = {
  firstName: 'Jan',
  lastName: 'Kowalski',
  email: 'jan@acme.example',
  login: 'jkowalski',
};
const issued = (mail: LinkMail = { status: 'sent', address: jan.email, reason: null }, hasAccount = false): IssuedInvitation => ({
  id: 'i1',
  token: 'T'.repeat(43),
  person: jan,
  roles: ['viewer'],
  expiresAt: '2026-12-08T10:00:00Z',
  hasAccount,
  mail,
});
const waiting = {
  id: 'i1',
  person: jan,
  expired: true,
  roles: ['viewer' as const],
  note: null,
  createdAt: '2026-12-01T10:00:00Z',
  expiresAt: '2026-12-08T10:00:00Z',
};

const product = (id: string, name: string): Product => ({
  id,
  name,
  externalId: name.toLowerCase(),
  createdAt: '2026-12-01T10:00:00Z',
  releaseCount: 0,
  archived: false,
  archivedAt: null,
  latestReleaseAt: null,
});
const products = { items: [product('p1', 'Desk'), product('p2', 'Gateway')], page: { total: 2, nextCursor: null } };

function client(overrides: Partial<Parameters<typeof Members>[0]['client']> = {}) {
  return {
    listMembers: vi.fn(() => Promise.resolve([alice, olga])),
    listInvitations: vi.fn(() => Promise.resolve([])),
    createInvitation: vi.fn(() => Promise.resolve(issued())),
    renewInvitation: vi.fn(() => Promise.resolve(issued())),
    withdrawInvitation: vi.fn(() => Promise.resolve(undefined)),
    changeRoles: vi.fn(() => Promise.resolve(olga)),
    changeProducts: vi.fn(() => Promise.resolve(olga)),
    listProducts: vi.fn(() => Promise.resolve(products)),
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

    fireEvent.click(within(rowOf(await screen.findByText('Alice'))).getByRole('button', { name: 'Change access' }));
    const form = screen.getByRole('group', { name: 'Roles of Alice' });
    expect((within(form).getByLabelText('Administrator') as HTMLInputElement).checked).toBe(true);
    fireEvent.click(within(form).getByLabelText('Security manager'));
    fireEvent.click(screen.getByRole('button', { name: 'Save access' }));

    expect(await screen.findByText(/Access saved/)).toBeTruthy();
    expect(api.changeRoles).toHaveBeenCalledWith('t1', 'u1', ['administrator', 'security-manager']);
    expect(own).toHaveBeenCalledOnce();
    expect(screen.queryByRole('group', { name: 'Roles of Alice' })).toBeNull();
  });

  it('does not save an empty set of roles and explains a refused change', async () => {
    const api = renderMembers(['administrator'], client({ changeRoles: vi.fn(() => Promise.reject(new ApiError(409, 'x'))) }));

    fireEvent.click(within(rowOf(await screen.findByText('Alice'))).getByRole('button', { name: 'Change access' }));
    const form = screen.getByRole('group', { name: 'Roles of Alice' });
    fireEvent.click(within(form).getByLabelText('Administrator'));
    const save = screen.getByRole('button', { name: 'Save access' }) as HTMLButtonElement;
    expect(save.disabled).toBe(true);
    fireEvent.click(within(form).getByLabelText('Viewer'));
    fireEvent.click(save);
    expect(await screen.findByText('An organisation must keep at least one active administrator.')).toBeTruthy();
    expect(api.changeRoles).toHaveBeenCalledOnce();
  });

  it('sends administrators to the identity provider for roles that come from its groups', async () => {
    renderMembers(['administrator'], client({ listMembers: vi.fn(() => Promise.resolve([alice, { ...olga, source: 'idp-mapping' as const }])) }));

    fireEvent.click(within(rowOf(await screen.findByText('Olga'))).getByRole('button', { name: 'Change access' }));
    expect(screen.getByText(/come from the groups in your identity provider/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Save access' })).toBeNull();
  });

  it('limits a member to chosen products before the new roles hold, and lifts the limit', async () => {
    const calls: string[] = [];
    const api = renderMembers(
      ['administrator'],
      client({
        listMembers: vi.fn(() => Promise.resolve([alice, { ...olga, productIds: ['p2'] }])),
        changeProducts: vi.fn(() => Promise.resolve(olga).finally(() => calls.push('products'))),
        changeRoles: vi.fn(() => Promise.resolve(olga).finally(() => calls.push('roles'))),
      }),
    );

    const row = rowOf(await screen.findByText('Olga'));
    expect(await within(row).findByText('Only: Gateway')).toBeTruthy();
    fireEvent.click(within(row).getByRole('button', { name: 'Change access' }));
    const form = screen.getByRole('button', { name: 'Save access' }).closest('form') as HTMLElement;
    const save = screen.getByRole('button', { name: 'Save access' }) as HTMLButtonElement;
    fireEvent.click(within(form).getByLabelText('Gateway'));
    expect(save.disabled).toBe(true);
    fireEvent.click(within(form).getByLabelText('Desk'));
    fireEvent.click(within(screen.getByRole('group', { name: 'Roles of Olga' })).getByLabelText('Security manager'));
    fireEvent.click(save);
    expect(await screen.findByText(/Access saved/)).toBeTruthy();
    expect(api.changeProducts).toHaveBeenCalledWith('t1', 'u2', ['p1']);
    expect(calls).toEqual(['products', 'roles']);

    fireEvent.click(within(rowOf(await screen.findByText('Olga'))).getByRole('button', { name: 'Change access' }));
    const again = screen.getByRole('button', { name: 'Save access' });
    fireEvent.click(within(again.closest('form') as HTMLElement).getByLabelText('All products'));
    fireEvent.click(again);
    await vi.waitFor(() => expect(api.changeProducts).toHaveBeenLastCalledWith('t1', 'u2', null));
    expect(api.changeRoles).toHaveBeenCalledOnce();
  });

  it('offers no limit for an administrator, whom none can hold', async () => {
    renderMembers(['administrator']);
    fireEvent.click(within(rowOf(await screen.findByText('Alice'))).getByRole('button', { name: 'Change access' }));
    const form = screen.getByRole('button', { name: 'Save access' }).closest('form') as HTMLElement;
    expect(within(form).getByText('An administrator always sees every product.')).toBeTruthy();
    expect(within(form).queryByLabelText('Only chosen products')).toBeNull();
  });

  it('shows no invite form or revoke buttons to a security manager', async () => {
    renderMembers(['security-manager']);

    await screen.findByText('Olga');
    expect(screen.queryByRole('heading', { name: 'Invite a member' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Revoke access' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Change access' })).toBeNull();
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
    expect(api.issuePasswordLink).toHaveBeenCalledWith('t1', 'u2', 'en');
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

  const fill = (values: Record<string, string>) => {
    for (const [label, value] of Object.entries(values)) fireEvent.change(screen.getByLabelText(label), { target: { value } });
  };
  const person = {
    'First name': 'Jan',
    'Last name': 'Kowalski',
    'E-mail': 'jan@acme.example',
  };

  it('invites a named person, shows the one-time link and says that it was also e-mailed', async () => {
    const api = renderMembers(['administrator']);
    await screen.findByText('Olga');

    fill(person);
    expect(screen.getByLabelText<HTMLInputElement>(/^Login/).value).toBe('jan@acme.example');
    fireEvent.change(screen.getByLabelText(/^Login/), {
      target: { value: 'jkowalski' },
    });
    fireEvent.click(screen.getByLabelText('Operator'));
    fireEvent.click(screen.getByRole('button', { name: 'Create invitation link' }));

    await vi.waitFor(() =>
      expect(api.createInvitation).toHaveBeenCalledWith('t1', {
        ...jan,
        roles: ['viewer', 'operator'],
        note: undefined,
        expiresInDays: 7,
        language: 'en',
      }),
    );
    expect((await screen.findByLabelText<HTMLInputElement>('Invitation link for Jan Kowalski. It is shown only now and cannot be recovered.')).value).toBe(
      `https://aftory.test/invite#token=${'T'.repeat(43)}`,
    );
    expect(screen.getByText('Also sent to jan@acme.example.')).toBeTruthy();
    expect(screen.getByLabelText<HTMLInputElement>('First name').value).toBe('');
  });

  it('says why the e-mail did not go out, and that the link has to be passed on', async () => {
    const answers = [
      issued({
        status: 'failed',
        address: jan.email,
        reason: 'recipient_refused',
      }),
      issued({ status: 'off', address: jan.email, reason: 'no_mailbox' }, true),
      issued({ status: 'off', address: jan.email, reason: 'no_public_url' }),
    ];
    renderMembers(
      ['administrator'],
      client({
        createInvitation: vi.fn(() => Promise.resolve(answers.shift() ?? issued())),
      }),
    );
    await screen.findByText('Olga');
    const create = () => {
      fill(person);
      fireEvent.click(screen.getByRole('button', { name: 'Create invitation link' }));
    };

    create();
    expect(await screen.findByText(/did not go out, so pass the link on yourself\. The mail server does not accept this recipient/)).toBeTruthy();
    create();
    expect((await screen.findByRole('link', { name: 'Set up mail' })).getAttribute('href')).toBe('/administration/mail');
    expect(screen.getByText(/already has an account in Aftory/)).toBeTruthy();
    create();
    expect(await screen.findByText(/AFTORY_PUBLIC_URL/)).toBeTruthy();
  });

  it('explains a login that is taken, already invited or malformed', async () => {
    const refusals = [
      new ApiError(409, undefined, undefined, 'login_taken'),
      new ApiError(409, undefined, undefined, 'already_invited'),
      new ApiError(400, undefined, { login: ['no'] }),
    ];
    renderMembers(
      ['administrator'],
      client({
        createInvitation: vi.fn(() => Promise.reject(refusals.shift())),
      }),
    );
    await screen.findByText('Olga');
    fill(person);

    for (const text of [/already has this login/, /already waiting below/, /A login is an e-mail address, or/]) {
      fireEvent.click(screen.getByRole('button', { name: 'Create invitation link' }));
      expect(await screen.findByText(text)).toBeTruthy();
    }
    expect(screen.getByLabelText<HTMLInputElement>('First name').value).toBe('Jan');
  });

  it('shows whom an invitation waits for, makes a new link and withdraws it after a confirmation', async () => {
    const api = renderMembers(['administrator'], client({ listInvitations: vi.fn(() => Promise.resolve([waiting])) }));

    expect(await screen.findByText('Jan Kowalski')).toBeTruthy();
    expect(screen.getByText('jkowalski · jan@acme.example')).toBeTruthy();
    expect(screen.getByText(/Expired/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'New link' }));
    expect(await screen.findByText('Also sent to jan@acme.example.')).toBeTruthy();
    expect(api.renewInvitation).toHaveBeenCalledWith('t1', 'i1', 'en');

    fireEvent.click(screen.getByRole('button', { name: 'Withdraw' }));
    expect(api.withdrawInvitation).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Confirm withdrawing' }));
    await vi.waitFor(() => expect(api.withdrawInvitation).toHaveBeenCalledWith('t1', 'i1'));
    await vi.waitFor(() => expect(api.listInvitations).toHaveBeenCalledTimes(3));
    expect(screen.queryByText('Also sent to jan@acme.example.')).toBeNull();
  });

  it('gives a security manager the pending list without its actions', async () => {
    renderMembers(['security-manager'], client({ listInvitations: vi.fn(() => Promise.resolve([waiting])) }));

    expect(await screen.findByText('Jan Kowalski')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'New link' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Withdraw' })).toBeNull();
  });

  it('refuses an invitation without roles before calling the API', async () => {
    const api = renderMembers(['administrator']);
    await screen.findByText('Olga');

    fill(person);
    fireEvent.click(screen.getByLabelText('Viewer'));
    fireEvent.click(screen.getByRole('button', { name: 'Create invitation link' }));

    expect(await screen.findByText('Choose at least one role.')).toBeTruthy();
    expect(api.createInvitation).not.toHaveBeenCalled();
  });
});
