// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Every vulnerability the organisation knows about, counted per release (PSCP-119).
import { api } from './client';
import type { ExploitSources, Exploitation } from './exploitData';
import type { Severity } from './findings';

export type VulnerabilityFilter = 'all' | 'to_assess' | 'affected';

/** Another identifier a source links by an alias (PSCP-120). Its assessments count here only once a person confirmed it (PSCP-121). */
export interface LinkedVulnerability {
  vulnerabilityId: string;
  assessedReleases: number;
  confirmed?: boolean;
}

/** One confirmation that two identifiers are the same vulnerability, in force or revoked. */
export interface IdentityConfirmation {
  id: string;
  vulnerabilityId: string;
  primaryId: string;
  reason: string;
  confirmedAt: string;
  confirmedBy: string | null;
  revokedAt: string | null;
  revokedBy: string | null;
  revocationReason: string | null;
}

export interface VulnerabilityIdentity {
  vulnerabilityId: string;
  /** The identifier everything is counted under. */
  primaryId: string;
  identifiers: string[];
  /** Linked by a source and confirmed by nobody; releases with different decisions become unknown after a confirmation. */
  candidates: { vulnerabilityId: string; differingReleases: number }[];
  confirmations: IdentityConfirmation[];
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

export const vulnerabilitySorts = ['work', 'severity', 'identifier', 'last_reported'] as const;
export type VulnerabilitySort = (typeof vulnerabilitySorts)[number];

export interface VulnerabilityQuery {
  filter: VulnerabilityFilter;
  productId?: string;
  /** A part of an identifier or of the name of a component. */
  q?: string;
  severity?: string;
  /** Only those CISA lists as known to be exploited. */
  exploited?: boolean;
  sort?: VulnerabilitySort;
  desc?: boolean;
}

export function listVulnerabilities(tenantId: string, ask: VulnerabilityQuery, cursor: string | null, signal?: AbortSignal) {
  const query = new URLSearchParams({ filter: ask.filter, limit: '50' });
  if (ask.productId) query.set('productId', ask.productId);
  if (ask.q) query.set('q', ask.q);
  if (ask.severity) query.set('severity', ask.severity);
  if (ask.exploited) query.set('exploited', 'true');
  if (ask.sort && ask.sort !== 'work') query.set('sort', ask.sort);
  if (ask.desc) query.set('desc', 'true');
  if (cursor) query.set('cursor', cursor);
  return api<KnownVulnerabilities>(`/vulnerabilities?${query.toString()}`, { tenantId, signal });
}

const identityPath = (vulnerabilityId: string) => `/vulnerabilities/${encodeURIComponent(vulnerabilityId)}/identity`;

export const getVulnerabilityIdentity = (tenantId: string, vulnerabilityId: string, signal?: AbortSignal) =>
  api<VulnerabilityIdentity>(identityPath(vulnerabilityId), { tenantId, signal });

export const confirmVulnerabilityIdentity = (tenantId: string, vulnerabilityId: string, sameAs: string, reason: string) =>
  api<VulnerabilityIdentity>(identityPath(vulnerabilityId), { method: 'POST', tenantId, body: { sameAs, reason } });

export const revokeVulnerabilityIdentity = (tenantId: string, identityId: string, reason: string) =>
  api<VulnerabilityIdentity>(`/vulnerability-identities/${encodeURIComponent(identityId)}/revoke`, { method: 'POST', tenantId, body: { reason } });
