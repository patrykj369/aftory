// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Membership } from '../api/identity';
import type { InstallationImport as Import } from '../api/installedBase';
import { I18nProvider } from '../i18n/I18nProvider';
import { InstallationImport } from './InstallationImport';

afterEach(cleanup);

const tenant = (roles: Membership['roles']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const preview = (over: Partial<Import> = {}): Import => ({
  id: 'imp1',
  status: 'previewed',
  files: { customers: false, installations: true, nodes: false, environment: false },
  rows: { new: 2, unchanged: 0, changed: 0, rejected: 0 },
  errorCount: 0,
  errors: [],
  changes: [
    { file: 'installations', row: 2, externalId: 'inst-a', kind: 'new', fields: null, note: 'topology confirmed: 3 nodes' },
    { file: 'installations', row: 3, externalId: 'inst-b', kind: 'new', fields: null, note: null },
  ],
  createdAt: '2026-12-01T10:00:00Z',
  expiresAt: '2026-12-02T10:00:00Z',
  completedAt: null,
  jobId: null,
  sourceId: null,
  ...over,
});

function client(first: Import) {
  return {
    previewImport: vi.fn().mockResolvedValue(first),
    getImport: vi.fn().mockResolvedValue({ ...first, status: 'committed', completedAt: '2026-12-01T10:01:00Z' }),
    listImports: vi.fn().mockResolvedValue({ items: [] }),
    commitImport: vi.fn().mockResolvedValue({ import: { ...first, status: 'committing', jobId: 'j1' } }),
    downloadTemplate: vi.fn().mockResolvedValue(undefined),
  };
}

function setup(api: ReturnType<typeof client>, roles: Membership['roles'] = ['operator']) {
  render(
    <I18nProvider initialLocale="en">
      <InstallationImport tenant={tenant(roles)} client={api} pollMs={5} />
    </I18nProvider>,
  );
}

async function upload() {
  const input = screen.getByLabelText('Installations');
  fireEvent.change(input, { target: { files: [new File(['x'], 'installations.csv', { type: 'text/csv' })] } });
  fireEvent.click(screen.getByRole('button', { name: 'Check files' }));
  await screen.findByRole('heading', { name: 'Preview' });
}

describe('InstallationImport', () => {
  it('lists every row error and blocks the import until the files are correct', async () => {
    const api = client(
      preview({
        rows: { new: 1, unchanged: 0, changed: 0, rejected: 2 },
        errorCount: 2,
        errors: [
          { file: 'installations', row: 4, column: 'product_id', code: 'unknown_reference', message: 'x' },
          { file: 'installations', row: 1, column: '*', code: 'something_new', message: 'Server says so.' },
        ],
        changes: [],
      }),
    );
    setup(api);
    await upload();

    expect(api.previewImport).toHaveBeenCalledWith('t1', { installations: expect.any(File) });
    const table = screen.getByRole('table');
    expect(within(table).getByText('Not found in the uploaded files or in Aftory.')).toBeTruthy();
    expect(within(table).getByText('Server says so.')).toBeTruthy();
    expect(screen.getByText(/Nothing can be imported until every row is correct/)).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Import changes' }) as HTMLButtonElement).disabled).toBe(true);
  });

  it('commits a clean preview and follows the job to the report', async () => {
    const api = client(preview());
    setup(api);
    await upload();
    expect(screen.getByText('inst-a')).toBeTruthy();
    expect(screen.getByText(/server list confirmed \(3\)/)).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Import changes' }));
    await screen.findByRole('heading', { name: 'Import report' });
    expect(api.commitImport).toHaveBeenCalledWith('t1', 'imp1');
    await waitFor(() => expect(api.getImport).toHaveBeenCalledWith('t1', 'imp1'));
    expect(screen.getByText('Imported changes')).toBeTruthy();
  });

  it('shows the upload only to writers', async () => {
    const api = client(preview());
    setup(api, ['viewer']);
    await screen.findByText('No imports yet.');
    expect(screen.queryByRole('button', { name: 'Check files' })).toBeNull();
  });

  it('downloads an Excel or a CSV template per file', () => {
    const api = client(preview());
    setup(api);
    fireEvent.click(screen.getByRole('button', { name: /Download Excel template\s*Servers/ }));
    expect(api.downloadTemplate).toHaveBeenLastCalledWith('t1', 'nodes', 'xlsx', 'en');
    fireEvent.click(screen.getByRole('button', { name: /^CSV\s*Servers/ }));
    expect(api.downloadTemplate).toHaveBeenLastCalledWith('t1', 'nodes', 'csv', 'en');
  });
});
