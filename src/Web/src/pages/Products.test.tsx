// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type { Product, Release } from '../api/products';
import { I18nProvider } from '../i18n/I18nProvider';
import { ProductDetail } from './ProductDetail';
import { Products } from './Products';
import { ReleaseDetail } from './ReleaseDetail';
import type { SbomClient } from '../components/SbomPanel';

afterEach(cleanup);

const tenant = (roles: Membership['roles']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });
const product = (over: Partial<Product> = {}): Product => ({
  id: 'p1',
  externalId: 'lab-app',
  name: 'Lab App',
  archived: false,
  createdAt: '2026-12-01T10:00:00Z',
  archivedAt: null,
  releaseCount: 2,
  latestReleaseAt: '2026-12-01T11:00:00Z',
  ...over,
});
const release = (id: string, externalId: string, over: Partial<Release> = {}): Release => ({
  id,
  productId: 'p1',
  releaseExternalId: externalId,
  versionLabel: '1.4.1',
  manifestDigest: 'a'.repeat(64),
  registeredAt: '2026-12-01T11:00:00Z',
  publishedAt: null,
  identity: null,
  artifactCount: 2,
  artifacts: null,
  ...over,
});
const page = <T,>(items: T[], nextCursor: string | null = null) => ({ items, page: { total: items.length, nextCursor } });

const wrap = (ui: React.ReactNode) => render(<I18nProvider initialLocale="en">{ui}</I18nProvider>);

describe('Products', () => {
  it('lists products, shows archived ones on request and hides creation from viewers', async () => {
    const listProducts = vi
      .fn()
      .mockResolvedValueOnce(page([product()]))
      .mockResolvedValueOnce(page([product(), product({ id: 'p2', name: 'Old App', externalId: 'old', archived: true })]));
    wrap(<Products tenant={tenant(['viewer'])} client={{ listProducts, createProduct: vi.fn() }} />);

    expect(await screen.findByRole('link', { name: 'Lab App' })).toBeTruthy();
    expect(screen.queryByRole('heading', { name: 'Add a product' })).toBeNull();
    fireEvent.click(screen.getByLabelText('Show archived'));
    expect(await screen.findByText('Archived')).toBeTruthy();
    expect(listProducts).toHaveBeenLastCalledWith('t1', true, null, expect.anything(), '');
  });

  it('explains a duplicate identifier', async () => {
    const createProduct = vi.fn().mockRejectedValue(new ApiError(409));
    wrap(<Products tenant={tenant(['operator'])} client={{ listProducts: vi.fn().mockResolvedValue(page([])), createProduct }} />);

    fireEvent.change(await screen.findByLabelText('Name'), { target: { value: 'Lab App' } });
    fireEvent.change(screen.getByLabelText('Identifier'), { target: { value: 'lab-app' } });
    fireEvent.click(screen.getByRole('button', { name: 'Add product' }));

    expect(await screen.findByText('A product with this identifier already exists.')).toBeTruthy();
    expect(createProduct).toHaveBeenCalledWith('t1', { externalId: 'lab-app', name: 'Lab App' });
  });
});

// The lifecycle panel has its own tests; here it stays loading so it adds nothing to the page.
const pending = () => new Promise<never>(() => undefined);
const lifecycle = {
  getLifecyclePolicy: pending,
  reviseLifecyclePolicy: pending,
  getProductLifecycle: pending,
  getInstallationLifecycle: pending,
  setInstallationChannel: pending,
  listInstallations: pending,
};

describe('ProductDetail', () => {
  const detailClient = (over = {}) => ({
    getProduct: vi.fn().mockResolvedValue(product()),
    listReleases: vi.fn().mockResolvedValue(page([release('r2', 'lab-app-b103'), release('r1', 'lab-app-b102')])),
    renameProduct: vi.fn(),
    setArchived: vi.fn().mockResolvedValue(product({ archived: true })),
    registerRelease: vi.fn(),
    ...over,
  });

  it('shows both builds that share a version label as separate releases', async () => {
    wrap(<ProductDetail tenant={tenant(['viewer'])} productId="p1" lifecycle={lifecycle} client={detailClient()} />);

    expect(await screen.findByRole('link', { name: 'lab-app-b103' })).toBeTruthy();
    expect(screen.getByRole('link', { name: 'lab-app-b102' })).toBeTruthy();
    expect(screen.getAllByText('1.4.1')).toHaveLength(2);
    expect(screen.queryByRole('heading', { name: 'Register a release' })).toBeNull();
    expect(screen.queryByRole('heading', { name: 'Product settings' })).toBeNull();
  });

  it('names every field the server rejected in a manifest', async () => {
    const registerRelease = vi.fn().mockRejectedValue(new ApiError(400, undefined, { 'artifacts[0].digest': ['64 lower-case hexadecimal characters.'] }));
    wrap(<ProductDetail tenant={tenant(['operator'])} productId="p1" lifecycle={lifecycle} client={detailClient({ registerRelease })} />);

    fireEvent.change(await screen.findByLabelText('Manifest (JSON)'), { target: { value: '{"schemaVersion":1}' } });
    fireEvent.click(screen.getByRole('button', { name: 'Register release' }));

    expect(await screen.findByText('artifacts[0].digest')).toBeTruthy();
    expect(registerRelease).toHaveBeenCalledWith('t1', 'p1', { schemaVersion: 1 });
  });

  it('refuses text that is not JSON before sending it', async () => {
    const registerRelease = vi.fn();
    wrap(<ProductDetail tenant={tenant(['operator'])} productId="p1" lifecycle={lifecycle} client={detailClient({ registerRelease })} />);

    fireEvent.change(await screen.findByLabelText('Manifest (JSON)'), { target: { value: '{oops' } });
    fireEvent.click(screen.getByRole('button', { name: 'Register release' }));

    expect(await screen.findByText('This is not valid JSON.')).toBeTruthy();
    expect(registerRelease).not.toHaveBeenCalled();
  });

  it('says when the same manifest was already registered', async () => {
    const registerRelease = vi.fn().mockResolvedValue(release('r1', 'lab-app-b102'));
    wrap(<ProductDetail tenant={tenant(['operator'])} productId="p1" lifecycle={lifecycle} client={detailClient({ registerRelease })} />);

    await screen.findByRole('link', { name: 'lab-app-b102' });
    fireEvent.change(screen.getByLabelText('Manifest (JSON)'), { target: { value: '{}' } });
    fireEvent.click(screen.getByRole('button', { name: 'Register release' }));

    expect(await screen.findByText('Already registered, nothing changed:')).toBeTruthy();
  });

  it('archives only after confirmation and then stops offering registration', async () => {
    const client = detailClient();
    wrap(<ProductDetail tenant={tenant(['administrator'])} productId="p1" lifecycle={lifecycle} client={client} />);

    fireEvent.click(await screen.findByRole('button', { name: 'Archive' }));
    expect(client.setArchived).not.toHaveBeenCalled();
    fireEvent.click(screen.getByRole('button', { name: 'Archive product' }));

    expect(await screen.findByRole('button', { name: 'Reactivate' })).toBeTruthy();
    expect(client.setArchived).toHaveBeenCalledWith('t1', 'p1', true);
    expect(screen.queryByRole('heading', { name: 'Register a release' })).toBeNull();
  });
});

const noSbom = (): SbomClient => ({
  listSbomImports: vi.fn().mockResolvedValue([]),
  listSbomRevisions: vi.fn().mockResolvedValue([]),
  listSbomComponents: vi.fn().mockResolvedValue({ items: [], page: { total: 0, nextCursor: null } }),
  importSbom: vi.fn(),
  downloadSbom: vi.fn(),
});

describe('ReleaseDetail', () => {
  it('lists every artifact with its MVID and digest', async () => {
    window.history.replaceState(null, '', '/releases/r1?tab=files');
    const getRelease = vi.fn().mockResolvedValue(
      release('r1', 'lab-app-b102', {
        artifacts: [{ name: 'LabApp.dll', mvid: '106dae0f-c4a0-4e92-9f6c-7b3af4e92e43', algorithm: 'sha256', digest: 'b'.repeat(64) }],
        artifactCount: 1,
      }),
    );
    wrap(
      <ReleaseDetail
        tenant={tenant(['viewer'])}
        releaseId="r1"
        client={{ getRelease, getProduct: vi.fn().mockResolvedValue(product()) }}
        sbomClient={noSbom()}
      />,
    );

    expect(await screen.findByText('LabApp.dll')).toBeTruthy();
    expect(screen.getByText('106dae0f-c4a0-4e92-9f6c-7b3af4e92e43')).toBeTruthy();
    expect(await screen.findByRole('link', { name: 'Lab App' })).toBeTruthy();
    window.history.replaceState(null, '', '/');
  });

  it('treats a release of another organisation like a missing one', async () => {
    wrap(
      <ReleaseDetail
        tenant={tenant(['viewer'])}
        releaseId="r9"
        client={{ getRelease: vi.fn().mockRejectedValue(new ApiError(404)), getProduct: vi.fn() }}
        sbomClient={noSbom()}
      />,
    );

    expect(await screen.findByText('Release not found')).toBeTruthy();
  });
});
