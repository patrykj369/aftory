// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// SCA findings of a release and the scanner reports they come from (PSCP-014). A finding is what a
// scanner says; it is never an assessment of impact.
import { api } from './client';

export type Severity = 'critical' | 'high' | 'medium' | 'low' | 'unknown' | 'none';
export const severities: Severity[] = ['critical', 'high', 'medium', 'low', 'unknown', 'none'];

/** Report formats the import takes (PSCP-088): Aftory's own findings import v1, or a scanner's own report. */
export type FindingReportFormat = 'aftory' | 'trivy' | 'grype' | 'osv_scanner' | 'sarif';
export const findingReportFormats: FindingReportFormat[] = ['aftory', 'trivy', 'grype', 'osv_scanner', 'sarif'];

export interface FindingImport {
  id: string;
  releaseId: string;
  sourceImportId: string;
  format: FindingReportFormat;
  status: 'queued' | 'accepted' | 'rejected';
  documentSha256: string;
  size: number;
  scanner: { name: string; version: string | null; database: string | null } | null;
  scannedAt: string | null;
  sbomRevisionId: string | null;
  counts: { reported: number; new: number; seenAgain: number; noLongerReported: number; ignored?: number } | null;
  errors: { path: string; message: string }[];
  createdAt: string;
  completedAt: string | null;
  jobId: string;
  jobState: 'queued' | 'running' | 'succeeded' | 'failed' | 'dead_lettered';
  jobError: string | null;
}

export interface Finding {
  id: string;
  vulnerabilityId: string;
  aliases: string[];
  severity: Severity;
  scanner: string;
  component: { name: string; version: string; purl: string | null };
  advisoryUrl: string | null;
  sourceFindingId: string | null;
  firstSeenAt: string;
  lastSeenAt: string;
  notReportedSince: string | null;
  observations: number;
  inCurrentSbom: boolean | null;
}

export interface FindingSummary {
  total: number;
  critical: number;
  high: number;
  medium: number;
  low: number;
  unknown: number;
  none: number;
  notReported: number;
}

export interface FindingPage {
  items: Finding[];
  summary: FindingSummary;
  page: { total: number; nextCursor: string | null };
}

export interface FindingFilter {
  severity?: Severity;
  state?: 'reported' | 'not_reported';
  q?: string;
}

const rel = (releaseId: string) => `/releases/${encodeURIComponent(releaseId)}`;

export const listFindings = (tenantId: string, releaseId: string, filter: FindingFilter, cursor: string | null, signal?: AbortSignal) => {
  const params = new URLSearchParams();
  if (filter.severity) params.set('severity', filter.severity);
  if (filter.state) params.set('state', filter.state);
  if (filter.q) params.set('q', filter.q);
  if (cursor) params.set('cursor', cursor);
  const s = params.toString();
  return api<FindingPage>(`${rel(releaseId)}/findings${s ? `?${s}` : ''}`, { tenantId, signal });
};

export const listFindingImports = (tenantId: string, releaseId: string, signal?: AbortSignal) =>
  api<{ items: FindingImport[] }>(`${rel(releaseId)}/finding-imports`, { tenantId, signal }).then((r) => r.items);

/** Sends the file as it is: the server keeps the exact bytes as the raw reference of every finding and translates a scanner's own report in the worker. */
export const importFindings = (tenantId: string, releaseId: string, file: Blob, format: FindingReportFormat = 'aftory') =>
  api<FindingImport>(`${rel(releaseId)}/finding-imports${format === 'aftory' ? '' : `?format=${format}`}`, {
    method: 'POST',
    tenantId,
    raw: { body: file, contentType: 'application/json' },
  });

/** Fetches the stored original report (with the tenant header a plain link cannot send) and saves it. */
export async function downloadFindingImport(tenantId: string, item: FindingImport) {
  const response = await fetch(`/api/v1/finding-imports/${encodeURIComponent(item.id)}/document`, {
    credentials: 'same-origin',
    headers: { 'X-Aftory-Tenant': tenantId },
  });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const url = URL.createObjectURL(await response.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = `findings-${item.sourceImportId.replace(/[^A-Za-z0-9._-]/g, '_')}.${item.format === 'sarif' ? 'sarif' : 'json'}`;
  a.click();
  URL.revokeObjectURL(url);
}
