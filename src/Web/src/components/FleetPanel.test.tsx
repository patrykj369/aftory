// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, render, screen, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { InstallationFleet } from '../api/fleet';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { FleetPanel } from './FleetPanel';

afterEach(cleanup);

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['viewer'] };
const b101 = { id: 'r1', releaseExternalId: 'lab-app-b101', versionLabel: '1.4.1' };
const b102 = { id: 'r2', releaseExternalId: 'lab-app-b102', versionLabel: '1.4.1' };

const must = <T,>(value: T | null | undefined): T => {
  if (value === null || value === undefined) throw new Error('missing element');
  return value;
};

const fleet = (over: Partial<InstallationFleet>): InstallationFleet => ({
  installationId: 'i1',
  freshness: 'fresh',
  consistency: 'consistent',
  supportState: 'unknown',
  updateState: 'unknown',
  reasons: ['all_nodes_fresh', 'single_release'],
  nodesInScope: 2,
  nodesFresh: 2,
  releases: [{ release: b102, nodes: 2 }],
  validUntil: '2026-12-06T10:00:00Z',
  nodes: [],
  changes: [],
  history: [],
  algorithm: 'fleet-v1',
  evidencePolicyRevision: 0,
  lifecyclePolicyRevision: null,
  evaluatedAt: '2026-12-05T10:00:00Z',
  ...over,
});

const show = (value: InstallationFleet, locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <FleetPanel tenant={tenant} installationId="i1" client={{ getInstallationFleet: vi.fn().mockResolvedValue(value) }} />
    </I18nProvider>,
  );

describe('FleetPanel', () => {
  it('names a missing node, keeps the installation incomplete and never shows its release', async () => {
    show(
      fleet({
        freshness: 'missing',
        consistency: 'incomplete',
        reasons: ['node_missing', 'nodes_unknown'],
        nodesFresh: 1,
        releases: [{ release: b102, nodes: 1 }],
        validUntil: null,
        nodes: [
          { nodeId: 'n1', nodeExternalId: 'a1', freshness: 'fresh', release: b102, supportState: 'unknown', updateState: 'unknown' },
          { nodeId: 'n2', nodeExternalId: 'a2', freshness: 'missing', release: null, supportState: 'unknown', updateState: 'unknown' },
        ],
      }),
    );
    const head = must((await screen.findByRole('heading', { name: 'Freshness and consistency' })).parentElement);
    expect(within(head).getByText('Missing')).toBeTruthy();
    expect(within(head).getByText('Incomplete')).toBeTruthy();
    expect(screen.getByText('1 of 2')).toBeTruthy();
    expect(screen.getByText('Some server has no measurement')).toBeTruthy();
    expect(screen.getByText('Until new evidence arrives')).toBeTruthy();
    const a2 = must(screen.getByText('a2').closest('tr'));
    expect(within(a2).getByText('Not known')).toBeTruthy();
    expect(screen.getByText(/say nothing about vulnerabilities/)).toBeTruthy();
  });

  it('marks an unexpected difference and a rollback as the strongest cue', async () => {
    show(
      fleet({
        consistency: 'divergent',
        reasons: ['all_nodes_fresh', 'mixed_without_policy'],
        releases: [
          { release: b102, nodes: 1 },
          { release: b101, nodes: 1 },
        ],
        changes: [{ nodeId: 'n1', nodeExternalId: 'a1', from: b102, to: b101, kind: 'rollback', at: '2026-12-05T09:00:00Z' }],
        history: [
          {
            id: 'h1',
            freshness: 'fresh',
            consistency: 'divergent',
            supportState: 'unknown',
            updateState: 'unknown',
            reasons: [],
            nodesInScope: 2,
            nodesFresh: 2,
            lifecyclePolicyRevision: null,
            trigger: 'sweep',
            evaluatedAt: '2026-12-05T09:30:00Z',
          },
        ],
      }),
      'pl',
    );
    const head = must((await screen.findByRole('heading', { name: 'Świeżość i spójność' })).parentElement);
    expect(within(head).getByText('Różne wersje na serwerach').className).toContain('tag--affected');
    expect(screen.getByText('Różne wydania i brak polityki cyklu życia')).toBeTruthy();
    // Reasons that repeat the state are not listed.
    expect(screen.queryByText('Każdy węzeł ma aktualny dowód')).toBeNull();
    expect(screen.getByText('Wycofanie').className).toContain('tag--affected');
    expect(screen.getByText('Zapisane oceny (1)')).toBeTruthy();
    expect(screen.getByText(/cykliczne sprawdzenie/)).toBeTruthy();
  });
});
