// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Summaries of reports, proposed remediation steps and material for CRA reports (PSCP-098, docs/76). All worked out by
// rules on the server, so they are the same with AI off; reading them changes nothing.
import { api } from './client';
import type { DataRecord, DataRow } from './questions';
import type { LinkedVulnerability } from './vulnerabilities';

export const summarySubjects = ['campaign_report', 'fleet_report', 'vulnerability', 'evidence_gaps'] as const;
export type SummarySubject = (typeof summarySubjects)[number];

export const audiences = ['management', 'operator', 'technical'] as const;
export type Audience = (typeof audiences)[number];

export interface SummaryScope {
  subject: SummarySubject;
  reportId?: string;
  vulnerabilityId?: string;
  productId?: string;
  customerId?: string;
}

export interface SummaryFact {
  id: string;
  code: string;
  values: Record<string, string>;
}

export interface ReportBrief {
  subject: SummarySubject;
  audience: Audience;
  outcome: 'found' | 'none' | 'undecided' | 'no_data';
  unit: 'installations' | 'nodes' | 'releases' | 'vulnerabilities';
  /** found + undecided + settled always add up to inScope. */
  inScope: number;
  found: number;
  undecided: number;
  settled: number;
  scope: DataRecord[];
  facts: SummaryFact[];
  rows: DataRow[];
  totalRows: number;
  limits: { code: string; count: number | null }[];
  algorithm: string;
  policyRevision: number | null;
  asOf: string;
  /** From a stored report: its numbers never change. Otherwise the state when it was read. */
  snapshot: boolean;
  sha256: string | null;
}

export interface AdviceStep {
  action: string;
  reasons: string[];
  count: number | null;
  unit: string | null;
  records: DataRecord[];
  total: number;
}

export interface RemediationAdvice {
  scope: DataRecord[];
  inScope: number;
  affected: number;
  undecided: number;
  settled: number;
  steps: AdviceStep[];
  limits: { code: string; count: number | null }[];
  algorithm: string;
  policyRevision: number | null;
  asOf: string;
}

export const craStages = ['early_warning', 'notification', 'final_report'] as const;
export type CraReportStage = (typeof craStages)[number];

export interface CraMaterialField {
  key: string;
  state: 'recorded' | 'missing' | 'by_person';
  values: string[];
  record: DataRecord | null;
  /** Releases that may belong here but have no approved decision yet (PSCP-122). */
  toCheck?: string[] | null;
}

export interface CraMaterial {
  caseId: string;
  stage: CraReportStage;
  kind: 'vulnerability' | 'severe_incident';
  vulnerabilityId: string | null;
  fields: CraMaterialField[];
  /** Other identifiers a source links by an alias (PSCP-120); null for an incident. */
  linked?: LinkedVulnerability[] | null;
  guide: string;
  asOf: string;
}

const enc = encodeURIComponent;
const fields = ['reportId', 'vulnerabilityId', 'productId', 'customerId'] as const;

const query = (scope: SummaryScope, audience?: Audience) => {
  const q = new URLSearchParams();
  if (audience) q.set('audience', audience);
  for (const f of fields) {
    const v = scope[f];
    if (v) q.set(f, v);
  }
  return q.toString();
};

export const getReportBrief = (tenantId: string, scope: SummaryScope, audience: Audience, signal?: AbortSignal) =>
  api<ReportBrief>(`/report-briefs/${scope.subject}?${query(scope, audience)}`, { tenantId, signal });

export const getCampaignAdvice = (tenantId: string, campaignId: string, signal?: AbortSignal) =>
  api<RemediationAdvice>(`/campaigns/${enc(campaignId)}/remediation-advice`, { tenantId, signal });

export const getVulnerabilityAdvice = (tenantId: string, vulnerabilityId: string, productId?: string, signal?: AbortSignal) =>
  api<RemediationAdvice>(`/remediation-advice?vulnerabilityId=${enc(vulnerabilityId)}${productId ? `&productId=${enc(productId)}` : ''}`, { tenantId, signal });

export const getCraMaterial = (tenantId: string, caseId: string, stage: CraReportStage, signal?: AbortSignal) =>
  api<CraMaterial>(`/cra-cases/${enc(caseId)}/report-material/${stage}`, { tenantId, signal });

/** The address of a summary, for links from the report or view it is about. */
export const summaryHref = (scope: SummaryScope, audience?: Audience) => {
  const q = query(scope, audience);
  return `/report-summary?subject=${scope.subject}${q ? `&${q}` : ''}`;
};

/** The summary in the address, or null when it names none. */
export function readSummary(search: string): { scope: SummaryScope; audience: Audience } | null {
  const q = new URLSearchParams(search);
  const subject = summarySubjects.find((s) => s === q.get('subject'));
  if (!subject) return null;
  const scope: SummaryScope = { subject };
  for (const f of fields) {
    const v = q.get(f);
    if (v) scope[f] = v;
  }
  return { scope, audience: audiences.find((a) => a === q.get('audience')) ?? 'management' };
}
