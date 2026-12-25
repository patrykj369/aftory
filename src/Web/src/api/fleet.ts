// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Continuous fleet evaluation (PSCP-047, docs/43): freshness, consistency, rollout and rollback. Computed by the server at read
// time; the UI only shows its states and reasons.
import { api } from './client';
import type { Environment } from './installedBase';
import type { SupportState, UpdateState } from './lifecycle';

export type Freshness = 'fresh' | 'stale' | 'conflict' | 'unverified' | 'missing';
export type Consistency = 'consistent' | 'rollout' | 'divergent' | 'incomplete';
export type FleetReason =
  | 'all_nodes_fresh'
  | 'no_nodes_in_scope'
  | 'node_stale'
  | 'node_missing'
  | 'node_conflict'
  | 'node_unverified'
  | 'single_release'
  | 'nodes_unknown'
  | 'rollout_within_policy'
  | 'mixed_without_policy'
  | 'mixed_outside_policy'
  | 'rollout_deadline_passed'
  | 'rollout_without_deadline'
  | 'no_node_on_recommended';

export interface FleetReleaseRef {
  id: string;
  releaseExternalId: string;
  versionLabel: string;
}

export interface InstallationFleet {
  installationId: string;
  freshness: Freshness;
  consistency: Consistency;
  supportState: SupportState;
  updateState: UpdateState;
  reasons: FleetReason[];
  nodesInScope: number;
  nodesFresh: number;
  releases: { release: FleetReleaseRef; nodes: number }[];
  validUntil: string | null;
  nodes: {
    nodeId: string;
    nodeExternalId: string;
    freshness: Freshness;
    release: FleetReleaseRef | null;
    supportState: SupportState;
    updateState: UpdateState;
  }[];
  changes: { nodeId: string; nodeExternalId: string; from: FleetReleaseRef; to: FleetReleaseRef; kind: 'update' | 'rollback'; at: string }[];
  history: {
    id: string;
    freshness: Freshness;
    consistency: Consistency;
    supportState: SupportState;
    updateState: UpdateState;
    reasons: FleetReason[];
    nodesInScope: number;
    nodesFresh: number;
    lifecyclePolicyRevision: number | null;
    trigger: string;
    evaluatedAt: string;
  }[];
  algorithm: string;
  evidencePolicyRevision: number;
  lifecyclePolicyRevision: number | null;
  evaluatedAt: string;
}

export const getInstallationFleet = (tenantId: string, installationId: string, signal?: AbortSignal) =>
  api<InstallationFleet>(`/installations/${encodeURIComponent(installationId)}/fleet`, { tenantId, signal });

export const installationSorts = ['urgency', 'name', 'customer', 'product'] as const;
export type InstallationSort = (typeof installationSorts)[number];

/** Scope and filters of the list of installations (PSCP-048, PSCP-139, docs/44). Totals always cover the whole scope. */
export interface FleetQuery {
  productId?: string;
  customerId?: string;
  freshness?: Freshness;
  consistency?: Consistency;
  support?: SupportState;
  update?: UpdateState;
  environment?: Environment;
  backlog?: boolean;
  /** A part of the installation's identifier, its customer or its product. */
  q?: string;
  sort?: InstallationSort;
  desc?: boolean;
  limit?: number;
  cursor?: string | null;
}

export interface FleetRow {
  installationId: string;
  installationExternalId: string;
  customer: { id: string; name: string };
  product: { id: string; name: string };
  channel: string | null;
  freshness: Freshness;
  consistency: Consistency;
  supportState: SupportState;
  updateState: UpdateState;
  reasons: FleetReason[];
  nodesInScope: number;
  nodesFresh: number;
  validUntil: string | null;
  lifecyclePolicyRevision: number | null;
  updateDeadline: string | null;
  supportUntil: string | null;
  recommendedRelease: FleetReleaseRef | null;
  environment: Environment;
  /** What the servers verifiably run; empty when nothing is known. */
  releases: { release: FleetReleaseRef; nodes: number }[];
}

export interface AdoptionGroup {
  product: { id: string; name: string };
  channel: string | null;
  installations: number;
  nodesInScope: number;
  nodesKnown: number;
  recommendedRelease: FleetReleaseRef | null;
  updateDeadline: string | null;
  lifecyclePolicyRevision: number | null;
  releases: { release: FleetReleaseRef; nodes: number; installations: number; supportState: SupportState; supportUntil: string | null; recommended: boolean }[];
}

export interface Fleet {
  installations: number;
  truncated: boolean;
  nodesInScope: number;
  nodesFresh: number;
  freshness: Record<Freshness, number>;
  consistency: Record<Consistency, number>;
  supportState: Record<SupportState, number>;
  updateState: Record<UpdateState, number>;
  adoption: AdoptionGroup[];
  /** Installations of the scope that have to move, whatever the filters. */
  backlog: number;
  matching: number;
  items: FleetRow[];
  nextCursor: string | null;
  algorithm: string;
  evidencePolicyRevision: number;
  evaluatedAt: string;
}

export const freshnessStates: Freshness[] = ['fresh', 'stale', 'conflict', 'unverified', 'missing'];
export const consistencyStates: Consistency[] = ['consistent', 'rollout', 'divergent', 'incomplete'];
export const supportStates: SupportState[] = ['supported', 'eol', 'unknown'];
export const updateStates: UpdateState[] = ['current', 'allowed', 'excepted', 'update_due', 'overdue', 'unknown'];

export const getFleet = (tenantId: string, q: FleetQuery, signal?: AbortSignal) => {
  const params = new URLSearchParams();
  for (const [k, v] of Object.entries(q)) if (v !== undefined && v !== null && v !== false) params.set(k, String(v));
  const s = params.toString();
  return api<Fleet>(`/fleet${s ? `?${s}` : ''}`, { tenantId, signal });
};
