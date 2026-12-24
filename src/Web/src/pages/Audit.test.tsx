// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AuditEvent } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { Audit } from './Audit';

afterEach(cleanup);

const event = (id: string, over: Partial<AuditEvent> = {}): AuditEvent => ({
  id,
  occurredAt: '2026-12-01T10:00:00Z',
  actorType: 'user',
  actorId: 'u1',
  action: 'membership.revoked',
  objectType: 'membership',
  objectId: 'u2',
  outcome: 'succeeded',
  correlationId: 'c1',
  ...over,
});

describe('Audit', () => {
  it('shows actors by name, outcomes as words, and pages older events', async () => {
    const listAudit = vi
      .fn()
      .mockResolvedValueOnce({
        items: [event('e1'), event('e2', { action: 'access.denied', outcome: 'denied', actorType: 'system', actorId: null })],
        page: { nextCursor: 'c' },
      })
      .mockResolvedValueOnce({ items: [event('e3', { action: 'invitation.created' })], page: { nextCursor: null } });
    const listMembers = vi
      .fn()
      .mockResolvedValue([{ userId: 'u1', displayName: 'Alice', email: null, roles: ['administrator'], status: 'active', joinedAt: '', revokedAt: null }]);

    render(
      <I18nProvider initialLocale="en">
        <Audit tenant={{ tenantId: 't1', slug: 'a', name: 'Acme', roles: ['administrator'] }} listAudit={listAudit} listMembers={listMembers} />
      </I18nProvider>,
    );

    expect(await screen.findByText('Tried something their role does not allow')).toBeTruthy();
    expect(screen.getByText('access.denied')).toBeTruthy();
    expect(await screen.findAllByText('Alice')).toHaveLength(1);
    expect(screen.getByText('Refused')).toBeTruthy();
    expect(screen.getByText('System')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Show older' }));
    expect(await screen.findByText('Invited a person')).toBeTruthy();
    expect(listAudit).toHaveBeenLastCalledWith('t1', 'c');
    expect(screen.queryByRole('button', { name: 'Show older' })).toBeNull();
  });

  it('names the object with a link, keeps codes and identifiers in the details, and shows an unknown code as it is', async () => {
    const id = '01a2a5d6-5f17-702b-8e82-36c060ad706f';
    const listAudit = vi.fn().mockResolvedValue({
      items: [
        event('e1', {
          action: 'sbom.submitted',
          actorType: 'integration',
          actorId: 's1',
          actorName: 'Build server',
          objectType: 'release',
          objectId: id,
          objectName: 'Shop 1.4.1',
          objectPage: { type: 'release', id },
          details: { format: 'cyclonedx', size: 1200 },
        }),
        event('e2', { action: 'membership.roles_changed', details: { before: ['viewer'], after: ['operator'] } }),
        event('e3', { action: 'future.thing', objectType: 'future_object', objectId: 'x9' }),
        event('e4', { action: 'campaign.updated', objectType: 'campaign', objectId: 'gone' }),
      ],
      page: { nextCursor: null },
    });
    const listMembers = vi
      .fn()
      .mockResolvedValue([{ userId: 'u2', displayName: 'Bob', email: null, roles: ['operator'], status: 'active', joinedAt: '', revokedAt: null }]);
    render(
      <I18nProvider initialLocale="pl">
        <Audit tenant={{ tenantId: 't1', slug: 'a', name: 'Acme', roles: ['administrator'] }} listAudit={listAudit} listMembers={listMembers} />
      </I18nProvider>,
    );

    expect((await screen.findByRole('link', { name: 'Shop 1.4.1' })).getAttribute('href')).toBe(`/releases/${id}`);
    const row = (text: string) => screen.getByText(text).closest('tr') as HTMLElement;
    expect(row('Przekazano SBOM').textContent).toContain('Integracja: Build server');
    expect(row('Przekazano SBOM').querySelector('details')?.textContent).toContain('cyclonedx');
    expect(await screen.findByText('Bob')).toBeTruthy();
    expect(row('Zmieniono role członka').querySelector('details')?.textContent).toContain('["operator"]');
    expect(screen.getAllByText('future.thing').length).toBeGreaterThan(0);
    // An object that is gone keeps its kind in the row and its identifier in the details.
    expect(row('Zmieniono kampanię').textContent).toContain('Kampania');
    expect(row('Zmieniono kampanię').querySelector('details')?.textContent).toContain('campaign gone');
  });
});
