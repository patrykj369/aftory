// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Continuous fleet evaluation (PSCP-047, docs/43): freshness, consistency, rollout and rollback. Computed by the server at read
// time; the UI only shows its states and reasons.
import { api } from './client';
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
  nodes: { nodeId: string; nodeExternalId: string; freshness: Freshness; release: FleetReleaseRef | null; supportState: SupportState; updateState: UpdateState }[];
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
