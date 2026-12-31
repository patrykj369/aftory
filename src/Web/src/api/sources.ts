// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Evidence sources (PSCP-020, FR-040): who may send observations, about which nodes, of which kinds, and the
// tenant's evidence policy. A new source is trusted with nothing until an administrator scopes and activates it.
import { api } from './client';

export type SourceType = 'collector' | 'pipeline' | 'monitoring' | 'other';
export const sourceTypes: SourceType[] = ['collector', 'pipeline', 'monitoring', 'other'];
export type SourceStatus = 'pending' | 'active' | 'suspended' | 'revoked';
/** Source kinds. 'installed-base' is not evidence: it lets a CRM, ITSM or CMDB send the installed-base CSV files (PSCP-064). */
export type EvidenceKind = 'runtime' | 'offline-runtime' | 'pipeline' | 'download' | 'manual' | 'change' | 'installed-base' | 'environment';
export const evidenceKinds: EvidenceKind[] = ['runtime', 'offline-runtime', 'pipeline', 'download', 'manual', 'change', 'installed-base', 'environment'];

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
  /** Imports this source sends are committed at once when the preview has no errors (PSCP-064). */
  applyInstalledBase: boolean;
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
  applyInstalledBase?: boolean;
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
  /** Whether offline reports signed by a registered key count as runtime evidence (PSCP-062). Off by default. */
  signedOfflineReports: boolean;
}

export type EvidencePolicyInput = Omit<EvidencePolicy, 'revision' | 'createdAt' | 'isDefault'>;

const src = (id: string) => `/sources/${encodeURIComponent(id)}`;

export const listSources = (tenantId: string, signal?: AbortSignal) => api<{ items: Source[] }>('/sources', { tenantId, signal }).then((r) => r.items);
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
  'node_unknown' | 'identity_mismatch' | 'node_decommissioned' | 'observed_in_future' | 'process_start_after_observation' | 'method_not_in_policy';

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
  /** Set on the accepted copy a recheck stored; points at the quarantined original (PSCP-043). */
  recheckOf: string | null;
  /** Quarantined only for configuration reasons an administrator can fix, so it can be checked again. */
  recheckable: boolean;
  /** The key whose signature verified this offline report (PSCP-062); null for events sent with a credential. */
  offlineKeyId: string | null;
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
  | 'offline_signature_verified'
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

// Integration status (PSCP-043, FR-074, docs/40): computed on the server from stored facts.
export type SourceHealthState =
  'not_activated' | 'suspended' | 'revoked' | 'awaiting_first_contact' | 'awaiting_first_event' | 'quarantining' | 'silent' | 'degraded' | 'healthy';
export type OnboardingStepName = 'kinds' | 'scope' | 'activated' | 'credential' | 'first_contact' | 'first_event' | 'first_accepted';

export interface SourceHealth {
  sourceId: string;
  name: string;
  type: SourceType;
  status: SourceStatus;
  state: SourceHealthState;
  onboarding: { step: OnboardingStepName; done: boolean }[];
  lastContactAt: string | null;
  lastAcceptedAt: string | null;
  lastQuarantinedAt: string | null;
  lastQuarantineReasons: QuarantineReason[];
  accepted: number;
  quarantined: number;
  lastDenial: { at: string; reason: string } | null;
}

export type SyncHealthState = 'never_synced' | 'healthy' | 'retrying' | 'needs_action' | 'disabled';

export interface SyncHealth {
  mappingId: string;
  releaseId: string;
  projectName: string;
  state: SyncHealthState;
  lastSyncAt: string | null;
  lastSuccessAt: string | null;
  lastError: string | null;
  consecutiveFailures: number;
  nextAttemptAt: string | null;
}

export interface IntegrationStatus {
  evaluatedAt: string;
  windowHours: number;
  sources: SourceHealth[];
  dependencyTrack: { enabled: boolean; baseUrl: string; syncIntervalMinutes: number; mappings: SyncHealth[] } | null;
}

export interface RecheckResult {
  outcome: 'accepted' | 'already_accepted' | 'still_quarantined';
  reasons: QuarantineReason[];
  copy: Observation | null;
}

export const getIntegrationStatus = (tenantId: string, signal?: AbortSignal) => api<IntegrationStatus>('/integrations/status', { tenantId, signal });
export const getSourceHealth = (tenantId: string, id: string, signal?: AbortSignal) => api<SourceHealth>(`${src(id)}/health`, { tenantId, signal });
export const recheckObservation = (tenantId: string, observationId: string) =>
  api<RecheckResult>(`/observations/${encodeURIComponent(observationId)}/recheck`, { method: 'POST', tenantId });

/** Health states that need someone, as the overview lists them; the others are fine or waiting on the integration. */
export const healthClass: Record<SourceHealthState, string> = {
  healthy: 'status status-ok',
  awaiting_first_event: 'status status-unknown',
  awaiting_first_contact: 'status status-review',
  not_activated: 'status status-review',
  degraded: 'status status-review',
  quarantining: 'status status-review',
  silent: 'status status-review',
  suspended: 'status status-unknown',
  revoked: 'status status-unknown',
};
