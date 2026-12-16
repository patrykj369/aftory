// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Jira adapter (PSCP-063, FR-066): one allow-listed Jira per organisation, issues linked to campaign tasks on request,
// statuses read back for display. A ticket's status never closes a task, a campaign or a finding. The token never comes back.
import { api } from './client';

export type JiraDeployment = 'cloud' | 'data_center';
export type JiraStatusCategory = 'to_do' | 'in_progress' | 'done' | 'unknown';

export interface JiraConnection {
  id: string;
  baseUrl: string;
  deployment: JiraDeployment;
  accountEmail: string | null;
  accountName: string | null;
  tokenHint: string;
  projectKey: string;
  issueType: string;
  enabled: boolean;
  syncIntervalMinutes: number;
  serverVersion: string | null;
  lastCheckedAt: string | null;
  lastSyncAt: string | null;
  lastError: string | null;
  retryAt: string | null;
  updatedAt: string;
}

export interface JiraStatus {
  connection: JiraConnection | null;
  allowedBaseUrls: string[];
}

export interface JiraLink {
  id: string;
  taskId: string;
  campaignId: string;
  issueKey: string;
  browseUrl: string;
  createdInJira: boolean;
  linkedAt: string;
  linkedBy: string | null;
  unlinkedAt: string | null;
  unlinkReason: string | null;
  statusName: string | null;
  statusCategory: JiraStatusCategory;
  resolution: string | null;
  issueUpdatedAt: string | null;
  lastSyncAt: string | null;
  lastError: string | null;
  taskStatus: string;
  jiraDoneTaskOpen: boolean;
}

export interface JiraObservation {
  id: string;
  observedAt: string;
  statusName: string | null;
  statusCategory: JiraStatusCategory;
  resolution: string | null;
  issueUpdatedAt: string | null;
  error: string | null;
}

export interface JiraConnectInput {
  baseUrl: string;
  deployment: JiraDeployment;
  accountEmail?: string;
  token: string;
  projectKey: string;
  issueType?: string;
  syncIntervalMinutes?: number;
}

const base = '/integrations/jira';
const task = (id: string) => `/campaign-tasks/${encodeURIComponent(id)}`;
const link = (id: string) => `/jira-links/${encodeURIComponent(id)}`;

export const getJira = (tenantId: string, signal?: AbortSignal) => api<JiraStatus>(base, { tenantId, signal });
export const connectJira = (tenantId: string, input: JiraConnectInput) => api<JiraConnection>(base, { method: 'PUT', tenantId, body: input });
export const updateJira = (tenantId: string, input: { enabled?: boolean; syncIntervalMinutes?: number }) =>
  api<JiraConnection>(base, { method: 'PATCH', tenantId, body: input });
export const syncJira = (tenantId: string) => api<{ jobId: string }>(`${base}/sync`, { method: 'POST', tenantId });
export const listJiraLinks = (tenantId: string, campaignId: string, signal?: AbortSignal) =>
  api<{ items: JiraLink[] }>(`/campaigns/${encodeURIComponent(campaignId)}/jira-links`, { tenantId, signal }).then((r) => r.items);
export const linkJiraIssue = (tenantId: string, taskId: string, issueKey: string) =>
  api<JiraLink>(`${task(taskId)}/jira-link`, { method: 'POST', tenantId, body: { issueKey } });
export const createJiraIssue = (tenantId: string, taskId: string) => api<JiraLink>(`${task(taskId)}/jira-issue`, { method: 'POST', tenantId });
export const unlinkJiraIssue = (tenantId: string, linkId: string, reason: string) =>
  api<JiraLink>(`${link(linkId)}/unlink`, { method: 'POST', tenantId, body: { reason } });
export const getJiraHistory = (tenantId: string, linkId: string, signal?: AbortSignal) =>
  api<{ link: JiraLink; items: JiraObservation[] }>(`${link(linkId)}/history`, { tenantId, signal });
