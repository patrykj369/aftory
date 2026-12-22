// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Advisory monitoring (PSCP-090, docs/68): the installation's advisory sources and their health, this organisation's
// matches of advisories against its current SBOMs, and the review of candidates. A match is not an assessment; matched
// and confirmed ones reach the Finding Registry as scanner "aftory-advisories". The server decides every state here.
import { api } from './client';

export type SourceHealth = 'off' | 'pending' | 'ok' | 'degraded' | 'stale' | 'failing';
export type MatchState = 'matched' | 'candidate' | 'confirmed' | 'dismissed' | 'resolved';

export interface SyncRun {
  startedAt: string;
  finishedAt: string | null;
  outcome: 'succeeded' | 'partial' | 'rate_limited' | 'failed' | null;
  listed: number;
  new: number;
  revised: number;
  unchanged: number;
  withdrawn: number;
  rejected: number;
  error: string | null;
}

export interface AdvisorySource {
  id: string;
  kind: 'osv_feed' | 'osv_mirror' | 'nvd_feed' | 'msrc_api' | 'kev_catalog';
  ecosystem: string | null;
  health: SourceHealth;
  lastAttemptAt: string | null;
  lastSuccessAt: string | null;
  nextAttemptAt: string | null;
  consecutiveFailures: number;
  lastError: string | null;
  newestModifiedAt: string | null;
  records: number;
  lastRun: SyncRun | null;
}

export interface Monitoring {
  sources: AdvisorySource[];
  feedConfigured: boolean;
  mirrorConfigured: boolean;
  correlation: { lastRunAt: string | null; lastFullAt: string | null; fullRequested: boolean; pendingJob: string | null };
  counts: Record<MatchState, number>;
  coverage: { releases: number; releasesWithSbom: number; components: number; compared: number; products: number; listOnly: number; notMonitored: number };
  /** The products the operator follows in NVD and MSRC, as CPE names them: vendor:product. */
  products: string[];
}

export interface Advisory {
  id: string;
  identifier: string;
  aliases: string[];
  summary: string | null;
  severity: 'critical' | 'high' | 'medium' | 'low' | 'unknown';
  cvssScore: number | null;
  cvssVector: string | null;
  url: string | null;
  publishedAt: string | null;
  modifiedAt: string;
  withdrawnAt: string | null;
  revision: number;
  sourceId: string;
}

export interface AdvisoryMatch {
  id: string;
  state: MatchState;
  reason: string;
  componentKey: string;
  componentName: string;
  componentVersion: string | null;
  ecosystem: string;
  advisoryRevision: number;
  sbomRevisionId: string;
  firstMatchedAt: string;
  changedAt: string;
  evaluatedAt: string;
  reviewedBy: string | null;
  reviewedAt: string | null;
  reviewNote: string | null;
  advisory: Advisory;
  release: { id: string; externalId: string; versionLabel: string; productId: string; productName: string };
}

export interface MatchPage {
  items: AdvisoryMatch[];
  page: { total: number; nextCursor: string | null };
}

export const getMonitoring = (tenantId: string, signal?: AbortSignal) => api<Monitoring>('/advisory-monitoring', { tenantId, signal });

export const listMatches = (tenantId: string, states: MatchState[], signal?: AbortSignal) =>
  api<MatchPage>(`/advisory-matches?state=${states.join(',')}&limit=200`, { tenantId, signal });

export const requestCheck = (tenantId: string) => api<undefined>('/advisory-monitoring/check', { method: 'POST', tenantId });

export const reviewMatch = (tenantId: string, match: AdvisoryMatch, decision: 'confirm' | 'dismiss', note: string) =>
  api<AdvisoryMatch>(`/advisory-matches/${encodeURIComponent(match.id)}/review`, {
    method: 'POST',
    tenantId,
    body: { decision, note, advisoryRevision: match.advisoryRevision },
  });

/** Downloads the advisory revision the match was evaluated against, exactly as it was fetched. */
export async function downloadRevision(tenantId: string, match: AdvisoryMatch) {
  const response = await fetch(`/api/v1/advisory-matches/${encodeURIComponent(match.id)}/revisions/${match.advisoryRevision}`, {
    credentials: 'same-origin',
    headers: { 'X-Aftory-Tenant': tenantId },
  });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const url = URL.createObjectURL(await response.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = `${match.advisory.identifier.replace(/[^A-Za-z0-9._-]/g, '_')}.r${match.advisoryRevision}.json`;
  a.click();
  URL.revokeObjectURL(url);
}
