// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { SbomImport, SbomRevision } from '../api/sbom';
import { I18nProvider } from '../i18n/I18nProvider';
import { SbomPanel, type SbomClient } from './SbomPanel';

afterEach(cleanup);

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['operator'] };
const revision = (n: number, current: boolean): SbomRevision => ({
  id: `rev${n}`,
  releaseId: 'r1',
  revision: n,
  format: 'cyclonedx-json',
  specVersion: '1.7',
  documentSha256: String(n).repeat(64),
  serialNumber: null,
  bomVersion: 1,
  subjectName: 'lab-app',
  subjectVersion: '1.4.0',
  generatedAt: null,
  componentCount: 1,
  importedAt: '2026-12-01T12:00:00Z',
  current,
});
const imported = (over: Partial<SbomImport>): SbomImport => ({
  id: 'i1',
  releaseId: 'r1',
  format: 'cyclonedx-json',
  status: 'accepted',
  documentSha256: 'a'.repeat(64),
  size: 100,
  createdAt: '2026-12-01T12:00:00Z',
  completedAt: null,
  jobId: 'j1',
  jobState: 'succeeded',
  jobError: null,
  revisionId: 'rev2',
  revision: 2,
  errors: [],
  ...over,
});

const client = (over: Partial<SbomClient> = {}): SbomClient => ({
  listSbomRevisions: vi.fn().mockResolvedValue([revision(2, true), revision(1, false)]),
  listSbomImports: vi.fn().mockResolvedValue([
    imported({}),
    imported({
      id: 'i2',
      status: 'rejected',
      revision: null,
      revisionId: null,
      errors: [{ path: 'components[0].type', message: 'Value is not one of the allowed values.' }],
    }),
  ]),
  listSbomComponents: vi.fn().mockResolvedValue({
    items: [
      {
        ordinal: 1,
        bomRef: null,
        type: 'library',
        group: null,
        name: 'Newtonsoft.Json',
        version: '12.0.3',
        purl: 'pkg:nuget/Newtonsoft.Json@12.0.3',
      },
    ],
    page: { total: 1, nextCursor: null },
  }),
  importSbom: vi.fn().mockResolvedValue({}),
  downloadSbom: vi.fn().mockResolvedValue(undefined),
  ...over,
});

const renderPanel = (api: SbomClient, canImport = true) =>
  render(
    <I18nProvider initialLocale="en">
      <SbomPanel tenant={tenant} releaseId="r1" canImport={canImport} client={api} />
    </I18nProvider>,
  );

describe('SbomPanel', () => {
  it('shows the current revision, its components and why an upload was rejected', async () => {
    const api = client();
    renderPanel(api);

    expect(await screen.findByText('pkg:nuget/Newtonsoft.Json@12.0.3')).toBeTruthy();
    expect(screen.getByText('CycloneDX 1.7 JSON')).toBeTruthy();
    expect(screen.getByText('Rejected')).toBeTruthy();
    expect(screen.getByText('components[0].type')).toBeTruthy();
    expect(api.listSbomComponents).toHaveBeenCalledWith('t1', 'rev2', '', null, expect.anything());

    fireEvent.click(screen.getByRole('button', { name: 'Download original' }));
    expect(api.downloadSbom).toHaveBeenCalledWith('t1', expect.objectContaining({ id: 'rev2' }));
  });

  it('sends the chosen file as it is and reports a refusal with its fields', async () => {
    const importSbom = vi.fn().mockRejectedValue(new ApiError(400, undefined, { specVersion: ['Supported versions: 1.6, 1.7. Got: 1.4.'] }));
    renderPanel(client({ importSbom }));
    const file = new File(['{"bomFormat":"CycloneDX","specVersion":"1.4"}'], 'bom.json', { type: 'application/json' });

    fireEvent.change(await screen.findByLabelText('SBOM file'), { target: { files: [file] } });
    fireEvent.click(screen.getByRole('button', { name: 'Import SBOM' }));

    expect(await screen.findByText('specVersion')).toBeTruthy();
    expect(screen.getByText('The file is not a valid document in the chosen format:')).toBeTruthy();
    expect(importSbom).toHaveBeenCalledWith('t1', 'r1', file, 'cyclonedx-json');
  });

  it('guesses the format from the file name and lets the person change it before sending', async () => {
    const importSbom = vi.fn().mockResolvedValue({});
    renderPanel(client({ importSbom }));
    const file = new File(['SPDXVersion: SPDX-2.3'], 'app.spdx', { type: '' });

    fireEvent.change(await screen.findByLabelText('SBOM file'), { target: { files: [file] } });
    const format = screen.getByLabelText<HTMLSelectElement>('Format (CycloneDX 1.6/1.7, SPDX 2.2/2.3)');
    expect(format.value).toBe('spdx-tag-value');
    fireEvent.change(format, { target: { value: 'spdx-json' } });
    fireEvent.click(screen.getByRole('button', { name: 'Import SBOM' }));

    expect(await screen.findByText('Received. Validation runs in the background; the result appears below.')).toBeTruthy();
    expect(importSbom).toHaveBeenCalledWith('t1', 'r1', file, 'spdx-json');
  });

  it('names the format of an SPDX revision', async () => {
    renderPanel(client({ listSbomRevisions: vi.fn().mockResolvedValue([{ ...revision(1, true), format: 'spdx-tag-value', specVersion: '2.3' }]) }));

    expect(await screen.findByText('SPDX 2.3 tag-value')).toBeTruthy();
  });

  it('offers no upload to viewers and says when there is no SBOM yet', async () => {
    renderPanel(client({ listSbomRevisions: vi.fn().mockResolvedValue([]), listSbomImports: vi.fn().mockResolvedValue([]) }), false);

    expect(await screen.findByText('No SBOM imported for this release yet.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Import SBOM' })).toBeNull();
  });
});
