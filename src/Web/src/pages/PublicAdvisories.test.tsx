// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/client';
import type { Membership, Role } from '../api/identity';
import type { AdvisorySettings, PublicAdvisory, PublicAdvisoryDetail } from '../api/publicAdvisories';
import { PublicAdvisoryLink } from '../components/PublicAdvisoryLink';
import { I18nProvider } from '../i18n/I18nProvider';
import { PublicAdvisories, PublicAdvisoryPage, PublicAdvisorySettings, type AdvisoriesClient } from './PublicAdvisories';

afterEach(() => {
  cleanup();
  window.history.replaceState(null, '', '/');
});

const tenant = (roles: Role[] = ['security-manager']): Membership => ({ tenantId: 't1', slug: 'acme', name: 'Acme', roles });
const show = (node: ReactNode, locale: 'en' | 'pl' = 'en') => render(<I18nProvider initialLocale={locale}>{node}</I18nProvider>);

const advisory = (over: Partial<PublicAdvisory> = {}): PublicAdvisory => ({
  id: 'a1',
  noticeId: 'n1',
  productId: 'p1',
  productName: 'Lab App',
  vulnerabilityId: 'CVE-2026-1234',
  trackingId: 'LAB-SA-2026-0001',
  language: 'en',
  title: 'Lab App: vulnerability CVE-2026-1234',
  state: 'draft',
  publishedVersion: 0,
  revision: 3,
  createdAt: '2026-12-20T09:00:00Z',
  editedAt: '2026-12-21T09:00:00Z',
  ...over,
});

const detail = (over: Partial<PublicAdvisoryDetail> = {}): PublicAdvisoryDetail => ({
  advisory: advisory(),
  text: {
    title: 'Lab App: vulnerability CVE-2026-1234',
    description: 'Deep nesting stops the process.',
    remediation: 'vendor_fix',
    remediationText: 'Update to version 1.2.',
    remediationUrl: null,
    leftOutReleases: [],
    allowedWords: [],
    editedByName: 'Olga',
  },
  source: { approvedRevision: 2, approvedAt: '2026-12-20T08:00:00Z', approvedByName: 'Sam' },
  releases: [
    { releaseId: 'r1', releaseExternalId: 'app-r1', version: '1.1', outcome: 'affected', basis: 'assessment', leftOut: false },
    { releaseId: 'r2', releaseExternalId: 'app-r2', version: '1.2', outcome: 'fixed', basis: 'assessment', leftOut: false },
    { releaseId: 'r3', releaseExternalId: 'app-r3', version: '1.0', outcome: 'unknown', basis: 'match', leftOut: false },
  ],
  issues: [],
  fileName: 'lab-sa-2026-0001.json',
  address: 'https://example.test/advisories/2026/lab-sa-2026-0001.json',
  differsFromPublished: false,
  prepared: null,
  versions: [],
  ...over,
});

const prepared = (): PublicAdvisoryDetail =>
  detail({
    advisory: advisory({ state: 'prepared', revision: 4 }),
    prepared: {
      version: 1,
      sha256: 'c'.repeat(64),
      summary: 'First release.',
      preparedAt: '2026-12-22T09:00:00Z',
      validUntil: '2026-12-29T09:00:00Z',
      preparedByName: 'Olga',
      noticeRevision: 2,
    },
  });

const published = (): PublicAdvisoryDetail =>
  detail({
    advisory: advisory({ state: 'published', publishedVersion: 1, revision: 5 }),
    versions: [
      {
        number: 1,
        summary: 'First release.',
        releasedAt: '2026-12-22T09:00:00Z',
        sha256: 'c'.repeat(64),
        signingKeyFingerprint: 'ABCD1234'.repeat(5),
        noticeRevision: 2,
        noticeSha256: 'd'.repeat(64),
        publishedAt: '2026-12-22T10:00:00Z',
        publishedByName: 'Sam',
      },
    ],
  });

const settings = (over: Partial<AdvisorySettings> = {}): AdvisorySettings => ({
  configured: true,
  publisherName: 'Acme',
  publisherNamespace: 'https://example.test/',
  baseUrl: 'https://example.test/advisories/',
  idPrefix: 'LAB-SA',
  contactDetails: null,
  signingKey: 'public key text',
  signingKeyFingerprint: 'ABCD1234'.repeat(5),
  signingKeyUserIds: ['Acme Security'],
  signingKeyExpiresAt: null,
  signingKeyProblem: null,
  revision: 1,
  ...over,
});

const client = (over: Partial<AdvisoriesClient> = {}): AdvisoriesClient => ({
  listAdvisories: vi.fn().mockResolvedValue([advisory()]),
  getAdvisory: vi.fn().mockResolvedValue(detail()),
  editAdvisory: vi.fn().mockResolvedValue(detail()),
  discardAdvisory: vi.fn().mockResolvedValue(undefined),
  prepareAdvisory: vi.fn().mockResolvedValue(prepared()),
  publishAdvisory: vi.fn().mockResolvedValue(published()),
  downloadPrepared: vi.fn().mockResolvedValue(undefined),
  downloadPublished: vi.fn().mockResolvedValue(undefined),
  getAdvisorySettings: vi.fn().mockResolvedValue(settings()),
  saveAdvisorySettings: vi.fn().mockResolvedValue(settings({ revision: 2 })),
  ...over,
});

const at = (tab: string) => window.history.replaceState(null, '', tab ? `/public-advisories/a1?tab=${tab}` : '/public-advisories/a1');

const page = (c: AdvisoriesClient, roles?: Role[]) => show(<PublicAdvisoryPage tenant={tenant(roles)} advisoryId="a1" client={c} />);

describe('Public advisories', () => {
  it('lists advisories and says when the publisher is not set up', async () => {
    show(<PublicAdvisories tenant={tenant()} client={client({ getAdvisorySettings: vi.fn().mockResolvedValue(settings({ configured: false })) })} />);
    const link = await screen.findByRole('link', { name: 'Lab App: vulnerability CVE-2026-1234' });
    expect(link.getAttribute('href')).toBe('/public-advisories/a1');
    expect(screen.getByText('Not published')).toBeTruthy();
    expect(screen.getByText('An administrator has to set the publisher and the signing key.')).toBeTruthy();
  });

  it('prepares, then publishes only with a signature and a person who has read it', async () => {
    const c = client();
    at('publish');
    page(c);
    fireEvent.click(await screen.findByRole('button', { name: 'Prepare version 1' }));
    await waitFor(() => expect(c.prepareAdvisory).toHaveBeenCalledWith('t1', 'a1', 3, null));
    expect(await screen.findByText('gpg --armor --detach-sign lab-sa-2026-0001.json')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Download the document to sign' }));
    expect(c.downloadPrepared).toHaveBeenCalledWith('t1', 'a1', 'json');

    const publish = screen.getByRole('button', { name: 'Publish version 1' });
    expect(publish).toHaveProperty('disabled', true);
    fireEvent.change(screen.getByLabelText('Signature'), { target: { value: 'signature text' } });
    expect(publish).toHaveProperty('disabled', true);
    fireEvent.click(screen.getByLabelText('I have read this version and it may become public.'));
    await waitFor(() => expect(publish).toHaveProperty('disabled', false));
    fireEvent.click(publish);
    await waitFor(() => expect(c.publishAdvisory).toHaveBeenCalledWith('t1', 'a1', { revision: 4, sha256: 'c'.repeat(64), signature: 'signature text' }));
    // The files to put on the website come into view by themselves.
    const versions = await screen.findByRole('region', { name: 'Published versions' });
    expect(window.location.search).toBe('?tab=versions');
    expect(within(versions).getByText(/ABCD 1234 ABCD/)).toBeTruthy();
    fireEvent.click(within(versions).getByRole('button', { name: 'Download ASC of version 1' }));
    expect(c.downloadPublished).toHaveBeenCalledWith('t1', 'a1', 1, 'asc');
    // Once published there is nothing to discard, and the next version needs a reason.
    expect(screen.queryByRole('button', { name: 'Discard this draft' })).toBeNull();
    fireEvent.click(screen.getByRole('link', { name: 'Publication' }));
    expect(screen.getByLabelText('What changed since the last version')).toHaveProperty('required', true);
  });

  it('names what has to be fixed and does not offer to prepare it', async () => {
    page(
      client({
        getAdvisory: vi.fn().mockResolvedValue(
          detail({
            issues: [
              { code: 'customer_data', subject: 'Nordwind', kind: 'customer' },
              { code: 'version_conflict', subject: '1.2', kind: null },
            ],
          }),
        ),
      }),
    );
    expect(await screen.findByText('The text names the customer "Nordwind".')).toBeTruthy();
    expect(screen.getByText(/Builds of version 1.2 have different states/)).toBeTruthy();
    // The same notice stands above the text, where it is mended, and above the publication it stops.
    fireEvent.click(screen.getByRole('link', { name: 'Publication' }));
    expect(screen.getByText('The text names the customer "Nordwind".')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Prepare version 1' })).toHaveProperty('disabled', true);
  });

  it('tells two builds with one version label apart', async () => {
    const twins = detail()
      .releases.slice(0, 2)
      .map((x) => ({ ...x, version: '1.4.1' }));
    page(client({ getAdvisory: vi.fn().mockResolvedValue(detail({ releases: twins })) }));
    expect(await screen.findByRole('link', { name: '1.4.1 (app-r1)' })).toBeTruthy();
    expect(screen.getByRole('link', { name: '1.4.1 (app-r2)' })).toBeTruthy();
  });

  it('saves the text with left out versions and allowed words, and shows why the server refused', async () => {
    const c = client({ editAdvisory: vi.fn().mockRejectedValue(new ApiError(409, 'Somebody changed this advisory in the meantime. Load it again.')) });
    page(c);
    fireEvent.change(await screen.findByLabelText('Description of the vulnerability'), { target: { value: 'New text' } });
    fireEvent.click(screen.getByLabelText('Include 1.0'));
    fireEvent.change(screen.getByLabelText('Words that do not mean a customer, one per line (optional)'), { target: { value: ' Contoso \n\n' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save text' }));
    await waitFor(() => expect(c.editAdvisory).toHaveBeenCalled());
    expect(vi.mocked(c.editAdvisory).mock.calls[0]).toEqual([
      't1',
      'a1',
      3,
      expect.objectContaining({ description: 'New text', leftOutReleases: ['r3'], allowedWords: ['Contoso'], remediationUrl: null }),
    ]);
    expect(await screen.findByRole('alert')).toBeTruthy();
  });

  it('keeps a text being written while the person looks at another tab', async () => {
    page(client());
    fireEvent.change(await screen.findByLabelText('Description of the vulnerability'), { target: { value: 'Half a sentence' } });
    fireEvent.click(screen.getByRole('link', { name: /^Published/ }));
    expect(screen.getByText('Nothing has been published yet.')).toBeTruthy();
    fireEvent.click(screen.getByRole('link', { name: 'Text and versions' }));
    expect(screen.getByLabelText('Description of the vulnerability')).toHaveProperty('value', 'Half a sentence');
  });

  it('lets a viewer read and an operator prepare, but neither publish', async () => {
    at('publish');
    page(client({ getAdvisory: vi.fn().mockResolvedValue(prepared()) }), ['operator']);
    expect(await screen.findByText('An administrator or security manager signs and publishes this version.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Publish version 1' })).toBeNull();
    cleanup();
    page(client(), ['viewer']);
    await screen.findByRole('heading', { level: 1, name: 'LAB-SA-2026-0001' });
    for (const name of ['Prepare version 1', 'Save text', 'Discard this draft']) expect(screen.queryByRole('button', { name })).toBeNull();
  });

  it('keeps the settings to an administrator and shows the refusal of a private key', async () => {
    const c = client({
      saveAdvisorySettings: vi.fn().mockRejectedValue(new ApiError(400, 'Invalid', { signingKey: ['This is a private key.'] })),
    });
    show(<PublicAdvisorySettings tenant={tenant(['administrator'])} client={c} />);
    fireEvent.change(await screen.findByLabelText('OpenPGP public key'), { target: { value: 'something' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect((await screen.findByRole('alert')).textContent).toBe('This is a private key.');
    expect(vi.mocked(c.saveAdvisorySettings).mock.calls[0]?.[1]).toMatchObject({ revision: 1, signingKey: 'something', contactDetails: null });
    cleanup();
    show(<PublicAdvisorySettings tenant={tenant()} client={client()} />, 'pl');
    expect(await screen.findByText('Zmienić to może administrator.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Zapisz' })).toBeNull();
  });

  it('starts from an approved notice only', async () => {
    const c = { listAdvisories: vi.fn().mockResolvedValue([]), createAdvisory: vi.fn().mockRejectedValue(new ApiError(409, 'x')) };
    show(<PublicAdvisoryLink tenant={tenant()} noticeId="n1" approved={false} client={c} />);
    expect(await screen.findByText(/can be started once a revision of this notice is approved/)).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Start public advisory' })).toBeNull();
    cleanup();
    show(<PublicAdvisoryLink tenant={tenant()} noticeId="n1" approved client={c} />);
    fireEvent.change(await screen.findByLabelText('Language'), { target: { value: 'pl' } });
    fireEvent.click(screen.getByRole('button', { name: 'Start public advisory' }));
    await waitFor(() => expect(c.createAdvisory).toHaveBeenCalledWith('t1', 'n1', 'pl'));
    expect((await screen.findByRole('alert')).textContent).toContain('approved revision');
  });
});
