// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { Product, Release } from '../api/products';
import type { DocumentVersion, ReadinessItem, TechnicalDocument, TechnicalFileOverview, TechnicalPackage } from '../api/technicalFile';
import { TechnicalFileLink } from '../components/TechnicalFileLink';
import { I18nProvider } from '../i18n/I18nProvider';
import { TechnicalFilePage, type TechnicalFileClient } from './TechnicalFile';

afterEach(cleanup);

const tenant = (roles: Role[]): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });
const release = { id: 'r1', productId: 'p1', releaseExternalId: 'rel-1', versionLabel: '1.4.0' } as Release;
const product = { id: 'p1', name: 'Lab App' } as Product;

const item = (
  code: ReadinessItem['code'],
  state: ReadinessItem['state'],
  reason: ReadinessItem['reason'],
  over: Partial<ReadinessItem> = {},
): ReadinessItem => ({
  code,
  reference: 'annex VII (3)',
  state,
  reason,
  count: null,
  exploited: null,
  date: null,
  documents: [],
  ...over,
});

const version = (over: Partial<DocumentVersion> = {}): DocumentVersion => ({
  id: 'v1',
  version: 1,
  form: 'file',
  title: 'Architecture overview',
  fileName: 'arch.pdf',
  fileSize: 2 * 1024 * 1024,
  sha256: 'a'.repeat(64),
  url: null,
  note: null,
  documentDate: null,
  createdAt: '2026-12-20T09:00:00Z',
  createdByName: 'Olga',
  ...over,
});

const document = (over: Partial<TechnicalDocument> = {}): TechnicalDocument => ({
  id: 'd1',
  kind: 'architecture',
  scope: 'product',
  current: version(),
  versions: [version()],
  ...over,
});

const pack = (over: Partial<TechnicalPackage> = {}): TechnicalPackage => ({
  id: 'k1',
  number: 1,
  language: 'en',
  files: 9,
  size: 5000,
  missing: 3,
  attention: 1,
  manifestSha256: 'b'.repeat(64),
  createdAt: '2026-12-21T09:00:00Z',
  createdByName: 'Olga',
  ...over,
});

const overview = (over: Partial<TechnicalFileOverview> = {}): TechnicalFileOverview => ({
  releaseId: 'r1',
  evaluatedAt: '2026-12-23T09:00:00Z',
  items: [
    item('sbom', 'ready', 'sbom_accepted', { count: 42 }),
    item('vulnerability_decisions', 'missing', 'undecided', { count: 3, exploited: 1, reference: 'annex I part I (2)(a)' }),
    item('support_period', 'attention', 'under_five_years', { date: '2028-01-31T00:00:00Z' }),
    item('vulnerability_contact', 'missing', 'no_contact'),
    item('architecture', 'ready', 'document_added', { count: 1 }),
    item('risk_assessment', 'missing', 'no_document'),
    item('standards', 'missing', 'no_document'),
  ],
  documents: [document()],
  packages: [],
  maxFileBytes: 19 * 1024 * 1024,
  fileTypes: ['pdf', 'md'],
  ...over,
});

const clientOf = (value = overview()): TechnicalFileClient => ({
  getTechnicalFile: vi.fn().mockResolvedValue(value),
  addDocument: vi.fn().mockResolvedValue(value),
  downloadDocument: vi.fn().mockResolvedValue(undefined),
  createPackage: vi.fn().mockResolvedValue(pack()),
  downloadPackage: vi.fn().mockResolvedValue(undefined),
});

const products = { getRelease: vi.fn().mockResolvedValue(release), getProduct: vi.fn().mockResolvedValue(product) };

const show = async (client: TechnicalFileClient, roles: Role[] = ['security-manager'], locale: 'en' | 'pl' = 'en') => {
  render(
    <I18nProvider initialLocale={locale}>
      <TechnicalFilePage tenant={tenant(roles)} releaseId="r1" client={client} products={products} />
    </I18nProvider>,
  );
  await screen.findByRole('heading', { level: 1 });
};

const row = (text: string | RegExp) => {
  const found = screen
    .getAllByText(text)
    .map((e) => e.closest('tr'))
    .find(Boolean);
  if (!found) throw new Error(`No row with ${String(text)}`);
  return found;
};
const pick = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });
const file = (name = 'risks.md', size = 4) => {
  const f = new File(['text'], name);
  Object.defineProperty(f, 'size', { value: size });
  return f;
};

describe('TechnicalFilePage', () => {
  it('lists every point with its state, what is known and the place to close the gap', async () => {
    await show(clientOf());
    expect(row(/Decisions about reported/).textContent).toContain('Without an approved decision: 3, of which known to be exploited: 1.');
    expect(
      within(row(/Decisions about reported/))
        .getByRole('link')
        .getAttribute('href'),
    ).toBe('/releases/r1');
    expect(within(row('End of support')).getByRole('link').getAttribute('href')).toBe('/products/p1');
    expect(within(row('Contact for reporting vulnerabilities')).getByRole('link').getAttribute('href')).toBe('/vulnerability-reports/settings');
    // A ready point sends nobody anywhere, and there is no verdict on the page.
    expect(within(row('List of components (SBOM)')).queryByRole('link')).toBeNull();
    expect(window.document.body.textContent).not.toMatch(/compliant|100 ?%/i);
  });

  it('speaks Polish, also for the place in the regulation', async () => {
    await show(clientOf(), ['viewer'], 'pl');
    expect(row(/Decyzje o zgłoszonych/).textContent).toContain('CRA, zał. I cz. I (2)(a)');
    expect(row(/Decyzje o zgłoszonych/).textContent).toContain('Brakuje');
  });

  it('lets a viewer read and download, not write', async () => {
    const client = clientOf(overview({ packages: [pack()] }));
    await show(client, ['viewer']);
    expect(screen.queryByText('Add a document')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Create package' })).toBeNull();
    // Contact settings are not open to a viewer, so no link leads there.
    expect(within(row('Contact for reporting vulnerabilities')).queryByRole('link')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'arch.pdf (2 MB)' }));
    fireEvent.click(screen.getByRole('button', { name: 'Download: Package 1' }));
    expect(client.downloadDocument).toHaveBeenCalledWith('t1', expect.objectContaining({ id: 'v1' }));
    expect(client.downloadPackage).toHaveBeenCalledWith('t1', expect.objectContaining({ id: 'k1' }));
  });

  it('adds a file for the first missing point', async () => {
    const client = clientOf();
    await show(client, ['operator']);
    const kind = screen.getByLabelText('What the document is about') as HTMLSelectElement;
    expect(kind.value).toBe('risk_assessment');
    pick('Title', 'Risk assessment 2026');
    const f = file();
    fireEvent.change(screen.getByLabelText(/^File/), { target: { files: [f] } });
    fireEvent.submit(kind.closest('form') as HTMLFormElement);
    await screen.findByText('The document was saved.');
    expect(client.addDocument).toHaveBeenCalledWith(
      't1',
      'r1',
      expect.objectContaining({ form: 'file', kind: 'risk_assessment', scope: 'product', title: 'Risk assessment 2026', file: f }),
    );
  });

  it('offers "does not apply" only where the regulation leaves room and only to those who decide', async () => {
    const options = () => [...(screen.getByLabelText('How it is added') as HTMLSelectElement).options].map((o) => o.value);
    await show(clientOf());
    expect(options()).toEqual(['file', 'link']);
    pick('What the document is about', 'standards');
    expect(options()).toEqual(['file', 'link', 'not_applicable']);
    cleanup();
    await show(clientOf(), ['operator']);
    pick('What the document is about', 'standards');
    expect(options()).toEqual(['file', 'link']);
  });

  it('refuses a file that is too large before sending it and shows what the server refused', async () => {
    const client = clientOf();
    await show(client);
    pick('Title', 'Risks');
    const form = screen.getByLabelText('Title').closest('form') as HTMLFormElement;
    fireEvent.change(screen.getByLabelText(/^File/), { target: { files: [file('risks.md', 20 * 1024 * 1024)] } });
    fireEvent.submit(form);
    expect((await screen.findByRole('alert')).textContent).toBe('The file is too large.');
    expect(client.addDocument).not.toHaveBeenCalled();

    vi.mocked(client.addDocument).mockRejectedValueOnce(new ApiError(400, undefined, { file: ['The content does not look like a .pdf file.'] }));
    fireEvent.change(screen.getByLabelText(/^File/), { target: { files: [file()] } });
    fireEvent.submit(form);
    await waitFor(() => expect(screen.getByRole('alert').textContent).toBe('The content does not look like a .pdf file.'));
  });

  it('adds a next version without changing kind or scope and keeps earlier ones in reach', async () => {
    const old = version({ id: 'v0', fileName: 'old.pdf' });
    const client = clientOf(overview({ documents: [document({ current: version({ version: 2 }), versions: [version({ version: 2 }), old] })] }));
    await show(client);
    fireEvent.click(screen.getByRole('button', { name: 'New version: Architecture overview' }));
    const form = screen.getByRole('button', { name: 'Save version' }).closest('form') as HTMLFormElement;
    expect(within(form).queryByLabelText('Covers')).toBeNull();
    fireEvent.change(within(form).getByLabelText('How it is added'), { target: { value: 'withdrawn' } });
    fireEvent.change(within(form).getByLabelText('Reason'), { target: { value: 'Replaced' } });
    fireEvent.submit(form);
    await waitFor(() => expect(client.addDocument).toHaveBeenCalled());
    const sent = vi.mocked(client.addDocument).mock.calls[0]?.[2];
    expect(sent).toMatchObject({ documentId: 'd1', form: 'withdrawn', note: 'Replaced' });
    expect(sent).not.toHaveProperty('kind');
    expect(screen.getByText('Earlier versions: 1')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'old.pdf (2 MB)' })).toBeTruthy();
  });

  it('creates a package in the chosen language and says that gaps go into it', async () => {
    const client = clientOf();
    await show(client);
    expect(screen.getByText('Points still missing: 4. The package will list them.')).toBeTruthy();
    pick('Language of the package', 'pl');
    fireEvent.click(screen.getByRole('button', { name: 'Create package' }));
    await screen.findByText('Package 1');
    expect(client.createPackage).toHaveBeenCalledWith('t1', 'r1', 'pl');
    expect(row('Package 1').textContent).toContain('Missing: 3, to check: 1');
  });

  it('says when the release is not there', async () => {
    const client = { ...clientOf(), getTechnicalFile: vi.fn().mockRejectedValue(new ApiError(404)) };
    render(
      <I18nProvider initialLocale="en">
        <TechnicalFilePage tenant={tenant(['viewer'])} releaseId="r1" client={client} products={products} />
      </I18nProvider>,
    );
    expect(await screen.findByText('Release not found')).toBeTruthy();
  });
});

describe('TechnicalFileLink', () => {
  it('counts the gaps on the release page and leads to the list', async () => {
    render(
      <I18nProvider initialLocale="en">
        <TechnicalFileLink tenant={tenant(['viewer'])} releaseId="r1" client={clientOf()} />
      </I18nProvider>,
    );
    expect(await screen.findByText('Missing: 4, to check: 1, out of 7 points.')).toBeTruthy();
    expect(screen.getByRole('link').getAttribute('href')).toBe('/releases/r1/technical-file');
  });
});
