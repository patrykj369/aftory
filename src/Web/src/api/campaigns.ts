// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Campaigns: scope with revisions, new installations, target release and tasks (PSCP-030).
import { api } from './client';
import type { ExploitSources, Exploitation } from './exploitData';
import type { ExposureRow } from './impact';
import type { InstallationState } from './installedBase';
import type { SubjectRef } from './knownIssues';

export type CampaignStatus = 'open' | 'verified_closed' | 'closed_with_exceptions' | 'closed_without_scope' | 'reopened';
export type TaskType = 'analysis' | 'contact' | 'update' | 'verification';
export type TaskStatus = 'open' | 'in_progress' | 'done' | 'failed' | 'cancelled';

export const taskTypes: TaskType[] = ['analysis', 'contact', 'update', 'verification'];
export const finalTaskStatuses: TaskStatus[] = ['done', 'failed', 'cancelled'];

export interface Campaign {
  id: string;
  productId: string;
  productName: string;
  /** A vulnerability or a known issue of the product (docs/114 §6). */
  subject: SubjectRef;
  /** Null when the campaign is about a known issue. */
  vulnerabilityId: string | null;
  title: string;
  ownerRef: string;
  targetReleaseId: string | null;
  dueAt: string | null;
  status: CampaignStatus;
  scopeRevision: number;
  createdAt: string;
  updatedAt: string;
}

export interface CampaignSummary {
  campaign: Campaign;
  included: number;
  excluded: number;
  openTasks: number;
  /** KEV and EPSS of the campaign's vulnerability; orders the list only (PSCP-083). */
  exploitation?: Exploitation | null;
}

/** newest: as started; priority: known exploited first, then by EPSS (PSCP-083). */
export type CampaignSort = 'newest' | 'priority';

export interface CampaignList {
  items: CampaignSummary[];
  sort: CampaignSort;
  exploitSources: ExploitSources;
}

export interface CampaignTask {
  id: string;
  campaignId: string;
  installationId: string | null;
  type: TaskType;
  title: string;
  ownerRef: string | null;
  dueAt: string | null;
  status: TaskStatus;
  result: string | null;
  createdAt: string;
  updatedAt: string;
  completedAt: string | null;
  /** The approved plan that created this task (PSCP-033). */
  planId?: string | null;
}

export interface ScopeRow {
  exposure: ExposureRow;
  inclusionReason: 'initial_scope' | 'added_by_user';
  includedInRevision: number;
  includedAt: string;
  /** Where this installation goes, when that is not the target of the campaign (docs/116 §7). */
  targetRelease: { id: string; externalId: string; versionLabel: string } | null;
}

export interface CampaignDetail {
  campaign: Campaign;
  targetRelease: { id: string; externalId: string; versionLabel: string } | null;
  /** The only releases the server accepts as the target: an approved fixed or not affected assessment, newest first. */
  targetCandidates: { id: string; externalId: string; versionLabel: string }[];
  totals: Partial<Record<InstallationState, number>>;
  installations: ScopeRow[];
  excluded: { installationId: string; installationExternalId: string; reason: string | null; excludedAt: string }[];
  newInstallations: ExposureRow[];
  tasks: CampaignTask[];
  algorithm: string;
  policyRevision: number;
  evaluatedAt: string;
  closure: Closure;
  exceptions: CampaignExceptionRecord[];
}

export type ClosureVerdict = 'verified' | 'exception' | 'blocking';

export interface ClosureUnit {
  installationId: string;
  installationExternalId: string;
  state: InstallationState;
  reason: string;
  validUntil: string | null;
  exceptionId: string | null;
  verdict: ClosureVerdict;
}

/** Whether the campaign could close now and as what; reviewRequired: closed, but the evidence no longer supports it. */
export interface Closure {
  result: 'verified_closed' | 'closed_with_exceptions' | 'closed_without_scope' | null;
  reviewRequired: boolean;
  verified: number;
  excepted: number;
  blocking: ClosureUnit[];
  newInstallationIds: string[];
}

export interface CampaignExceptionRecord {
  id: string;
  installationId: string;
  reason: string;
  expiresAt: string;
  inForce: boolean;
  grantedAt: string;
  grantedBy: string | null;
  revokedAt: string | null;
  revocationReason: string | null;
}

export type CommunicationChannel = 'email' | 'phone' | 'ticket' | 'meeting' | 'other';
export const channels: CommunicationChannel[] = ['email', 'phone', 'ticket', 'meeting', 'other'];

export interface Communication {
  id: string;
  installationId: string;
  channel: CommunicationChannel;
  recipientRef: string | null;
  occurredAt: string;
  outcome: string;
  recordedAt: string;
}

export interface StatusEvent {
  id: string;
  status: CampaignStatus;
  previousStatus: CampaignStatus;
  reason: string;
  causes: string[];
  actorId: string | null;
  occurredAt: string;
  units: ClosureUnit[];
}

export interface CampaignInput {
  productId: string;
  /** One of the two. */
  vulnerabilityId?: string;
  knownIssueId?: string;
  ownerRef: string;
  title?: string;
  dueAt?: string;
  targetReleaseId?: string;
}

const enc = encodeURIComponent;

export const listCampaigns = (tenantId: string, signal?: AbortSignal, sort: CampaignSort = 'newest') =>
  api<CampaignList>(sort === 'newest' ? '/campaigns' : `/campaigns?sort=${sort}`, { tenantId, signal });

export const createCampaign = (tenantId: string, input: CampaignInput) => api<CampaignDetail>('/campaigns', { method: 'POST', tenantId, body: input });

export const getCampaign = (tenantId: string, campaignId: string, signal?: AbortSignal) =>
  api<CampaignDetail>(`/campaigns/${enc(campaignId)}`, { tenantId, signal });

/** "" clears dueAt and targetReleaseId. */
export const updateCampaign = (tenantId: string, campaignId: string, changes: { ownerRef?: string; dueAt?: string; targetReleaseId?: string }) =>
  api<CampaignDetail>(`/campaigns/${enc(campaignId)}`, { method: 'PATCH', tenantId, body: changes });

export const changeScope = (
  tenantId: string,
  campaignId: string,
  action: 'include' | 'exclude',
  scopeRevision: number,
  installationIds: string[],
  reason?: string,
) =>
  api<CampaignDetail>(`/campaigns/${enc(campaignId)}/scope/${action}`, {
    method: 'POST',
    tenantId,
    body: { scopeRevision, installationIds, ...(reason ? { reason } : {}) },
  });

/** Where chosen installations go, when that is not the target of the campaign; "" returns them to it. */
export const setInstallationTargets = (tenantId: string, campaignId: string, installationIds: string[], targetReleaseId: string) =>
  api<CampaignDetail>(`/campaigns/${enc(campaignId)}/scope/target`, { method: 'POST', tenantId, body: { installationIds, targetReleaseId } });

export const createTask = (tenantId: string, campaignId: string, input: { type: TaskType; title: string; installationId?: string; ownerRef?: string }) =>
  api<CampaignTask>(`/campaigns/${enc(campaignId)}/tasks`, { method: 'POST', tenantId, body: input });

export const updateTask = (tenantId: string, taskId: string, changes: { status?: TaskStatus; result?: string }) =>
  api<CampaignTask>(`/campaign-tasks/${enc(taskId)}`, { method: 'PATCH', tenantId, body: changes });

export const closeCampaign = (tenantId: string, campaignId: string, reason: string) =>
  api<CampaignDetail>(`/campaigns/${enc(campaignId)}/close`, { method: 'POST', tenantId, body: { reason } });

export const reopenCampaign = (tenantId: string, campaignId: string, reason: string) =>
  api<CampaignDetail>(`/campaigns/${enc(campaignId)}/reopen`, { method: 'POST', tenantId, body: { reason } });

export const statusHistory = (tenantId: string, campaignId: string, signal?: AbortSignal) =>
  api<{ items: StatusEvent[] }>(`/campaigns/${enc(campaignId)}/status-history`, { tenantId, signal });

export const grantException = (tenantId: string, campaignId: string, input: { installationId: string; reason: string; expiresAt: string }) =>
  api<CampaignExceptionRecord>(`/campaigns/${enc(campaignId)}/exceptions`, { method: 'POST', tenantId, body: input });

export const revokeException = (tenantId: string, exceptionId: string, reason: string) =>
  api<CampaignExceptionRecord>(`/campaign-exceptions/${enc(exceptionId)}/revoke`, { method: 'POST', tenantId, body: { reason } });

export const listCommunications = (tenantId: string, campaignId: string, signal?: AbortSignal) =>
  api<{ items: Communication[] }>(`/campaigns/${enc(campaignId)}/communications`, { tenantId, signal });

export const recordCommunication = (
  tenantId: string,
  campaignId: string,
  input: { installationId: string; channel: CommunicationChannel; recipientRef?: string; occurredAt: string; outcome: string },
) => api<Communication>(`/campaigns/${enc(campaignId)}/communications`, { method: 'POST', tenantId, body: input });
