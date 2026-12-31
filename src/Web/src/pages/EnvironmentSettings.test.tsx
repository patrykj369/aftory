// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { EnvironmentDictionary } from '../api/environment';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { EnvironmentSettings, type EnvironmentSettingsClient } from './EnvironmentSettings';

afterEach(cleanup);

const tenant = (role: Membership['roles'][number], products?: Membership['products']): Membership => ({
  tenantId: 't1',
  slug: 'acme',
  name: 'Acme',
  roles: [role],
  products,
});
const dictionary: EnvironmentDictionary = {
  revision: 3,
  sourceDays: 30,
  declaredDays: 365,
  updatedAt: null,
  components: [{ id: 'k1', key: 'postgresql', name: 'PostgreSQL', kind: 'database', comparison: 'dotted' }],
};
const show = (role: Membership['roles'][number], client: Partial<EnvironmentSettingsClient> = {}, products?: Membership['products']) => {
  const full: EnvironmentSettingsClient = {
    getEnvironmentComponents: vi.fn(() => Promise.resolve(dictionary)),
    replaceEnvironmentComponents: vi.fn(() => Promise.resolve({ ...dictionary, revision: 4 })),
    ...client,
  };
  render(
    <I18nProvider>
      <EnvironmentSettings tenant={tenant(role, products)} client={full} />
    </I18nProvider>,
  );
  return full;
};

describe('EnvironmentSettings', () => {
  it('adds a component to the whole dictionary with the revision it was read with', async () => {
    const client = show('security-manager');
    fireEvent.click(await screen.findByText('Add a component', { selector: 'summary' }));
    fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'SQL Server' } });
    fireEvent.click(screen.getByRole('button', { name: 'Add a component' }));
    await waitFor(() =>
      expect(client.replaceEnvironmentComponents).toHaveBeenCalledWith('t1', 3, {
        components: [
          { key: 'postgresql', name: 'PostgreSQL', kind: 'database', comparison: 'dotted' },
          { key: 'sql-server', name: 'SQL Server', kind: 'database', comparison: 'dotted' },
        ],
        sourceDays: 30,
        declaredDays: 365,
      }),
    );
    expect(await screen.findByText('Saved.')).toBeTruthy();
  });

  it('removes a component only after a question', async () => {
    const client = show('administrator');
    fireEvent.click(await screen.findByRole('button', { name: 'Remove PostgreSQL' }));
    expect(client.replaceEnvironmentComponents).not.toHaveBeenCalled();
    fireEvent.click(within(screen.getByRole('group', { name: 'Remove PostgreSQL?' })).getByRole('button', { name: 'Remove' }));
    await waitFor(() => expect(client.replaceEnvironmentComponents).toHaveBeenCalledWith('t1', 3, expect.objectContaining({ components: [] })));
  });

  it('says that somebody else changed it and reads it again', async () => {
    const client = show('administrator', { replaceEnvironmentComponents: vi.fn(() => Promise.reject(new ApiError(412))) });
    fireEvent.change(await screen.findByLabelText('From a source, days'), { target: { value: '14' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText(/Someone changed this in the meantime/)).toBeTruthy();
    await waitFor(() => expect(client.getEnvironmentComponents).toHaveBeenCalledTimes(2));
  });

  it.each([['operator', undefined] as const, ['viewer', undefined] as const, ['security-manager', [{ id: 'p1', name: 'Lab App' }]] as const])(
    'only shows it to %s with products %o',
    async (role, products) => {
      show(role, {}, products as Membership['products']);
      expect(await screen.findByText('PostgreSQL')).toBeTruthy();
      expect(screen.queryByRole('button')).toBeNull();
      expect(screen.getByText('An Administrator or a Security Manager changes this.')).toBeTruthy();
    },
  );
});
