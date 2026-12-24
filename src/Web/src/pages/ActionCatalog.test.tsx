// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { CatalogAction } from '../api/planner';
import { I18nProvider } from '../i18n/I18nProvider';
import { ActionCatalog, type ActionCatalogClient } from './ActionCatalog';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const action = (over: Partial<CatalogAction> = {}): CatalogAction => ({
  id: 'a1',
  name: 'Monitoring export',
  type: 'monitoring_read',
  ownerRef: 'ops',
  resolutions: ['measure_runtime'],
  costMode: 'once',
  expectedMinutes: 30,
  waitHours: null,
  requiresCustomerContact: false,
  offlineReport: false,
  sourceId: null,
  productId: null,
  customerId: null,
  environment: null,
  active: true,
  revision: 2,
  createdAt: '',
  updatedAt: '',
  ...over,
});

const report = action({
  id: 'a2',
  name: 'Customer report',
  type: 'customer_report',
  costMode: 'per_installation',
  expectedMinutes: 60,
  requiresCustomerContact: true,
});

function client(over: Partial<ActionCatalogClient> = {}): ActionCatalogClient {
  return {
    listActions: vi.fn(() => Promise.resolve({ items: [action(), report] })),
    createAction: vi.fn(() => Promise.resolve(action({ id: 'a3' }))),
    updateAction: vi.fn(() => Promise.resolve(action({ expectedMinutes: 45, revision: 3 }))),
    listConstraints: vi.fn(() =>
      Promise.resolve({
        items: [
          {
            id: 'k1',
            kind: 'no_customer_contact' as const,
            customerId: 'cs',
            installationId: null,
            actionId: null,
            reason: 'Service desk only',
            validUntil: null,
            inForce: true,
            createdAt: '',
            removedAt: null,
            removalReason: null,
          },
        ],
      }),
    ),
    createConstraint: vi.fn(() => Promise.reject(new Error('unused'))),
    removeConstraint: vi.fn(() => Promise.reject(new Error('unused'))),
    listCustomers: vi.fn(() =>
      Promise.resolve({ items: [{ id: 'cs', name: 'Hospital South' }], page: { total: 1, nextCursor: null } }),
    ) as unknown as ActionCatalogClient['listCustomers'],
    ...over,
  };
}

const renderPage = (roles: Role[], api = client()) => {
  render(
    <I18nProvider initialLocale="en">
      <ActionCatalog tenant={tenant(roles)} client={api} />
    </I18nProvider>,
  );
  return api;
};

describe('ActionCatalog', () => {
  it('shows a viewer the actions and the exclusions without any way to change them', async () => {
    renderPage(['viewer']);
    expect(await screen.findByText('Monitoring export')).toBeTruthy();
    expect(await screen.findByText('Hospital South')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Save' })).toBeNull();
    expect(screen.queryByText('Add action')).toBeNull();
  });

  it('saves a cost change at the shown revision and rejects a negative cost', async () => {
    const api = renderPage(['operator']);
    const item = (await screen.findByText('Monitoring export')).closest('li') as HTMLElement;
    const input = within(item).getByLabelText(/Cost/);

    fireEvent.change(input, { target: { value: '-5' } });
    expect((within(item).getByRole('button', { name: 'Save' }) as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(input, { target: { value: '45' } });
    fireEvent.click(within(item).getByRole('button', { name: 'Save' }));

    await vi.waitFor(() => expect(api.updateAction).toHaveBeenCalledWith('t1', 'a1', 2, { expectedMinutes: 45 }));
    await vi.waitFor(() => expect(api.listActions).toHaveBeenCalledTimes(2));
  });

  it('reloads when the action changed meanwhile', async () => {
    renderPage(['operator'], client({ updateAction: vi.fn(() => Promise.reject(new ApiError(409, 'stale'))) }));
    const item = (await screen.findByText('Monitoring export')).closest('li') as HTMLElement;
    fireEvent.click(within(item).getByRole('button', { name: 'Deactivate' }));

    expect((await screen.findByRole('alert')).textContent).toBe('Someone changed this action meanwhile. The list is refreshed; try again.');
  });

  it('suggests what a new action resolves from its type', async () => {
    const api = renderPage(['security-manager']);
    const form = await screen.findByRole('form', { name: 'Add action' });
    fireEvent.change(within(form).getByLabelText('Name'), { target: { value: 'Site visit report' } });
    fireEvent.change(within(form).getByLabelText('Type'), { target: { value: 'customer_report' } });
    fireEvent.change(within(form).getByLabelText('Owner'), { target: { value: 'field-team' } });
    fireEvent.change(within(form).getByLabelText('Minutes of work'), { target: { value: '90' } });
    expect((within(form).getByLabelText('Needs customer contact') as HTMLInputElement).checked).toBe(true);
    fireEvent.click(within(form).getByRole('button', { name: 'Add' }));

    await vi.waitFor(() =>
      expect(api.createAction).toHaveBeenCalledWith('t1', {
        name: 'Site visit report',
        type: 'customer_report',
        ownerRef: 'field-team',
        resolutions: ['measure_runtime', 'confirm_topology'],
        costMode: 'per_installation',
        expectedMinutes: 90,
        requiresCustomerContact: true,
      }),
    );
  });
});
