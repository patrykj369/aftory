// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { ApiError } from '../api/client';
import type { Me } from '../api/identity';
import { SessionProvider, useSession } from './SessionProvider';

const me: Me = {
  user: { id: 'u1', displayName: 'Alice', email: null },
  memberships: [
    { tenantId: 't1', slug: 'a', name: 'Acme', roles: ['administrator'] },
    { tenantId: 't2', slug: 'b', name: 'Beta', roles: ['viewer'] },
  ],
};

function Probe() {
  const { session } = useSession();
  return <p>{session.kind === 'ready' ? `ready:${session.tenant?.name ?? 'none'}` : session.kind}</p>;
}

const renderWith = (loadMe: () => Promise<Me>) =>
  render(
    <SessionProvider loadMe={loadMe}>
      <Probe />
    </SessionProvider>,
  );

beforeEach(() => window.localStorage.clear());
afterEach(cleanup);

describe('SessionProvider', () => {
  it('treats 401 as signed out and other failures as an error', async () => {
    renderWith(() => Promise.reject(new ApiError(401)));
    expect(await screen.findByText('anonymous')).toBeTruthy();
    cleanup();
    renderWith(() => Promise.reject(new ApiError(502)));
    expect(await screen.findByText('error')).toBeTruthy();
  });

  it('restores the remembered tenant only when it is one of the memberships', async () => {
    window.localStorage.setItem('aftory.tenant', 't2');
    renderWith(() => Promise.resolve(me));
    expect(await screen.findByText('ready:Beta')).toBeTruthy();
    cleanup();

    window.localStorage.setItem('aftory.tenant', 'someone-elses-tenant');
    renderWith(() => Promise.resolve(me));
    expect(await screen.findByText('ready:Acme')).toBeTruthy();
  });
});
