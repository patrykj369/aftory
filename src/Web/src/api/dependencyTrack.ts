// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Dependency-Track adapter (PSCP-040, FR-071): one allow-listed server per organisation, projects mapped to releases
// only after approval, and every synchronisation recorded. The API key goes to the server and never comes back.
import { api } from './client';

export interface DtConnection {
  id: string;
  baseUrl: string;
  apiKeyHint: string;
  enabled: boolean;
  syncIntervalMinutes: number;
  serverVersion: string | null;
  lastCheckedAt: string | null;
  lastCheckError: string | null;
  updatedAt: string;
}

export interface DtStatus {
  connection: DtConnection | null;
  allowedBaseUrls: string[];
}

export type DtSyncOutcome = 'imported' | 'unchanged' | 'failed';

export interface DtSync {
  id: string;
  startedAt: string;
  finishedAt: string;
  outcome: DtSyncOutcome;
  error: string | null;
  detail: string | null;
  findings: number;
  suppressed: number;
  skipped: number;
  findingImportId: string | null;
  serverVersion: string | null;
  analysedAt: string | null;
}

export type DtMappingStatus = 'proposed' | 'approved' | 'retired';

export interface DtMapping {
  id: string;
  projectUuid: string;
  projectName: string;
  projectVersion: string | null;
  releaseId: string;
  releaseExternalId: string;
  releaseVersionLabel: string;
  productId: string;
  productName: string;
  status: DtMappingStatus;
  proposedAt: string;
  proposedBy: string | null;
  approvedAt: string | null;
  approvedBy: string | null;
  retiredAt: string | null;
  retireReason: string | null;
  lastSyncAt: string | null;
  lastSuccessAt: string | null;
  lastError: string | null;
  lastSync: DtSync | null;
}

export interface DtProject {
  uuid: string;
  name: string;
  version: string | null;
  lastBomImport: string | null;
  lastVulnerabilityAnalysis: string | null;
  mappingId: string | null;
  mappingStatus: DtMappingStatus | null;
  releaseId: string | null;
}

const base = '/integrations/dependency-track';
const mapping = (id: string) => `/dependency-track-mappings/${encodeURIComponent(id)}`;

export const getDependencyTrack = (tenantId: string, signal?: AbortSignal) => api<DtStatus>(base, { tenantId, signal });
export const connectDependencyTrack = (tenantId: string, input: { baseUrl: string; apiKey: string; syncIntervalMinutes?: number }) =>
  api<DtConnection>(base, { method: 'PUT', tenantId, body: input });
export const updateDependencyTrack = (tenantId: string, input: { enabled?: boolean; syncIntervalMinutes?: number }) =>
  api<DtConnection>(base, { method: 'PATCH', tenantId, body: input });
export const listDtProjects = (tenantId: string, page: number, signal?: AbortSignal) =>
  api<{ items: DtProject[]; total: number; page: number }>(`${base}/projects?page=${page}`, { tenantId, signal });
export const listDtMappings = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: DtMapping[] }>(`${base}/mappings`, { tenantId, signal }).then((r) => r.items);
export const proposeDtMapping = (tenantId: string, projectUuid: string, releaseId: string) =>
  api<DtMapping>(`${base}/mappings`, { method: 'POST', tenantId, body: { projectUuid, releaseId } });
export const approveDtMapping = (tenantId: string, id: string) => api<DtMapping>(`${mapping(id)}/approve`, { method: 'POST', tenantId });
export const retireDtMapping = (tenantId: string, id: string, reason: string) =>
  api<DtMapping>(`${mapping(id)}/retire`, { method: 'POST', tenantId, body: { reason } });
export const syncDtMapping = (tenantId: string, id: string) => api<{ jobId: string }>(`${mapping(id)}/sync`, { method: 'POST', tenantId });
export const listDtSyncs = (tenantId: string, id: string, signal?: AbortSignal) =>
  api<{ items: DtSync[] }>(`${mapping(id)}/syncs`, { tenantId, signal }).then((r) => r.items);
