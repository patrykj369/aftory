// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Evidence sources (PSCP-020, FR-040): who may send observations, about which nodes, of which kinds, and the
// tenant's evidence policy. A new source is trusted with nothing until an administrator scopes and activates it.
import { api } from './client';

export type SourceType = 'collector' | 'pipeline' | 'monitoring' | 'other';
export const sourceTypes: SourceType[] = ['collector', 'pipeline', 'monitoring', 'other'];
export type SourceStatus = 'pending' | 'active' | 'suspended' | 'revoked';
export type EvidenceKind = 'runtime' | 'offline-runtime' | 'pipeline' | 'download' | 'manual' | 'change';
export const evidenceKinds: EvidenceKind[] = ['runtime', 'offline-runtime', 'pipeline', 'download', 'manual', 'change'];

export interface Source {
  id: string;
  name: string;
  type: SourceType;
  description: string | null;
  status: SourceStatus;
  allowedKinds: EvidenceKind[];
  createdAt: string;
  statusChangedAt: string;
  statusReason: string | null;
  lastSeenAt: string | null;
  trustRevision: number;
  scopeEntries: number;
  usableCredentials: number;
  nodeIdentities: number;
}

export interface SourceCredential {
  id: string;
  prefix: string;
  createdAt: string;
  expiresAt: string | null;
  revokedAt: string | null;
  lastUsedAt: string | null;
  state: 'active' | 'expired' | 'revoked';
}

export interface SourceDetail {
  source: Source;
  scope: { installationId: string; installationExternalId: string; nodeId: string | null; nodeExternalId: string | null }[];
  nodeIdentities: {
    id: string;
    externalRef: string;
    nodeId: string;
    nodeExternalId: string;
    installationId: string;
    installationExternalId: string;
    createdAt: string;
  }[];
  credentials: SourceCredential[];
}

export interface SourceInput {
  name: string;
  type: SourceType;
  description?: string | null;
  allowedKinds: EvidenceKind[];
}

export interface EvidencePolicy {
  revision: number;
  runtimeValidityHours: number;
  futureToleranceSeconds: number;
  conflictWindowMinutes: number;
  runtimeMethods: string[];
  note: string | null;
  createdAt: string | null;
  isDefault: boolean;
}

export type EvidencePolicyInput = Omit<EvidencePolicy, 'revision' | 'createdAt' | 'isDefault'>;

const src = (id: string) => `/sources/${encodeURIComponent(id)}`;

export const listSources = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: Source[] }>('/sources', { tenantId, signal }).then((r) => r.items);
export const getSource = (tenantId: string, id: string, signal?: AbortSignal) => api<SourceDetail>(src(id), { tenantId, signal });
export const createSource = (tenantId: string, input: SourceInput) => api<SourceDetail>('/sources', { method: 'POST', tenantId, body: input });
export const updateSource = (tenantId: string, id: string, input: SourceInput) => api<SourceDetail>(src(id), { method: 'PUT', tenantId, body: input });
export const setSourceScope = (tenantId: string, id: string, installationIds: string[], nodeIds: string[]) =>
  api<SourceDetail>(`${src(id)}/scope`, { method: 'PUT', tenantId, body: { installationIds, nodeIds } });
export const activateSource = (tenantId: string, id: string) => api<SourceDetail>(`${src(id)}/activate`, { method: 'POST', tenantId });
export const suspendSource = (tenantId: string, id: string, reason: string) =>
  api<SourceDetail>(`${src(id)}/suspend`, { method: 'POST', tenantId, body: { reason } });
export const revokeSource = (tenantId: string, id: string, reason: string) =>
  api<SourceDetail>(`${src(id)}/revoke`, { method: 'POST', tenantId, body: { reason } });
export const issueCredential = (tenantId: string, id: string, expiresInDays: number | null) =>
  api<{ credential: SourceCredential; token: string }>(`${src(id)}/credentials`, { method: 'POST', tenantId, body: { expiresInDays } });
export const revokeCredential = (tenantId: string, id: string, credentialId: string) =>
  api<SourceCredential>(`${src(id)}/credentials/${encodeURIComponent(credentialId)}/revoke`, { method: 'POST', tenantId });
export const addNodeIdentity = (tenantId: string, id: string, externalRef: string, nodeId: string) =>
  api<SourceDetail>(`${src(id)}/node-identities`, { method: 'POST', tenantId, body: { externalRef, nodeId } });
export async function removeNodeIdentity(tenantId: string, id: string, mappingId: string) {
  await api<unknown>(`${src(id)}/node-identities/${encodeURIComponent(mappingId)}`, { method: 'DELETE', tenantId });
}

export const getEvidencePolicy = (tenantId: string, signal?: AbortSignal) =>
  api<{ current: EvidencePolicy; history: EvidencePolicy[] }>('/evidence-policy', { tenantId, signal });
export const reviseEvidencePolicy = (tenantId: string, basedOn: number, input: EvidencePolicyInput) =>
  api<EvidencePolicy>('/evidence-policy', { method: 'PUT', tenantId, body: input, headers: { 'If-Match': `"${basedOn}"` } });

// Observations a source sent (PSCP-021): stored append-only, accepted or quarantined with reasons.
export type ObservationValidation = 'pending' | 'accepted' | 'quarantined' | 'rejected';
export type QuarantineReason =
  | 'node_unknown'
  | 'identity_mismatch'
  | 'node_decommissioned'
  | 'observed_in_future'
  | 'process_start_after_observation'
  | 'method_not_in_policy';

export interface Observation {
  id: string;
  eventId: string;
  kind: EvidenceKind;
  installationExternalId: string;
  nodeExternalId: string;
  installationId: string | null;
  nodeId: string | null;
  resolvedVia: 'identity' | 'registry' | null;
  observedAt: string;
  receivedAt: string;
  processStartedAt: string | null;
  method: string | null;
  claimedReleaseExternalId: string | null;
  validation: ObservationValidation;
  validationReasons: QuarantineReason[];
  sourceTrustRevision: number;
  policyRevision: number;
  recognition: Recognition | null;
}

// Release recognition and evidence quality (PSCP-022): which release runs, decided by artifact identity, never by label.
export type EvidenceQuality = 'verified_observation' | 'review_required' | 'unverified' | 'not_evidence';
export type RecognitionReason =
  | 'all_artifacts_match'
  | 'no_release_matches'
  | 'several_releases_match'
  | 'disk_changed_since_startup'
  | 'digest_differs_from_release'
  | 'digest_unreadable'
  | 'claimed_release_differs'
  | 'offline_not_authorised'
  | 'kind_cannot_confirm_runtime';

export interface Recognition {
  algorithm: string;
  status: 'recognised' | 'unknown' | 'ambiguous' | 'not_applicable';
  releaseId: string | null;
  releaseExternalId: string | null;
  releaseVersionLabel: string | null;
  quality: EvidenceQuality;
  reasons: RecognitionReason[];
  flaggedArtifacts: string[];
  recognisedAt: string;
}

export const listObservations = (tenantId: string, id: string, validation: ObservationValidation | null, signal?: AbortSignal) =>
  api<{ items: Observation[] }>(`${src(id)}/observations${validation ? `?validation=${validation}` : ''}`, { tenantId, signal }).then((r) => r.items);
