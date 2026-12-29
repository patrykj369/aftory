// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { ApiToken } from '../api/apiTokens';
import type { AssistantAccess } from '../api/assistantAccess';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { AiAssistant, type AiAssistantClient } from './AiAssistant';

afterEach(cleanup);

const access = (over: Partial<AssistantAccess> = {}): AssistantAccess => ({
  mode: 'names_hidden',
  revision: 3,
  updatedAt: '2026-12-29T10:00:00Z',
  address: 'https://aftory.acme.example/api/v1/mcp',
  addressConfirmed: true,
  questions: [],
  ...over,
});
const key = (over: Partial<ApiToken> = {}): ApiToken => ({
  id: 'k1',
  ownerId: 'u1',
  ownerName: 'Ola',
  mine: true,
  name: 'Claude Code',
  prefix: 'aft_pat_Ab3x',
  scope: 'assistant',
  createdAt: '2026-12-01T08:00:00Z',
  expiresAt: '2099-03-01T08:00:00Z',
  lastUsedAt: null,
  revokedAt: null,
  revokedReason: null,
  active: true,
  ...over,
});

function show(state: AssistantAccess, roles: Membership['roles'] = ['viewer'], over: Partial<AiAssistantClient> = {}) {
  const client: AiAssistantClient = {
    getAssistantAccess: vi.fn(() => Promise.resolve(state)),
    setAssistantAccess: vi.fn(() => Promise.resolve(state)),
    listApiTokens: vi.fn(() =>
      Promise.resolve({
        items: [key(), key({ id: 'k2', name: 'Nightly export', scope: 'read' })],
        lifetimeDays: [30, 90],
        defaultLifetimeDays: 90,
        scopes: ['read', 'assistant'],
        maxActive: 10,
      }),
    ),
    createApiToken: vi.fn(() => Promise.resolve({ apiToken: key(), token: 'aft_pat_secret' })),
    revokeApiToken: vi.fn(() => Promise.resolve(key())),
    ...over,
  };
  render(
    <I18nProvider initialLocale="en">
      <AiAssistant tenant={{ tenantId: 't1', slug: 'acme', name: 'Acme', roles }} client={client} />
    </I18nProvider>,
  );
  return client;
}

describe('AiAssistant', () => {
  it('says to a member that it is off and offers no key', async () => {
    show(access({ mode: 'off' }));
    expect(await screen.findByText(/An administrator can turn it on here/)).toBeTruthy();
    expect(screen.queryByRole('radio')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Create the key' })).toBeNull();
  });

  it('lets an administrator choose, and says what leaves Aftory before they save', async () => {
    const client = show(access({ mode: 'off' }), ['administrator']);
    const save = await screen.findByRole('button', { name: 'Save' });
    expect((save as HTMLButtonElement).disabled).toBe(true);
    expect(screen.queryByText(/go to the company that runs the assistant/)).toBeNull();
    fireEvent.click(screen.getByRole('radio', { name: /names hidden/ }));
    expect(screen.getByText(/go to the company that runs the assistant/)).toBeTruthy();
    fireEvent.click(save);
    expect(client.setAssistantAccess).toHaveBeenCalledWith('t1', 'names_hidden', 3);
  });

  it('tells when somebody else changed it first', async () => {
    show(access(), ['administrator'], {
      setAssistantAccess: vi.fn(() => Promise.reject(new ApiError(409, undefined, undefined, 'changed'))),
    });
    fireEvent.click(await screen.findByRole('radio', { name: /^No/ }));
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText(/Somebody else changed this/)).toBeTruthy();
  });

  it('gives instructions with the address and the key for the chosen assistant', async () => {
    const client = show(access());
    fireEvent.click(await screen.findByRole('button', { name: 'Create the key' }));
    expect(
      await screen.findByText('claude mcp add --transport http aftory https://aftory.acme.example/api/v1/mcp --header "Authorization: Bearer aft_pat_secret"'),
    ).toBeTruthy();
    expect(client.createApiToken).toHaveBeenCalledWith('t1', 'Claude Code', 90, 'assistant');

    fireEvent.change(screen.getByLabelText('Assistant'), {
      target: { value: 'claudeApp' },
    });
    expect(screen.getByText('Bearer aft_pat_secret')).toBeTruthy();
    expect(screen.getByText(/public address with HTTPS/)).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Assistant'), {
      target: { value: 'other' },
    });
    expect(screen.getByText(/"mcpServers"/)).toBeTruthy();
  });

  it('lists only the keys of assistants', async () => {
    show(access({ addressConfirmed: false }));
    const table = await screen.findByRole('table');
    expect(within(table).getByText('Claude Code')).toBeTruthy();
    expect(within(table).queryByText('Nightly export')).toBeNull();
    expect(screen.getByText(/The public address of Aftory is not set/)).toBeTruthy();
  });
});
