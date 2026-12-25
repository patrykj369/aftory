// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Finding, FindingImport, FindingPage } from '../api/findings';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { FindingsPanel, type FindingsClient } from './FindingsPanel';

afterEach(cleanup);

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['operator'] };

const finding = (over: Partial<Finding>): Finding => ({
  id: 'f1',
  vulnerabilityId: 'GHSA-5crp-9r3c-p9vr',
  aliases: [],
  severity: 'high',
  scanner: 'dotnet list package --vulnerable',
  component: { name: 'Newtonsoft.Json', version: '12.0.3', purl: 'pkg:nuget/Newtonsoft.Json@12.0.3' },
  advisoryUrl: 'https://github.com/advisories/GHSA-5crp-9r3c-p9vr',
  sourceFindingId: null,
  firstSeenAt: '2026-12-01T10:04:00Z',
  lastSeenAt: '2026-12-01T10:04:00Z',
  notReportedSince: null,
  observations: 1,
  inCurrentSbom: true,
  ...over,
});

const page = (items: Finding[]): FindingPage => ({
  items,
  summary: { total: 2, critical: 0, high: 1, medium: 0, low: 0, unknown: 0, none: 0, notReported: 1 },
  page: { total: items.length, nextCursor: null },
});

const imported = (over: Partial<FindingImport>): FindingImport => ({
  id: 'i1',
  releaseId: 'r1',
  sourceImportId: 'sca-1',
  format: 'aftory',
  status: 'accepted',
  documentSha256: 'a'.repeat(64),
  size: 100,
  scanner: { name: 'dotnet list package --vulnerable', version: null, database: null },
  scannedAt: '2026-12-01T10:04:00Z',
  sbomRevisionId: null,
  counts: { reported: 1, new: 1, seenAgain: 0, noLongerReported: 0 },
  errors: [],
  createdAt: '2026-12-01T10:05:00Z',
  completedAt: '2026-12-01T10:05:01Z',
  jobId: 'j1',
  jobState: 'succeeded',
  jobError: null,
  ...over,
});

const client = (over: Partial<FindingsClient> = {}): FindingsClient => ({
  listFindings: vi
    .fn()
    .mockResolvedValue(
      page([finding({}), finding({ id: 'f2', vulnerabilityId: 'CVE-2025-0001', severity: 'critical', notReportedSince: '2026-12-01T11:00:00Z' })]),
    ),
  listFindingImports: vi
    .fn()
    .mockResolvedValue([
      imported({}),
      imported({
        id: 'i2',
        sourceImportId: 'sca-bad',
        status: 'rejected',
        counts: null,
        errors: [{ path: 'findings.0.status', message: 'Property is not allowed by the schema.' }],
      }),
    ]),
  importFindings: vi.fn().mockResolvedValue(imported({ status: 'queued' })),
  downloadFindingImport: vi.fn().mockResolvedValue(undefined),
  ...over,
});

function setup(api: FindingsClient, canImport = true) {
  render(
    <I18nProvider initialLocale="en">
      <FindingsPanel tenant={tenant} releaseId="r1" canImport={canImport} client={api} pollMs={5} />
    </I18nProvider>,
  );
}

describe('FindingsPanel', () => {
  it('shows findings as reports, never as an assessment, and flags those a newer scan dropped', async () => {
    setup(client());

    const table = await screen.findByRole('table');
    expect(within(table).getByRole('link', { name: 'GHSA-5crp-9r3c-p9vr' }).getAttribute('href')).toBe('https://github.com/advisories/GHSA-5crp-9r3c-p9vr');
    expect(within(table).getByText(/review, not fixed/)).toBeTruthy();
    expect(screen.queryByText(/^not affected$/i)).toBeNull();
    expect(screen.getByText(/Whether it is affected is decided by an assessment/)).toBeTruthy();
    expect(await screen.findByText(/Property is not allowed by the schema/)).toBeTruthy();
  });

  it('filters by severity from the tiles and clears again', async () => {
    const api = client();
    setup(api);

    fireEvent.click(await screen.findByRole('button', { name: /High\s*1/ }));
    await waitFor(() =>
      expect(api.listFindings).toHaveBeenLastCalledWith('t1', 'r1', { severity: 'high', state: 'reported', q: undefined }, null, expect.anything()),
    );
    fireEvent.click(screen.getByRole('button', { name: 'Clear filters' }));
    await waitFor(() => expect(api.listFindings).toHaveBeenLastCalledWith('t1', 'r1', {}, null, expect.anything()));
  });

  it('says plainly that an empty list is not proof of safety', async () => {
    setup(
      client({
        listFindings: vi.fn().mockResolvedValue({ ...page([]), summary: { ...page([]).summary, total: 0, high: 0, notReported: 0 } }),
        listFindingImports: vi.fn().mockResolvedValue([]),
      }),
      false,
    );

    expect(await screen.findByText(/not proof it is unaffected/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Import a scanner report' })).toBeNull();
  });

  it('tells the page when a report was accepted, so that the assessments next to it reload', async () => {
    const onImported = vi.fn();
    const listFindingImports = vi.fn().mockResolvedValueOnce([]).mockResolvedValueOnce([imported({ status: 'queued' })]).mockResolvedValue([imported({})]);
    render(
      <I18nProvider initialLocale="en">
        <FindingsPanel tenant={tenant} releaseId="r1" canImport client={client({ listFindingImports })} pollMs={5} onImported={onImported} />
      </I18nProvider>,
    );
    const input = await screen.findByLabelText('Report file (JSON or SARIF)');
    expect(onImported).not.toHaveBeenCalled();
    fireEvent.change(input, { target: { files: [new File(['{}'], 'report.json', { type: 'application/json' })] } });
    fireEvent.click(screen.getByRole('button', { name: 'Import a scanner report' }));
    await waitFor(() => expect(onImported).toHaveBeenCalledOnce());
  });

  it('explains a reused import id', async () => {
    const api = client({ importFindings: vi.fn().mockRejectedValue(new ApiError(409, 'conflict')) });
    setup(api);

    const input = await screen.findByLabelText('Report file (JSON or SARIF)');
    fireEvent.change(input, { target: { files: [new File(['{}'], 'report.json', { type: 'application/json' })] } });
    fireEvent.click(screen.getByRole('button', { name: 'Import a scanner report' }));

    expect(await screen.findByText(/already used for a different report/)).toBeTruthy();
  });

  it('sends a scanner report in the chosen format and shows what SARIF skipped', async () => {
    const api = client({
      listFindingImports: vi
        .fn()
        .mockResolvedValue([
          imported({
            sourceImportId: 'sarif-0123456789abcdef',
            format: 'sarif',
            scanner: { name: 'Trivy', version: '0.77.0', database: null },
            counts: { reported: 1, new: 1, seenAgain: 0, noLongerReported: 0, ignored: 2 },
          }),
        ]),
    });
    setup(api);

    expect(await screen.findByText(/2 SARIF results skipped/)).toBeTruthy();
    fireEvent.change(screen.getByLabelText('Format'), { target: { value: 'trivy' } });
    const file = new File(['{}'], 'trivy.json', { type: 'application/json' });
    fireEvent.change(screen.getByLabelText('Report file (JSON or SARIF)'), { target: { files: [file] } });
    fireEvent.click(screen.getByRole('button', { name: 'Import a scanner report' }));

    await waitFor(() => expect(api.importFindings).toHaveBeenCalledWith('t1', 'r1', file, 'trivy'));
  });
});
