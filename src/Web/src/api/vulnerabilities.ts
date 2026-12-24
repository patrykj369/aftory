// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Every vulnerability the organisation knows about, counted per release (PSCP-119).
import { api } from './client';
import type { ExploitSources, Exploitation } from './exploitData';
import type { Severity } from './findings';

export type VulnerabilityFilter = 'all' | 'to_assess' | 'affected';

/** Another identifier a source links by an alias (PSCP-120). Nothing is merged: its assessments count only under its own name. */
export interface LinkedVulnerability {
  vulnerabilityId: string;
  assessedReleases: number;
}

export interface KnownVulnerability {
  vulnerabilityId: string;
  /** Null when no scanner reported it and a person only assessed it. */
  severity: Severity | null;
  products: { id: string; name: string }[];
  /** Releases it is reported or assessed for: the four counts below add up to it. */
  releases: number;
  toAssess: number;
  affected: number;
  fixed: number;
  notAffected: number;
  lastReportedAt: string | null;
  exploitation: Exploitation | null;
  openCampaigns: { id: string; name: string }[];
  linked?: LinkedVulnerability[];
}

export interface KnownVulnerabilities {
  items: KnownVulnerability[];
  page: { total: number; nextCursor: string | null };
  all: number;
  toAssess: number;
  exploitSources: ExploitSources;
}

export function listVulnerabilities(
  tenantId: string,
  ask: { filter: VulnerabilityFilter; productId?: string; q?: string },
  cursor: string | null,
  signal?: AbortSignal,
) {
  const query = new URLSearchParams({ filter: ask.filter, limit: '50' });
  if (ask.productId) query.set('productId', ask.productId);
  if (ask.q) query.set('q', ask.q);
  if (cursor) query.set('cursor', cursor);
  return api<KnownVulnerabilities>(`/vulnerabilities?${query.toString()}`, { tenantId, signal });
}
