// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Membership } from '../api/identity';
import type { DiscoveredBuild, ReleaseDiscovery } from '../api/products';
import { I18nProvider } from '../i18n/I18nProvider';
import { ReleaseDiscoveryPanel, type DiscoveryClient } from './ReleaseDiscovery';

afterEach(cleanup);

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] };

const build = (over: Partial<DiscoveredBuild> = {}): DiscoveredBuild => ({
  fingerprint: 'ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12cd34ef56ab12',
  artifacts: [
    { name: 'LabApp.dll', mvid: '738130f5-8c77-4071-a2b4-4e5e7ce4dc6f', digest: '5734fb448de0fac36ca404ec87c1f837c182a953b0029d7b2078276087062bb9' },
    { name: 'data.bin', mvid: null, digest: 'aa11bb22cc33dd44ee55ff66aa11bb22cc33dd44ee55ff66aa11bb22cc33dd44' },
  ],
  claimedReleaseExternalIds: ['lab-app-b103'],
  observations: 2,
  nodes: 1,
  currentOnNodes: 1,
  installations: ['lab-cust-c-test'],
  firstSeenAt: '2026-12-16T10:00:00Z',
  lastSeenAt: '2026-12-16T11:00:00Z',
  latestObservationId: 'o1',
  registeredAs: null,
  closest: { releaseId: 'r102', releaseExternalId: 'lab-app-b102', matching: 1, total: 2, differing: ['LabApp.dll'] },
  ...over,
});

const result = (items: DiscoveredBuild[], over: Partial<ReleaseDiscovery> = {}): ReleaseDiscovery => ({
  days: 30,
  scanned: 3,
  truncated: false,
  items,
  ...over,
});

const wrap = (client: DiscoveryClient, locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <ReleaseDiscoveryPanel tenant={tenant} productId="p1" client={client} />
    </I18nProvider>,
  );

describe('ReleaseDiscoveryPanel', () => {
  it('lists an unregistered build with where it runs, the closest release and a way to the observation', async () => {
    const client = { discoverReleases: vi.fn().mockResolvedValue(result([build()])) };
    wrap(client);
    expect(await screen.findByText('Not registered')).toBeTruthy();
    expect(screen.getByText(/On 1 nodes, still running on 1; 2 observations/)).toBeTruthy();
    expect(screen.getByText('lab-cust-c-test')).toBeTruthy();
    expect(screen.getByText(/Closest release lab-app-b102: 1 of 2 artifacts match/)).toBeTruthy();
    expect(screen.getByText(/a name the sender used is only a hint/)).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Open the newest observation' }).getAttribute('href')).toBe('/evidence/o1');
    expect(client.discoverReleases).toHaveBeenCalledWith('t1', 'p1', 30, expect.anything());
  });

  it('says when the build has been registered since and reads another window on request', async () => {
    const client = { discoverReleases: vi.fn().mockResolvedValue(result([build({ registeredAs: 'lab-app-b103', closest: null })])) };
    wrap(client, 'pl');
    expect(await screen.findByText('Teraz zarejestrowany jako lab-app-b103')).toBeTruthy();
    expect(screen.getByText(/następny pomiar na tych węzłach zostanie rozpoznany/)).toBeTruthy();
    fireEvent.change(screen.getByRole('combobox'), { target: { value: '90' } });
    await waitFor(() => expect(client.discoverReleases).toHaveBeenCalledWith('t1', 'p1', 90, expect.anything()));
  });

  it('says that every build matches when there is nothing to register', async () => {
    wrap({ discoverReleases: vi.fn().mockResolvedValue(result([])) });
    expect(await screen.findByText('Every build seen in this period matches a registered release.')).toBeTruthy();
  });
});
