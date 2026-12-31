// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { EnvironmentFact, InstallationEnvironment } from '../api/environment';
import type { Membership } from '../api/identity';
import type { InstalledNode, Installation } from '../api/installedBase';
import { I18nProvider } from '../i18n/I18nProvider';
import { InstallationEnvironmentPanel, type InstallationEnvironmentClient } from './InstallationEnvironment';
import { InstallationLinksPanel, type InstallationLinksClient } from './InstallationLinksPanel';

afterEach(cleanup);

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['operator'] };
const component = { id: 'k1', key: 'postgresql', name: 'PostgreSQL', kind: 'database', comparison: 'dotted' } as const;
const fact = (over: Partial<EnvironmentFact> = {}): EnvironmentFact => ({
  id: 'f1',
  componentId: 'k1',
  componentKey: 'postgresql',
  componentName: 'PostgreSQL',
  nodeId: null,
  nodeExternalId: null,
  value: '14.9',
  absent: false,
  origin: 'source',
  sourceName: 'Inventory',
  observedAt: '2026-12-01T08:00:00Z',
  recordedAt: '2026-12-01T08:01:00Z',
  recordedByName: null,
  ...over,
});
const view: InstallationEnvironment = {
  sourceDays: 30,
  declaredDays: 365,
  items: [
    {
      component,
      nodeId: null,
      nodeExternalId: null,
      class: 'conflicting',
      reason: 'declared_differs',
      fact: fact(),
      validUntil: '2026-12-31T08:00:00Z',
      others: [fact({ id: 'f2', origin: 'manual', value: '15.4', sourceName: null, recordedByName: 'Ann' })],
    },
  ],
  unknown: [{ id: 'k2', key: 'windows', name: 'Windows Server', kind: 'os', comparison: 'dotted' }],
  incomplete: [{ component, servers: ['srv-02'] }],
  history: [fact()],
};
const nodes = [{ id: 'n1', externalId: 'srv-01', status: 'active' }] as InstalledNode[];

describe('InstallationEnvironmentPanel', () => {
  const show = (value: InstallationEnvironment, editable = true) => {
    const client: InstallationEnvironmentClient = {
      getInstallationEnvironment: vi.fn(() => Promise.resolve(value)),
      addInstallationEnvironment: vi.fn(() => Promise.resolve(value)),
    };
    render(
      <I18nProvider>
        <InstallationEnvironmentPanel tenant={tenant} installationId="i1" nodes={nodes} editable={editable} client={client} />
      </I18nProvider>,
    );
    return client;
  };

  it('shows what counts, how sure it is, and what says otherwise', async () => {
    show(view);
    const row = (await screen.findByRole('rowheader')).closest('tr') as HTMLElement;
    expect(within(row).getByText('Conflicting')).toBeTruthy();
    expect(within(row).getByText('Other data say: 15.4 (Entered by hand).')).toBeTruthy();
    expect(within(row).getByText('Source Inventory')).toBeTruthy();
    expect(screen.getByText('Nothing known about: Windows Server.')).toBeTruthy();
    expect(screen.getByText('PostgreSQL: nothing known on the servers srv-02.')).toBeTruthy();
  });

  it('records a declaration for one server', async () => {
    const client = show(view);
    fireEvent.click(await screen.findByText('Enter by hand', { selector: 'summary' }));
    const form = screen.getByRole('button', { name: 'Enter by hand' }).closest('form') as HTMLElement;
    fireEvent.change(within(form).getByLabelText('Component'), { target: { value: 'windows' } });
    fireEvent.change(within(form).getByLabelText('Where'), { target: { value: 'n1' } });
    fireEvent.change(within(form).getByLabelText('Version'), { target: { value: ' 10.0.20348 ' } });
    fireEvent.submit(form);
    await waitFor(() =>
      expect(client.addInstallationEnvironment).toHaveBeenCalledWith('t1', 'i1', [
        { componentKey: 'windows', nodeId: 'n1', value: '10.0.20348', absent: false, observedAt: null },
      ]),
    );
    expect(await screen.findByText('Recorded.')).toBeTruthy();
  });

  it('leads to the settings when nothing is defined yet, and offers no form', async () => {
    show({ ...view, items: [], unknown: [], incomplete: [], history: [] });
    expect((await screen.findByRole('link', { name: 'Open the settings' })).getAttribute('href')).toBe('/settings/environment');
    expect(screen.queryByRole('button')).toBeNull();
  });
});

describe('InstallationLinksPanel', () => {
  const installation = { id: 'i1', externalId: 'inst-1', customerId: 'c1' } as Installation;
  const links = {
    uses: [
      {
        id: 'l1',
        usesInstallationId: 'i2',
        externalId: 'auth-1',
        productId: 'p2',
        productName: 'Auth',
        decommissioned: false,
        createdAt: '2026-12-01T00:00:00Z',
      },
      { id: 'l2', usesInstallationId: null, externalId: null, productId: null, productName: null, decommissioned: false, createdAt: '2026-12-01T00:00:00Z' },
    ],
    usedBy: [],
    dependencyCycle: true,
  };
  it('names what may be seen, says that the rest is hidden, and adds another installation of the same customer', async () => {
    const client: InstallationLinksClient = {
      getInstallationLinks: vi.fn(() => Promise.resolve(links)),
      addInstallationLink: vi.fn(() => Promise.resolve(links)),
      removeInstallationLink: vi.fn(() => Promise.resolve(links)),
      listInstallations: vi.fn(() =>
        Promise.resolve({
          items: [
            installation,
            { id: 'i2', externalId: 'auth-1', productName: 'Auth' },
            { id: 'i3', externalId: 'db-1', productName: 'Store' },
          ] as Installation[],
          page: { total: 3, nextCursor: null },
        }),
      ),
    };
    render(
      <I18nProvider>
        <InstallationLinksPanel tenant={tenant} installation={installation} editable client={client} />
      </I18nProvider>,
    );
    expect((await screen.findByRole('link', { name: 'auth-1' })).getAttribute('href')).toBe('/installations/i2');
    expect(screen.getByText('an installation of a product you do not have access to')).toBeTruthy();
    expect(screen.getByText(/need one another in a circle/)).toBeTruthy();
    const pick = await screen.findByLabelText('Installation it uses');
    expect(
      within(pick)
        .getAllByRole('option')
        .map((o) => o.textContent),
    ).toEqual(['Choose an installation', 'db-1 (Store)']);
    fireEvent.change(pick, { target: { value: 'i3' } });
    fireEvent.click(screen.getByRole('button', { name: 'Add a link' }));
    await waitFor(() => expect(client.addInstallationLink).toHaveBeenCalledWith('t1', 'i1', 'i3'));
  });
});
