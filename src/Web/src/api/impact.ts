// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Impact of one vulnerability across installations and the evidence trail behind every result (PSCP-025).
import { api } from './client';
import type { ExploitSources, Exploitation } from './exploitData';
import type { InstallationState, LibraryUse, LibraryUseState, LibraryUseSummary, TopologyState } from './installedBase';
import type { Observation } from './sources';
import type { LinkedVulnerability } from './vulnerabilities';

export interface ExposureRow {
  installationId: string;
  installationExternalId: string;
  customer: { id: string; name: string };
  product: { id: string; name: string };
  environment: 'production' | 'staging' | 'test' | 'other';
  state: InstallationState;
  reason: string;
  validUntil: string | null;
  nodesInScope: number;
  gaps: number;
  topologyState: TopologyState;
  inputObservationIds: string[];
  libraryUse?: LibraryUse | null;
}

/** A part of the scope: installations of products with any record of the vulnerability, or the rest. */
export interface ExposurePart {
  scope: number;
  totals: Partial<Record<InstallationState, number>>;
  products: { id: string; name: string }[];
}

export interface ExposurePage {
  vulnerabilityId: string;
  scope: number;
  truncated: boolean;
  totals: Partial<Record<InstallationState, number>>;
  concerned: ExposurePart;
  /** Nothing is recorded for their products, which does not mean they are safe. */
  others: ExposurePart;
  items: ExposureRow[];
  page: { total: number; nextCursor: string | null };
  algorithm: string;
  policyRevision: number;
  evaluatedAt: string;
  /** KEV and EPSS of the vulnerability and the files they come from (PSCP-083); never part of the state. */
  exploitation?: Exploitation | null;
  exploitSources?: ExploitSources;
  linked?: LinkedVulnerability[];
  libraryUse?: LibraryUseSummary;
}

export interface ExposureFilter {
  vulnerabilityId: string;
  productId?: string | null;
  customerId?: string | null;
  state?: InstallationState | null;
  /** Only installations of products with a record of the vulnerability, or only the others; without it, all. */
  concerned?: boolean | null;
  /** Only installations where the vulnerable library was seen loaded, was not, or nobody can tell. */
  libraryUse?: LibraryUseState | null;
}

/** Decided states and states that still lack information; the impact view keeps both in sight (FR-034). */
export const decidedStates: InstallationState[] = ['affected', 'fixed', 'not_affected'];
export const undecidedStates: InstallationState[] = ['conflict', 'partial', 'unknown', 'stale', 'pending'];

const query = (filter: ExposureFilter, extra: Record<string, string | null> = {}) => {
  const q = new URLSearchParams();
  for (const [k, v] of Object.entries({ ...filter, ...extra })) if (v || v === false) q.set(k, String(v));
  return `?${q.toString()}`;
};

export const listExposures = (tenantId: string, filter: ExposureFilter, cursor: string | null, signal?: AbortSignal) =>
  api<ExposurePage>(`/exposures${query(filter, { cursor, limit: '50' })}`, { tenantId, signal });

/** Saves the CSV with the rows of the scope and state filter; it always holds the products without a record too. */
export async function downloadExposures(tenantId: string, filter: ExposureFilter) {
  const response = await fetch(`/api/v1/exposures/export${query({ ...filter, concerned: null })}`, {
    credentials: 'same-origin',
    headers: { 'X-Aftory-Tenant': tenantId },
  });
  if (!response.ok) throw new Error(`Download failed (${response.status})`);
  const url = URL.createObjectURL(await response.blob());
  const a = document.createElement('a');
  a.href = url;
  a.download = `exposure-${filter.vulnerabilityId.replace(/[^A-Za-z0-9-]/g, '_')}.csv`;
  a.click();
  URL.revokeObjectURL(url);
}

export interface EvidenceDetail {
  observation: Observation;
  source: { id: string; name: string; type: string; status: string };
}

export const getEvidence = (tenantId: string, evidenceId: string, signal?: AbortSignal) =>
  api<EvidenceDetail>(`/evidence/${encodeURIComponent(evidenceId)}`, { tenantId, signal });
