// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import { trialSources } from '../api/connect';
import type { Membership } from '../api/identity';
import type { Customer, Installation, InstalledNode } from '../api/installedBase';
import type { Product, Release } from '../api/products';
import type { SbomImport } from '../api/sbom';
import type { EvidencePolicy, Observation, Source, SourceCredential, SourceDetail } from '../api/sources';
import { I18nProvider } from '../i18n/I18nProvider';
import { ConnectProduct, type ConnectClient } from './ConnectProduct';

afterEach(cleanup);

const page = <T,>(items: T[]) => ({ items, page: { total: items.length, nextCursor: null } });
const product = { id: 'p1', externalId: 'shop', name: 'Shop', archived: false } as Product;
const names = trialSources(product);
const installation = { id: 'i1', externalId: 'own-test-shop', status: 'active' } as Installation;
const release = { id: 'r1', releaseExternalId: '1.0.0-aabbccdd', registeredAt: '2026-12-28T10:05:00Z' } as Release;
const node = 'collector-sdk-node-v1';
const observation = (over: Partial<Observation> = {}) =>
  ({
    id: 'o1',
    method: node,
    validation: 'accepted',
    validationReasons: [],
    recognition: { status: 'recognised', releaseId: 'r1', releaseExternalId: release.releaseExternalId },
    ...over,
  }) as Observation;

/** A small Aftory: it keeps what the screen made, so a second press meets what the first one left. */
function server(over: Partial<ConnectClient> = {}, earlier: { sources?: Source[]; installations?: Installation[] } = {}) {
  const sources = [...(earlier.sources ?? [])];
  const installations = [...(earlier.installations ?? [])];
  const customers: Customer[] = [];
  const nodes: InstalledNode[] = [];
  const credentials: Record<string, SourceCredential[]> = {};
  const detail = (id: string) => ({ source: sources.find((s) => s.id === id), credentials: credentials[id] ?? [] }) as SourceDetail;
  const client = {
    listConnectTools: vi.fn(() =>
      Promise.resolve([{ platform: 'win-x64' as const, fileName: 'aftory-connect.exe', size: 38_217_438, sha256: 'ab'.repeat(32) }]),
    ),
    getProduct: vi.fn(() => Promise.resolve(product)),
    listReleases: vi.fn(() => Promise.resolve(page<Release>([]))),
    listSbomImports: vi.fn(() => Promise.resolve<SbomImport[]>([])),
    listCustomers: vi.fn(() => Promise.resolve(page(customers))),
    createCustomer: vi.fn((_t: string, input: { externalId: string; name: string }) => {
      const made = { id: 'c1', ...input } as Customer;
      customers.push(made);
      return Promise.resolve(made);
    }),
    listInstallations: vi.fn(() => Promise.resolve(page(installations))),
    createInstallation: vi.fn(() => {
      installations.push(installation);
      return Promise.resolve(installation);
    }),
    reinstateInstallation: vi.fn(() => Promise.resolve(installation)),
    decommissionInstallation: vi.fn(() => Promise.resolve(installation)),
    listNodes: vi.fn(() => Promise.resolve(page(nodes))),
    createNode: vi.fn((_t: string, _i: string, input: { externalId: string }) => {
      const made = { id: 'n1', externalId: input.externalId } as InstalledNode;
      nodes.push(made);
      return Promise.resolve(made);
    }),
    recordTopology: vi.fn(() => Promise.resolve({} as never)),
    listSources: vi.fn(() => Promise.resolve([...sources])),
    getSource: vi.fn((_t: string, id: string) => Promise.resolve(detail(id))),
    createSource: vi.fn((_t: string, input: { name: string }) => {
      const made = { id: `s${sources.length + 1}`, name: input.name, status: 'pending', createdAt: '2026-12-28T10:00:00Z' } as Source;
      sources.push(made);
      return Promise.resolve(detail(made.id));
    }),
    setSourceScope: vi.fn((_t: string, id: string) => Promise.resolve(detail(id))),
    activateSource: vi.fn((_t: string, id: string) => {
      const at = sources.findIndex((s) => s.id === id);
      sources[at] = { ...(sources[at] as Source), status: 'active' };
      return Promise.resolve(detail(id));
    }),
    revokeSource: vi.fn((_t: string, id: string) => Promise.resolve(detail(id))),
    issueCredential: vi.fn((_t: string, id: string) => {
      const credential = { id: `${id}-c`, state: 'active' } as SourceCredential;
      credentials[id] = [credential];
      return Promise.resolve({ credential, token: `token-${id}` });
    }),
    revokeCredential: vi.fn((_t: string, _id: string, _credential: string) => Promise.resolve({} as SourceCredential)),
    listObservations: vi.fn(() => Promise.resolve<Observation[]>([])),
    getEvidencePolicy: vi.fn(() =>
      Promise.resolve({ current: { revision: 4, runtimeMethods: ['other'], note: null } as unknown as EvidencePolicy, history: [] }),
    ),
    reviseEvidencePolicy: vi.fn(() => Promise.resolve({} as EvidencePolicy)),
    recheckObservation: vi.fn(() => Promise.resolve({ outcome: 'accepted' as const, reasons: [], copy: null })),
  } satisfies ConnectClient;
  return Object.assign(client, over) as typeof client;
}

const source = (id: string, name: string) => ({ id, name, status: 'active', createdAt: '2026-12-28T10:00:00Z' }) as Source;
const prepared = { sources: [source('s1', names.build), source('s2', names.runtime)], installations: [installation] };

const show = (client: ConnectClient, { member = {}, address = 'https://aftory.example' }: { member?: Partial<Membership>; address?: string } = {}) =>
  render(
    <I18nProvider initialLocale="en">
      <ConnectProduct
        tenant={{ tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['administrator'], ...member }}
        productId="p1"
        client={client}
        address={address}
      />
    </I18nProvider>,
  );
const press = async (name: string) => fireEvent.click(await screen.findByRole('button', { name }));
const code = async () => {
  const text = (await screen.findByLabelText('Setup code')).textContent;
  const [prefix, body = ''] = text.split('.');
  expect(prefix).toBe('aftory-setup-1');
  return JSON.parse(atob(body.replace(/-/g, '+').replace(/_/g, '/'))) as Record<string, string>;
};

describe('ConnectProduct', () => {
  it('prepares two sources that cannot do each other’s work, and one code for them', async () => {
    const client = server();
    show(client);
    await press('Prepare the code');
    expect(await code()).toEqual({
      url: 'https://aftory.example',
      product: 'shop',
      installation: 'own-test-shop',
      node: 'my-computer',
      build: 'token-s1',
      runtime: 'token-s2',
      lang: 'en',
    });
    expect(client.createSource.mock.calls.map(([, input]) => input)).toEqual([
      { name: names.build, type: 'pipeline', allowedKinds: ['pipeline'] },
      { name: names.runtime, type: 'collector', allowedKinds: ['runtime'] },
    ]);
    expect(client.setSourceScope.mock.calls).toEqual([
      ['t1', 's1', ['i1'], []],
      ['t1', 's2', ['i1'], []],
    ]);
    expect(client.issueCredential.mock.calls.map((c) => c.slice(2))).toEqual([[7], [7]]);
    // The tokens are in the pasted text only, never in the command.
    expect(screen.getByLabelText('Command to run').textContent).not.toContain('token');
  });

  it('goes on after a press that failed half way, without a second customer or installation', async () => {
    const client = server();
    client.createSource.mockRejectedValueOnce(new ApiError(500));
    show(client);
    await press('Prepare the code');
    expect(await screen.findByRole('alert')).toBeTruthy();
    await press('Prepare the code');
    await code();
    expect(client.createCustomer).toHaveBeenCalledTimes(1);
    expect(client.createInstallation).toHaveBeenCalledTimes(1);
    expect(client.createNode).toHaveBeenCalledTimes(1);
  });

  it('replaces an earlier code and takes back the tokens of it', async () => {
    const client = server({}, prepared);
    client.activateSource.mockImplementation((_t: string, id: string) =>
      Promise.resolve({
        source: source(id, id),
        credentials: [
          { id: `${id}-old`, state: 'active' },
          { id: `${id}-older`, state: 'expired' },
        ],
      } as SourceDetail),
    );
    show(client);
    await press('New code');
    await code();
    expect(client.createSource).not.toHaveBeenCalled();
    expect(client.revokeCredential.mock.calls.map((c) => c[2])).toEqual(['s1-old', 's2-old']);
  });

  it('shows the build and the measurement as they arrive', async () => {
    const client = server(
      {
        listObservations: vi.fn(() => Promise.resolve([observation()])),
        listReleases: vi.fn(() => Promise.resolve(page([release]))),
        listSbomImports: vi.fn(() => Promise.resolve([{ status: 'accepted' } as SbomImport])),
      },
      prepared,
    );
    show(client);
    expect(await screen.findByText('Connected: Aftory knows that 1.0.0-aabbccdd really runs on your computer.')).toBeTruthy();
    expect(screen.getAllByText('Done')).toHaveLength(3);
    expect(screen.getByRole('link', { name: 'Open the test installation' }).getAttribute('href')).toBe('/installations/i1');
  });

  it('does not take a release from before the trial, or a build nobody registered, for success', async () => {
    const client = server(
      {
        listReleases: vi.fn(() => Promise.resolve(page([{ ...release, registeredAt: '2026-01-01T00:00:00Z' }]))),
        listObservations: vi.fn(() => Promise.resolve([observation({ recognition: { status: 'unknown', releaseId: null } as Observation['recognition'] })])),
      },
      prepared,
    );
    show(client);
    expect(await screen.findByText(/what runs is not a registered build/)).toBeTruthy();
    expect(screen.queryByText('Done')).toBeNull();
    expect(screen.queryByText(/really runs/)).toBeNull();
  });

  it('allows the method of measurement only on a press, keeps the rest of the policy and checks again', async () => {
    const waiting = observation({ validation: 'quarantined', validationReasons: ['method_not_in_policy'], recognition: null });
    const client = server({ listObservations: vi.fn(() => Promise.resolve([waiting])) }, prepared);
    show(client);
    await screen.findByText(/concerns every product/);
    expect(client.reviseEvidencePolicy).not.toHaveBeenCalled();
    await press('Allow and check again');
    await waitFor(() => expect(client.recheckObservation).toHaveBeenCalledWith('t1', 'o1'));
    expect(client.reviseEvidencePolicy).toHaveBeenCalledWith('t1', 4, expect.objectContaining({ runtimeMethods: ['other', node] }));
  });

  it('gives no button for a measurement set aside for another reason', async () => {
    const waiting = observation({ validation: 'quarantined', validationReasons: ['observed_in_future', 'method_not_in_policy'], recognition: null });
    show(server({ listObservations: vi.fn(() => Promise.resolve([waiting])) }, prepared));
    expect(await screen.findByText(/lies beyond the tolerance/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Allow and check again' })).toBeNull();
  });

  it('ends the trial: both sources and the test installation go', async () => {
    const client = server({}, prepared);
    show(client);
    await press('End the trial');
    expect(await screen.findByText(/The trial has ended/)).toBeTruthy();
    expect(client.revokeSource.mock.calls.map((c) => c[1])).toEqual(['s1', 's2']);
    expect(client.decommissionInstallation).toHaveBeenCalledWith('t1', 'i1', expect.any(String), expect.any(String));
    expect(screen.getByRole('button', { name: 'Prepare the code' })).toBeTruthy();
  });

  it('makes no code the program would refuse: without https only this computer is allowed', async () => {
    show(server(), { address: 'http://192.168.1.20:8090' });
    expect(await screen.findByText(/You opened Aftory without https/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Prepare the code' })).toBeNull();
    cleanup();
    show(server(), { address: 'http://localhost:8090' });
    expect(await screen.findByRole('button', { name: 'Prepare the code' })).toBeTruthy();
  });

  it('is for an administrator of the whole organisation', () => {
    for (const member of [{ roles: ['security-manager'] }, { products: [{ id: 'p1', name: 'Shop' }] }] as Partial<Membership>[]) {
      const client = server();
      show(client, { member });
      expect(screen.getByText(/only an administrator can do it/)).toBeTruthy();
      expect(client.getProduct).not.toHaveBeenCalled();
      cleanup();
    }
  });
});
