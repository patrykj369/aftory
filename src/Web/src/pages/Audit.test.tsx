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
      .mockResolvedValueOnce({ items: [event('e1'), event('e2', { action: 'access.denied', outcome: 'denied', actorType: 'system', actorId: null })], page: { nextCursor: 'c' } })
      .mockResolvedValueOnce({ items: [event('e3', { action: 'invitation.created' })], page: { nextCursor: null } });
    const listMembers = vi.fn().mockResolvedValue([{ userId: 'u1', displayName: 'Alice', email: null, roles: ['administrator'], status: 'active', joinedAt: '', revokedAt: null }]);

    render(
      <I18nProvider initialLocale="en">
        <Audit tenant={{ tenantId: 't1', slug: 'a', name: 'Acme', roles: ['administrator'] }} listAudit={listAudit} listMembers={listMembers} />
      </I18nProvider>,
    );

    expect(await screen.findByText('access.denied')).toBeTruthy();
    expect(await screen.findAllByText('Alice')).toHaveLength(1);
    expect(screen.getByText('Refused')).toBeTruthy();
    expect(screen.getByText('System')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Show older' }));
    expect(await screen.findByText('invitation.created')).toBeTruthy();
    expect(listAudit).toHaveBeenLastCalledWith('t1', 'c');
    expect(screen.queryByRole('button', { name: 'Show older' })).toBeNull();
  });
});
