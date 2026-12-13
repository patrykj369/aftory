// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { VexImport, VexPreview } from '../api/vex';
import { I18nProvider } from '../i18n/I18nProvider';
import { VexPanel, type VexClient } from './VexPanel';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const preview: VexPreview = {
  format: 'openvex',
  documentId: 'urn:example:1',
  author: 'Supplier',
  issuedAt: '2026-12-10T08:00:00Z',
  statements: 3,
  items: [
    { index: 0, vulnerabilityId: 'CVE-2099-1001', status: 'not_affected', outcome: 'not_affected', result: 'draft_created', revision: null, problem: null },
    { index: 1, vulnerabilityId: 'CVE-2099-1002', status: 'affected', outcome: 'affected', result: 'open_draft', revision: 1, problem: null },
    { index: 2, vulnerabilityId: 'CVE-2099-1003', status: 'maybe', outcome: null, result: 'invalid', revision: null, problem: 'Unknown status "maybe".' },
  ],
};

const imported: VexImport = {
  ...preview,
  id: 'i1',
  releaseId: 'r1',
  fileName: 'supplier.openvex.json',
  documentSha256: 'ab'.repeat(32),
  size: 100,
  draftsCreated: 1,
  importedAt: '2026-12-13T10:00:00Z',
  importedBy: null,
};

const client = (over: Partial<VexClient> = {}): VexClient => ({
  previewVex: vi.fn().mockResolvedValue(preview),
  importVex: vi.fn().mockResolvedValue(imported),
  listVexImports: vi.fn().mockResolvedValue([]),
  downloadVex: vi.fn().mockResolvedValue(undefined),
  downloadVexImport: vi.fn().mockResolvedValue(undefined),
  ...over,
});

const show = (roles: Role[], c: VexClient, onImported = vi.fn()) => {
  render(
    <I18nProvider initialLocale="en">
      <VexPanel tenant={tenant(roles)} releaseId="r1" canImport={!roles.includes('viewer')} onImported={onImported} client={c} />
    </I18nProvider>,
  );
  return onImported;
};

describe('VexPanel', () => {
  it('lets every role download approved decisions, but only writers import', async () => {
    const c = client();
    show(['viewer'], c);
    expect(await screen.findByText('No VEX document imported for this release.')).toBeTruthy();
    expect(screen.queryByLabelText('Import a VEX document (OpenVEX or CycloneDX)')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'CycloneDX VEX' }));
    expect(c.downloadVex).toHaveBeenCalledWith('t1', 'r1', 'cyclonedx');
  });

  it('previews what an import writes, then imports drafts on confirmation', async () => {
    const c = client();
    const onImported = show(['operator'], c);
    const file = new File(['{}'], 'supplier.openvex.json', { type: 'application/json' });
    fireEvent.change(screen.getByLabelText('Import a VEX document (OpenVEX or CycloneDX)'), { target: { files: [file] } });

    expect(await screen.findByText(/3 statements; importing writes 1 drafts for approval/)).toBeTruthy();
    expect(screen.getByText('Draft for approval')).toBeTruthy();
    expect(screen.getByText('Skipped: a draft is open')).toBeTruthy();
    expect(screen.getByText('Unknown status "maybe".')).toBeTruthy();
    expect(c.importVex).not.toHaveBeenCalled();

    fireEvent.click(screen.getByRole('button', { name: 'Import 1 drafts' }));
    expect(await screen.findByText(/Imported: 1 drafts are waiting for a Security Manager/)).toBeTruthy();
    expect(c.importVex).toHaveBeenCalledWith('t1', 'r1', file);
    expect(onImported).toHaveBeenCalled();
    await vi.waitFor(() => expect(c.listVexImports).toHaveBeenCalledTimes(2));
  });

  it('says why a document was refused', async () => {
    const c = client({ previewVex: vi.fn().mockRejectedValue(new ApiError(400, 'bad', { $: ['Not JSON. Upload an OpenVEX or CycloneDX VEX document.'] })) });
    show(['operator'], c);
    fireEvent.change(screen.getByLabelText('Import a VEX document (OpenVEX or CycloneDX)'), { target: { files: [new File(['x'], 'x.json')] } });
    expect(await screen.findByText('The document was refused. Nothing changed.')).toBeTruthy();
    expect(screen.getByText('Not JSON. Upload an OpenVEX or CycloneDX VEX document.')).toBeTruthy();
  });
});
