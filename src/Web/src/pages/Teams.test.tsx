// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Member, Membership, Role } from '../api/identity';
import type { Team } from '../api/teams';
import { I18nProvider } from '../i18n/I18nProvider';
import { Teams, type TeamsClient } from './Teams';

afterEach(cleanup);

const tenant = (role: Role): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles: [role] });
const ann = { id: 'ann', name: 'Ann Lee' };
const bob = { id: 'bob', name: 'Bob Ray' };
const team: Team = {
  id: 'x1',
  name: 'PSIRT',
  description: null,
  lead: ann,
  members: [ann, bob],
  products: [{ id: 'p1', name: 'Desk' }],
  rotation: ['ann', 'bob'],
  shiftDays: 7,
  rotationStart: '2026-12-21',
  handoverTime: '09:00',
  timeZone: 'Europe/Warsaw',
  shifts: [
    { person: bob, from: '2026-12-24T08:00:00Z', to: '2026-12-26T08:00:00Z', substitute: true },
    { person: ann, from: '2026-12-26T08:00:00Z', to: '2026-12-28T08:00:00Z', substitute: false },
  ],
  substitutes: [{ id: 's1', person: bob, from: '2026-12-24T08:00:00Z', to: '2026-12-26T08:00:00Z' }],
  openAlerts: 3,
  unacknowledged: 2,
  revision: 4,
  updatedAt: '2026-12-24T08:00:00Z',
};
const client = (over: Partial<TeamsClient> = {}): TeamsClient => ({
  listTeams: vi.fn(() => Promise.resolve({ items: [team], productsWithoutTeam: [{ id: 'p2', name: 'Gateway' }], maxTeams: 100 })),
  saveTeam: vi.fn(() => Promise.resolve(team)),
  removeTeam: vi.fn(() => Promise.resolve(undefined)),
  addSubstitute: vi.fn(() => Promise.resolve(team)),
  removeSubstitute: vi.fn(() => Promise.resolve(undefined)),
  listMembers: vi.fn(() =>
    Promise.resolve([ann, bob].map((p) => ({ userId: p.id, displayName: p.name, email: null, roles: ['operator'], status: 'active' }) as unknown as Member)),
  ),
  ...over,
});
const show = (c: TeamsClient, role: Role, userId: string) =>
  render(
    <I18nProvider initialLocale="en">
      <Teams tenant={tenant(role)} userId={userId} client={c} />
    </I18nProvider>,
  );

it('shows everybody whom to call, what waits for the team and which products nobody answers for', async () => {
  show(client(), 'viewer', 'vic');
  const panel = await screen.findByRole('region', { name: 'PSIRT' });
  expect(within(panel).getByText('On call now').parentElement?.textContent).toContain('Bob Ray');
  expect(within(panel).getByText('On call now').parentElement?.textContent).toContain('stands in');
  expect(within(panel).getByRole('link', { name: 'Not acknowledged: 2 of 3' }).getAttribute('href')).toBe('/security-alerts?team=x1');
  expect(within(panel).getByRole('list', { name: 'Turns from now on' }).children).toHaveLength(2);
  expect(screen.getByText(/No team answers for:.*Gateway/)).toBeTruthy();
  expect(screen.queryByRole('button')).toBeNull();
});

it('lets a member of the team, but not another operator, say who stands in', async () => {
  const c = client();
  show(c, 'operator', 'eve');
  await screen.findByRole('region', { name: 'PSIRT' });
  expect(screen.queryByRole('button')).toBeNull();
  cleanup();

  show(c, 'operator', 'ann');
  fireEvent.click(await screen.findByRole('button', { name: 'Set a stand-in' }));
  fireEvent.change(screen.getByLabelText('Who stands in'), { target: { value: 'ann' } });
  fireEvent.change(screen.getByLabelText('From'), { target: { value: '2027-01-02T09:00' } });
  fireEvent.change(screen.getByLabelText('To'), { target: { value: '2027-01-03T09:00' } });
  fireEvent.click(screen.getByRole('button', { name: 'Save the stand-in' }));
  await waitFor(() => expect(c.addSubstitute).toHaveBeenCalledWith('t1', 'x1', expect.objectContaining({ userId: 'ann' })));
  expect(await screen.findByText('Stand-in saved.')).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Edit the team' })).toBeNull();
});

it('keeps the order of turns the administrator sets, and says why a change was refused', async () => {
  const c = client({ saveTeam: vi.fn<TeamsClient['saveTeam']>(() => Promise.reject(new ApiError(400, undefined, { productIds: ['Another team has it.'] }))) });
  show(c, 'administrator', 'nina');
  fireEvent.click(await screen.findByRole('button', { name: 'Edit the team' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Move Bob Ray earlier' }));
  fireEvent.click(screen.getByRole('checkbox', { name: 'Gateway' }));
  fireEvent.click(screen.getByRole('button', { name: 'Save the team' }));
  await waitFor(() => expect(c.saveTeam).toHaveBeenCalled());
  const input = vi.mocked(c.saveTeam).mock.calls[0]?.[2];
  expect(input).toMatchObject({ rotation: ['bob', 'ann'], productIds: ['p1', 'p2'], revision: 4 });
  expect((await screen.findByRole('alert')).textContent).toContain('Another team has it.');
});
