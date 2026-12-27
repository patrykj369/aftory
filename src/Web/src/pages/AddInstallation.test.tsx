// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { Customer, Installation, InstalledNode } from '../api/installedBase';
import type { Product, Release } from '../api/products';
import { identifierFrom, installationIdentifier } from '../components/identifier';
import { I18nProvider } from '../i18n/I18nProvider';
import { AddInstallation, type AddInstallationClient } from './AddInstallation';

const address = '/installations/new';
beforeEach(() => window.history.replaceState(null, '', address));
afterEach(cleanup);

const page = <T,>(items: T[], nextCursor: string | null = null) => ({
  items,
  page: { total: items.length, nextCursor },
});
const customer = (over: Partial<Customer> = {}): Customer => ({
  id: 'c1',
  externalId: 'szpital-polnocny',
  name: 'Szpital Północny',
  crmRef: null,
  status: 'active',
  createdAt: '2026-12-01T10:00:00Z',
  archivedAt: null,
  installationsInScope: 0,
  installationsTotal: 0,
  ...over,
});
const installation = (over: Partial<Installation> = {}): Installation => ({
  id: 'i1',
  externalId: 'szpital-polnocny-lab-app-prod',
  customerId: 'c1',
  customerExternalId: 'szpital-polnocny',
  customerName: 'Szpital Północny',
  productId: 'p1',
  productExternalId: 'lab-app',
  productName: 'Lab App',
  environment: 'production',
  processOwnerRef: null,
  channel: null,
  status: 'active',
  inScope: true,
  createdAt: '2026-12-01T10:00:00Z',
  statusChangedAt: '2026-12-01T10:00:00Z',
  nodesInScope: 0,
  topology: {
    state: 'incomplete',
    blocksFixConfirmation: true,
    revision: null,
    confirmedAt: null,
    validUntil: null,
    source: null,
    missingNodeExternalIds: [],
  },
  ...over,
});
const node = (externalId: string): InstalledNode => ({
  id: `n-${externalId}`,
  externalId,
  installationId: 'i1',
  nodeType: 'server',
  role: null,
  status: 'active',
  inScope: true,
  createdAt: '2026-12-01T10:00:00Z',
  statusChangedAt: '2026-12-01T10:00:00Z',
});
const product = { id: 'p1', externalId: 'lab-app', name: 'Lab App' } as Product;

const client = (over: Partial<AddInstallationClient> = {}) =>
  ({
    listCustomers: vi.fn(() => Promise.resolve(page<Customer>([]))),
    getCustomer: vi.fn(() => Promise.resolve(customer())),
    createCustomer: vi.fn(() => Promise.resolve(customer())),
    listInstallations: vi.fn(() => Promise.resolve(page<Installation>([]))),
    getInstallation: vi.fn(() => Promise.resolve(installation())),
    createInstallation: vi.fn(() => Promise.resolve(installation())),
    listNodes: vi.fn(() => Promise.resolve(page<InstalledNode>([]))),
    createNode: vi.fn((_t: string, _i: string, input: { externalId: string }) => Promise.resolve(node(input.externalId))),
    declareVersion: vi.fn(() => Promise.resolve({ declaration: null })),
    listReleases: vi.fn(() =>
      Promise.resolve(
        page([
          {
            id: 'r1',
            releaseExternalId: 'b101',
            versionLabel: '4.2.1',
          } as Release,
        ]),
      ),
    ),
    recordTopology: vi.fn(() => Promise.resolve({} as never)),
    listProducts: vi.fn(() => Promise.resolve(page([product]))),
    ...over,
  }) satisfies AddInstallationClient;

const show = (api: AddInstallationClient, roles: Membership['roles'] = ['operator'], products: Membership['products'] = null) =>
  render(
    <I18nProvider initialLocale="en">
      <AddInstallation tenant={{ tenantId: 't1', slug: 'acme', name: 'Acme', roles, products }} client={api} />
    </I18nProvider>,
  );
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
const type = (label: string | RegExp, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });

describe('AddInstallation', () => {
  // PSCP-149 (docs/104 §5): a customer belongs to no single product.
  it('lets a person limited to chosen products pick a customer, not add one or import', async () => {
    show(
      client({
        listCustomers: vi.fn(() => Promise.resolve(page([customer()]))),
      }),
      ['operator'],
      [{ id: 'p1', name: 'Lab App' }],
    );
    expect(await screen.findByRole('button', { name: /Szpital Północny/ })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'New customer' })).toBeNull();
    expect(document.querySelector('a[href="/installations/import"]')).toBeNull();
  });

  it('goes from a name to a saved installation, with servers left for later', async () => {
    const api = client();
    show(api);
    await screen.findByLabelText('Name or pseudonym');
    type('Name or pseudonym', 'Szpital Północny');
    press('Save and continue');
    await screen.findByLabelText('Product');
    expect(api.createCustomer).toHaveBeenCalledWith('t1', {
      name: 'Szpital Północny',
      externalId: 'szpital-polnocny',
    });
    expect(window.location.search).toBe('?customerId=c1');
    press('Save and continue');
    await screen.findByLabelText('Server name');
    expect(api.createInstallation).toHaveBeenCalledWith('t1', {
      externalId: 'szpital-polnocny-lab-app-prod',
      customerId: 'c1',
      productId: 'p1',
      environment: 'production',
      processOwnerRef: undefined,
    });
    press('Finish, I will add the rest later');
    expect(await screen.findByText('The installation is saved')).toBeTruthy();
    expect(screen.getByText(/No servers\. Until there are any/)).toBeTruthy();
    expect(screen.getByText('Left for later')).toBeTruthy();
    expect(api.createNode).not.toHaveBeenCalled();
    expect(api.recordTopology).not.toHaveBeenCalled();
  });

  it('offers the known customers first and goes on with the chosen one', async () => {
    show(
      client({
        listCustomers: vi.fn(() => Promise.resolve(page([customer()]))),
      }),
    );
    fireEvent.click(await screen.findByRole('button', { name: /Szpital Północny/ }));
    expect(await screen.findByLabelText('Product')).toBeTruthy();
    expect(window.location.search).toBe('?customerId=c1');
  });

  it('says that a customer is already there instead of making another', async () => {
    show(
      client({
        createCustomer: vi.fn(() => Promise.reject(new ApiError(409))),
      }),
    );
    await screen.findByLabelText('Name or pseudonym');
    type('Name or pseudonym', 'Szpital Północny');
    press('Save and continue');
    expect(await screen.findByText(/Choose them from the list/)).toBeTruthy();
  });

  it('confirms the list of servers only when the person says it is whole', async () => {
    window.history.replaceState(null, '', `${address}?installationId=i1`);
    const api = client({
      listNodes: vi.fn(() => Promise.resolve(page([node('srv-01')]))),
    });
    show(api);
    await screen.findByLabelText('Server name');
    type('Server name', 'srv-02');
    // A typed name cannot be left behind by finishing.
    expect(
      screen.queryByRole('button', {
        name: 'Finish, I will add the rest later',
      }),
    ).toBeNull();
    press('Save servers and finish');
    await screen.findByText('The installation is saved');
    expect(api.recordTopology).not.toHaveBeenCalled();
    cleanup();

    show(api);
    await screen.findByLabelText('Server name');
    type('Server name', 'srv-03');
    fireEvent.click(screen.getByLabelText('These are all the servers of this installation'));
    type('How you know', 'operator-inventory');
    press('Save servers and finish');
    await screen.findByText('The installation is saved');
    expect(api.recordTopology).toHaveBeenCalledWith(
      't1',
      'i1',
      expect.objectContaining({
        nodeExternalIds: ['srv-01', 'srv-03'],
        source: 'operator-inventory',
      }),
    );
  });

  it('takes the version of a server from the list or in words, and says when only the version was refused (PSCP-163)', async () => {
    window.history.replaceState(null, '', `${address}?installationId=i1`);
    const api = client();
    show(api);
    await screen.findByLabelText('Server name');
    await screen.findByRole('option', { name: '4.2.1 (b101)' });
    type('Server name', 'srv-01');
    type('Version (optional)', 'r1');
    type('Installed on (optional)', '2026-03-01');
    press('Save servers and finish');
    await screen.findByText('The installation is saved');
    expect(api.declareVersion).toHaveBeenCalledWith('t1', 'n-srv-01', {
      releaseId: 'r1',
      installedOn: '2026-03-01',
    });
    cleanup();

    const refusing = client({
      declareVersion: vi.fn(() => Promise.reject(new ApiError(500))),
    });
    show(refusing);
    await screen.findByLabelText('Server name');
    type('Server name', 'srv-02');
    type('Version (optional)', 'other');
    type('Version in your words', ' 2.3 ');
    press('Save servers and finish');
    expect(await screen.findByText(/^The server srv-02 is saved, but its version is not/)).toBeTruthy();
    expect(refusing.declareVersion).toHaveBeenCalledWith('t1', 'n-srv-02', {
      version: '2.3',
    });
  });

  it('keeps what was saved when one server is refused, and sends only the rest again', async () => {
    window.history.replaceState(null, '', `${address}?installationId=i1`);
    const createNode = vi.fn((_t: string, _i: string, { externalId }: { externalId: string }) =>
      externalId === 'srv-01' ? Promise.resolve(node(externalId)) : Promise.reject(new ApiError(409)),
    );
    const api = client({ createNode });
    show(api);
    await screen.findByLabelText('Server name');
    press('Next server');
    const names = screen.getAllByLabelText('Server name');
    ['srv-01', 'srv-02'].forEach((value, i) => fireEvent.change(names[i] as HTMLElement, { target: { value } }));
    fireEvent.click(screen.getByLabelText('These are all the servers of this installation'));
    press('Save servers and finish');
    expect(await screen.findByText(/^srv-02: This installation already has/)).toBeTruthy();
    expect(api.recordTopology).not.toHaveBeenCalled();
    expect(screen.getAllByLabelText('Server name')).toHaveLength(1);
    type('Server name', '');
    press('Save servers and finish');
    await waitFor(() => expect(api.recordTopology).toHaveBeenCalledWith('t1', 'i1', expect.objectContaining({ nodeExternalIds: ['srv-01'] })));
    expect(createNode).toHaveBeenCalledTimes(2);
  });

  it('is not for a viewer', () => {
    show(client(), ['viewer']);
    expect(screen.queryByRole('button')).toBeNull();
    expect(screen.getByText(/Only an administrator/)).toBeTruthy();
  });
});

describe('identifiers', () => {
  it('are made from names the API accepts', () => {
    expect(identifierFrom('Zakład Łączności Sp. z o.o.')).toBe('zaklad-lacznosci-sp-z-o-o');
    expect(identifierFrom('北')).toBe('');
  });
  it('take the next free number', () => {
    expect(installationIdentifier('a', 'b', 'production', ['a-b-prod', 'a-b-prod-2'])).toBe('a-b-prod-3');
    expect(installationIdentifier('a'.repeat(128), 'b', 'test', [])).toHaveLength(128);
  });
});
