// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Campaigns: scope with revisions, new installations, target release and tasks (PSCP-030).
import { api } from './client';
import type { ExposureRow } from './impact';
import type { InstallationState } from './installedBase';

export type CampaignStatus = 'open' | 'verified_closed' | 'closed_with_exceptions' | 'reopened';
export type TaskType = 'analysis' | 'contact' | 'update' | 'verification';
export type TaskStatus = 'open' | 'in_progress' | 'done' | 'failed' | 'cancelled';

export const taskTypes: TaskType[] = ['analysis', 'contact', 'update', 'verification'];
export const finalTaskStatuses: TaskStatus[] = ['done', 'failed', 'cancelled'];

export interface Campaign {
  id: string;
  productId: string;
  productName: string;
  vulnerabilityId: string;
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
}

export interface CampaignDetail {
  campaign: Campaign;
  targetRelease: { id: string; externalId: string; versionLabel: string } | null;
  totals: Partial<Record<InstallationState, number>>;
  installations: ScopeRow[];
  excluded: { installationId: string; installationExternalId: string; reason: string | null; excludedAt: string }[];
  newInstallations: ExposureRow[];
  tasks: CampaignTask[];
  algorithm: string;
  policyRevision: number;
  evaluatedAt: string;
}

export interface CampaignInput {
  productId: string;
  vulnerabilityId: string;
  ownerRef: string;
  title?: string;
  dueAt?: string;
  targetReleaseId?: string;
}

const enc = encodeURIComponent;

export const listCampaigns = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: CampaignSummary[] }>('/campaigns', { tenantId, signal });

export const createCampaign = (tenantId: string, input: CampaignInput) =>
  api<CampaignDetail>('/campaigns', { method: 'POST', tenantId, body: input });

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

export const createTask = (
  tenantId: string,
  campaignId: string,
  input: { type: TaskType; title: string; installationId?: string; ownerRef?: string },
) => api<CampaignTask>(`/campaigns/${enc(campaignId)}/tasks`, { method: 'POST', tenantId, body: input });

export const updateTask = (tenantId: string, taskId: string, changes: { status?: TaskStatus; result?: string }) =>
  api<CampaignTask>(`/campaign-tasks/${enc(taskId)}`, { method: 'PATCH', tenantId, body: changes });
