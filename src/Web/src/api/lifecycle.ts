// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Release lifecycle (PSCP-046, docs/42): support and end of support per channel, the recommended release, deadlines,
// dated exceptions and revisions. The server evaluates; the UI shows its verdicts and never compares version text.
import { api } from './client';

export type SupportState = 'supported' | 'eol' | 'unknown';
export type UpdateState = 'current' | 'allowed' | 'excepted' | 'update_due' | 'overdue' | 'unknown';
export type LifecycleReason =
  | 'no_policy'
  | 'no_default_channel'
  | 'channel_not_in_policy'
  | 'release_unknown'
  | 'release_not_in_policy'
  | 'support_ended'
  | 'support_ends_within_90_days'
  | 'no_support_end_announced'
  | 'recommended_release'
  | 'allowed_release'
  | 'no_recommended_release'
  | 'exception_active'
  | 'exception_expired'
  | 'before_deadline'
  | 'no_deadline'
  | 'deadline_passed';

export interface PolicyRelease {
  releaseId: string;
  supportUntil: string | null;
}

export interface PolicyChannel {
  name: string;
  isDefault: boolean;
  releases: PolicyRelease[];
  recommendedReleaseId: string | null;
  allowedReleaseIds: string[];
  updateDeadline: string | null;
}

export interface PolicyException {
  installationId: string;
  releaseId: string;
  until: string;
  reason: string;
}

export interface LifecyclePolicy {
  id: string;
  productId: string;
  revision: number;
  effectiveFrom: string;
  inEffect: boolean;
  channels: PolicyChannel[];
  exceptions: PolicyException[];
  note: string | null;
  createdAt: string;
  approvedBy: string | null;
}

export interface PolicyView {
  inEffect: LifecyclePolicy | null;
  latestRevision: number;
  revisions: LifecyclePolicy[];
  evaluatedAt: string;
}

export interface PolicyInput {
  effectiveFrom?: string;
  channels: PolicyChannel[];
  exceptions: PolicyException[];
  note?: string;
}

export interface Verdict {
  channel: string | null;
  supportState: SupportState;
  updateState: UpdateState;
  reasons: LifecycleReason[];
  policyRevision: number | null;
  supportUntil: string | null;
  recommendedReleaseId: string | null;
  updateDeadline: string | null;
  exceptionUntil: string | null;
}

export interface ReleaseRef {
  id: string;
  releaseExternalId: string;
  versionLabel: string;
}

export interface ProductLifecycle {
  productId: string;
  policyRevision: number | null;
  channels: string[];
  releases: { release: ReleaseRef; channels: Verdict[] }[];
  evaluatedAt: string;
}

export interface InstallationLifecycle {
  installationId: string;
  productId: string;
  channel: string | null;
  supportState: SupportState;
  updateState: UpdateState;
  policyRevision: number | null;
  nodes: { nodeId: string; nodeExternalId: string; evidenceState: string; release: ReleaseRef | null; verdict: Verdict }[];
  evaluatedAt: string;
}

const enc = encodeURIComponent;

export const getLifecyclePolicy = (tenantId: string, productId: string, signal?: AbortSignal) =>
  api<PolicyView>(`/products/${enc(productId)}/lifecycle-policy`, { tenantId, signal });

/** Saving is the approval; basedOn is the latest revision the editor started from (0 when there is none). */
export const reviseLifecyclePolicy = (tenantId: string, productId: string, basedOn: number, input: PolicyInput) =>
  api<LifecyclePolicy>(`/products/${enc(productId)}/lifecycle-policy`, {
    method: 'PUT',
    tenantId,
    body: input,
    headers: { 'If-Match': `"${basedOn}"` },
  });

export const getProductLifecycle = (tenantId: string, productId: string, signal?: AbortSignal) =>
  api<ProductLifecycle>(`/products/${enc(productId)}/lifecycle`, { tenantId, signal });

export const getInstallationLifecycle = (tenantId: string, installationId: string, signal?: AbortSignal) =>
  api<InstallationLifecycle>(`/installations/${enc(installationId)}/lifecycle`, { tenantId, signal });

export const setInstallationChannel = (tenantId: string, installationId: string, channel: string) =>
  api<{ id: string; channel: string | null }>(`/installations/${enc(installationId)}`, { method: 'PATCH', tenantId, body: { channel } });
