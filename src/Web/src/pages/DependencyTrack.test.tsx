// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { DtConnection, DtMapping, DtProject, DtSync } from '../api/dependencyTrack';
import type { Membership, Role } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { DependencyTrackPanel, type DependencyTrackClient } from './DependencyTrack';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });

const connection: DtConnection = {
  id: 'c1',
  baseUrl: 'http://dtrack.lab.test:8080',
  apiKeyHint: 'a1b2',
  enabled: true,
  syncIntervalMinutes: 60,
  serverVersion: '4.14.1',
  lastCheckedAt: '2026-12-03T10:00:00Z',
  lastCheckError: null,
  updatedAt: '2026-12-03T10:00:00Z',
};

const sync = (over: Partial<DtSync> = {}): DtSync => ({
  id: 's1',
  startedAt: '2026-12-03T11:00:00Z',
  finishedAt: '2026-12-03T11:00:01Z',
  outcome: 'imported',
  error: null,
  detail: null,
  findings: 1,
  suppressed: 0,
  skipped: 0,
  findingImportId: 'i1',
  serverVersion: '4.14.1',
  analysedAt: '2026-12-03T10:59:00Z',
  ...over,
});

const mapping = (over: Partial<DtMapping> = {}): DtMapping => ({
  id: 'm1',
  projectUuid: 'p101',
  projectName: 'lab-app',
  projectVersion: 'lab-app-b101',
  releaseId: 'r101',
  releaseExternalId: 'lab-app-b101',
  releaseVersionLabel: '1.4.0',
  productId: 'prod1',
  productName: 'Lab App',
  status: 'approved',
  proposedAt: '2026-12-03T10:00:00Z',
  proposedBy: 'u1',
  approvedAt: '2026-12-03T10:01:00Z',
  approvedBy: 'u2',
  retiredAt: null,
  retireReason: null,
  lastSyncAt: '2026-12-03T11:00:01Z',
  lastSuccessAt: '2026-12-03T11:00:01Z',
  lastError: null,
  lastSync: sync(),
  ...over,
});

const project = (over: Partial<DtProject> = {}): DtProject => ({
  uuid: 'p102',
  name: 'lab-app',
  version: 'lab-app-b102',
  lastBomImport: '2026-12-03T09:00:00Z',
  lastVulnerabilityAnalysis: '2026-12-03T09:00:01Z',
  mappingId: null,
  mappingStatus: null,
  releaseId: null,
  ...over,
});

const client = (over: Partial<DependencyTrackClient> = {}): DependencyTrackClient => ({
  getDependencyTrack: vi.fn(() => Promise.resolve({ connection, allowedBaseUrls: [connection.baseUrl] })),
  connectDependencyTrack: vi.fn(() => Promise.resolve(connection)),
  updateDependencyTrack: vi.fn(() => Promise.resolve({ ...connection, enabled: false })),
  listDtProjects: vi.fn(() =>
    Promise.resolve({ items: [project({ uuid: 'p101', version: 'lab-app-b101', mappingId: 'm1', mappingStatus: 'approved' }), project()], total: 2, page: 1 }),
  ),
  listDtMappings: vi.fn(() => Promise.resolve([mapping()])),
  proposeDtMapping: vi.fn(() => Promise.resolve(mapping({ id: 'm2', status: 'proposed' }))),
  approveDtMapping: vi.fn(() => Promise.resolve(mapping())),
  retireDtMapping: vi.fn(() => Promise.resolve(mapping({ status: 'retired' }))),
  syncDtMapping: vi.fn(() => Promise.resolve({ jobId: 'j1' })),
  listDtSyncs: vi.fn(() => Promise.resolve([sync()])),
  getIntegrationStatus: vi.fn(() => Promise.reject(new ApiError(403))),
  listProducts: vi.fn(() =>
    Promise.resolve({
      items: [
        { id: 'prod1', externalId: 'lab-app', name: 'Lab App', archived: false, createdAt: '', archivedAt: null, releaseCount: 2, latestReleaseAt: null },
      ],
      page: { total: 1, nextCursor: null },
    }),
  ),
  listReleases: vi.fn(() =>
    Promise.resolve({
      items: [
        {
          id: 'r102',
          productId: 'prod1',
          releaseExternalId: 'lab-app-b102',
          versionLabel: '1.4.1',
          manifestDigest: '',
          registeredAt: '',
          publishedAt: null,
          identity: null,
          artifactCount: 1,
          artifacts: null,
        },
      ],
      page: { total: 1, nextCursor: null },
    }),
  ),
  ...over,
});

const renderPanel = (roles: Role[], api: DependencyTrackClient, locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <DependencyTrackPanel tenant={tenant(roles)} client={api} />
    </I18nProvider>,
  );

describe('DependencyTrackPanel', () => {
  it('connects only to an allowed server and never echoes the key', async () => {
    const api = client({
      getDependencyTrack: vi.fn(() => Promise.resolve({ connection: null, allowedBaseUrls: ['http://dtrack.lab.test:8080'] })),
    });
    renderPanel(['administrator'], api);
    const server = await screen.findByRole('combobox', { name: 'Server' });
    expect(Array.from((server as HTMLSelectElement).options).map((o) => o.value)).toEqual(['http://dtrack.lab.test:8080']);
    const key = screen.getByLabelText('Team API key');
    expect(key.getAttribute('type')).toBe('password');
    fireEvent.change(key, { target: { value: 'test-key-0000' } });
    fireEvent.click(screen.getByRole('button', { name: 'Check and connect' }));
    await waitFor(() =>
      expect(api.connectDependencyTrack).toHaveBeenCalledWith('t1', {
        baseUrl: 'http://dtrack.lab.test:8080',
        apiKey: 'test-key-0000',
        syncIntervalMinutes: 60,
      }),
    );
  });

  it('explains a refused key with the server cause', async () => {
    const api = client({
      getDependencyTrack: vi.fn(() => Promise.resolve({ connection: null, allowedBaseUrls: ['http://dtrack.lab.test:8080'] })),
      connectDependencyTrack: vi.fn(() => Promise.reject(new ApiError(502, 'The API key was not accepted.', undefined, 'unauthorized'))),
    });
    renderPanel(['administrator'], api);
    fireEvent.change(await screen.findByLabelText('Team API key'), { target: { value: 'test-key-1111' } });
    fireEvent.click(screen.getByRole('button', { name: 'Check and connect' }));
    expect((await screen.findByRole('alert')).textContent).toBe('The server did not accept the API key.');
  });

  it('tells administrators when no server is allowed and others that nothing is connected', async () => {
    const none = () => client({ getDependencyTrack: vi.fn(() => Promise.resolve({ connection: null, allowedBaseUrls: [] })) });
    renderPanel(['administrator'], none());
    expect(await screen.findByText(/AFTORY_DEPENDENCY_TRACK_URL_1/)).toBeTruthy();
    cleanup();
    renderPanel(['security-manager'], none());
    expect(await screen.findByText('Not connected. An administrator connects the server.')).toBeTruthy();
  });

  it('shows the connection, mappings with their last run, and the history', async () => {
    const api = client();
    renderPanel(['security-manager'], api);
    expect(await screen.findByText('http://dtrack.lab.test:8080')).toBeTruthy();
    expect(screen.getByText('…a1b2')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Pause synchronisation' })).toBeNull();
    expect(await screen.findByText('Imported')).toBeTruthy();
    expect(screen.getByText(/1 findings/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Synchronise now' }));
    expect(await screen.findByText('Synchronisation queued.')).toBeTruthy();
    expect(api.syncDtMapping).toHaveBeenCalledWith('t1', 'm1');
    fireEvent.click(screen.getByRole('button', { name: 'History' }));
    expect(await screen.findByText(/1 findings, 0 suppressed in Dependency-Track, 0 left out/)).toBeTruthy();
  });

  it('keeps showing the last good run when a synchronisation fails', async () => {
    const api = client({
      listDtMappings: vi.fn(() =>
        Promise.resolve([mapping({ lastError: 'server_error', lastSync: sync({ outcome: 'failed', error: 'server_error', findings: 0 }) })]),
      ),
    });
    renderPanel(['operator'], api);
    expect(await screen.findByText('Failed')).toBeTruthy();
    expect(screen.getByText('The server reported an error.')).toBeTruthy();
    expect(screen.getByText(/Showing findings from the last good synchronisation/)).toBeTruthy();
  });

  it('says when a failing synchronisation is tried again', async () => {
    const health = (state: 'retrying' | 'needs_action', n: number) => ({
      evaluatedAt: '',
      windowHours: 24,
      sources: [],
      dependencyTrack: {
        enabled: true,
        baseUrl: connection.baseUrl,
        syncIntervalMinutes: 60,
        mappings: [
          {
            mappingId: 'm1',
            releaseId: 'r101',
            projectName: 'lab-app',
            state,
            lastSyncAt: '2026-12-03T11:00:01Z',
            lastSuccessAt: '2026-12-03T10:00:01Z',
            lastError: 'server_error',
            consecutiveFailures: n,
            nextAttemptAt: '2026-12-03T11:10:01Z',
          },
        ],
      },
    });
    const failing = vi.fn(() =>
      Promise.resolve([mapping({ lastError: 'server_error', lastSync: sync({ outcome: 'failed', error: 'server_error', findings: 0 }) })]),
    );
    renderPanel(['administrator'], client({ listDtMappings: failing, getIntegrationStatus: vi.fn(() => Promise.resolve(health('retrying', 2))) }));
    expect(await screen.findByText('Retrying by itself')).toBeTruthy();
    expect(screen.getByText(/Failed 2 times in a row; next attempt/)).toBeTruthy();
    cleanup();

    renderPanel(['administrator'], client({ listDtMappings: failing, getIntegrationStatus: vi.fn(() => Promise.resolve(health('needs_action', 3))) }));
    expect(await screen.findByText('Needs action')).toBeTruthy();
    expect(screen.getByText(/does not go away by itself/)).toBeTruthy();
  });

  it('lets only deciders approve or retire, and retiring needs a reason', async () => {
    const proposed = () => client({ listDtMappings: vi.fn(() => Promise.resolve([mapping({ status: 'proposed', lastSync: null, lastSyncAt: null })])) });
    renderPanel(['operator'], proposed());
    expect(await screen.findByText('A security manager approves')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Approve' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Retire' })).toBeNull();
    cleanup();

    const api = proposed();
    renderPanel(['security-manager'], api);
    fireEvent.click(await screen.findByRole('button', { name: 'Approve' }));
    expect(await screen.findByText('Approved. The first synchronisation is queued.')).toBeTruthy();
    expect(api.approveDtMapping).toHaveBeenCalledWith('t1', 'm1');

    fireEvent.click(screen.getByRole('button', { name: 'Retire' }));
    const confirm = screen.getByRole('button', { name: 'Retire mapping' });
    expect((confirm as HTMLButtonElement).disabled).toBe(true);
    fireEvent.change(screen.getByLabelText('Why the mapping ends'), { target: { value: 'Build replaced' } });
    fireEvent.click(confirm);
    await waitFor(() => expect(api.retireDtMapping).toHaveBeenCalledWith('t1', 'm1', 'Build replaced'));
  });

  it('proposes a mapping for an unmapped project to a chosen release', async () => {
    const api = client();
    renderPanel(['operator'], api);
    const projectSelect = await screen.findByRole('combobox', { name: 'Project' });
    // Only the unmapped project is offered.
    expect(Array.from((projectSelect as HTMLSelectElement).options).map((o) => o.value)).toEqual(['', 'p102']);
    fireEvent.change(projectSelect, { target: { value: 'p102' } });
    await screen.findByRole('option', { name: 'Lab App' });
    fireEvent.change(screen.getByRole('combobox', { name: 'Product' }), { target: { value: 'prod1' } });
    await screen.findByRole('option', { name: 'lab-app-b102 · 1.4.1' });
    fireEvent.change(screen.getByRole('combobox', { name: 'Release' }), { target: { value: 'r102' } });
    fireEvent.click(screen.getByRole('button', { name: 'Propose mapping' }));
    expect(await screen.findByText('Mapping proposed. It waits for approval.')).toBeTruthy();
    expect(api.proposeDtMapping).toHaveBeenCalledWith('t1', 'p102', 'r102');
  });

  it('shows why the project list is missing instead of an empty list', async () => {
    renderPanel(['security-manager'], client({ listDtProjects: vi.fn(() => Promise.reject(new ApiError(502, 'HTTP 503.', undefined, 'server_error'))) }), 'pl');
    expect(await screen.findByText(/Nie udało się odczytać listy projektów. Serwer zgłosił błąd./)).toBeTruthy();
  });
});
