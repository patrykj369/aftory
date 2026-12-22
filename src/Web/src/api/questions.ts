// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Questions Aftory answers from its own records by fixed rules (PSCP-097, docs/75). Works the same with AI off.
import { api } from './client';

export const questionKeys = [
  'affected_customers',
  'stale_evidence',
  'fleet_backlog',
  'campaign_blockers',
  'release_assessments',
  'installation_state',
  'report_review',
] as const;
export type QuestionKey = (typeof questionKeys)[number];

export const reportKinds = ['campaign_report', 'fleet_report', 'finding_import'] as const;

export const scopeFields = ['productId', 'customerId', 'installationId', 'vulnerabilityId', 'campaignId', 'reportKind', 'reportId'] as const;
export type ScopeField = (typeof scopeFields)[number];
export type QuestionScope = Partial<Record<ScopeField, string>>;

/** What each question needs and may take; the server refuses anything else. */
export const questionFields: Record<QuestionKey, { needs: ScopeField[]; takes: ScopeField[] }> = {
  affected_customers: { needs: [], takes: ['vulnerabilityId', 'productId', 'customerId'] },
  stale_evidence: { needs: [], takes: ['productId', 'customerId', 'installationId'] },
  fleet_backlog: { needs: [], takes: ['productId', 'customerId'] },
  campaign_blockers: { needs: ['campaignId'], takes: [] },
  release_assessments: { needs: ['productId', 'vulnerabilityId'], takes: [] },
  installation_state: { needs: ['installationId', 'vulnerabilityId'], takes: [] },
  report_review: { needs: ['reportKind', 'reportId'], takes: [] },
};

export interface DataRecord {
  kind: string;
  id: string;
  name: string;
}

export type Standing = 'found' | 'undecided' | 'clear';

export interface DataRow {
  ref: string;
  standing: Standing;
  records: DataRecord[];
  cells: Record<string, string | null>;
}

export interface DataAnswer {
  question: QuestionKey;
  outcome: 'found' | 'none' | 'undecided' | 'no_data';
  unit: 'installations' | 'nodes' | 'releases' | 'vulnerabilities';
  /** found + undecided + clear always add up to inScope. */
  inScope: number;
  found: number;
  undecided: number;
  clear: number;
  breakdown: Record<string, number>;
  scope: DataRecord[];
  facts: Record<string, string | null>;
  totalRows: number;
  rows: DataRow[];
  limits: { code: string; count: number | null }[];
  algorithm: string;
  policyRevision: number | null;
  asOf: string;
}

const query = (scope: QuestionScope) => {
  const q = new URLSearchParams();
  for (const [k, v] of Object.entries(scope)) if (v) q.set(k, v);
  const s = q.toString();
  return s ? `?${s}` : '';
};

export const answerQuestion = (tenantId: string, question: QuestionKey, scope: QuestionScope, signal?: AbortSignal) =>
  api<DataAnswer>(`/data-questions/${question}${query(scope)}`, { tenantId, signal });

/** The address of a question with its scope, for links from a record's page. */
export const questionHref = (question: QuestionKey, scope: QuestionScope = {}) => {
  const q = query(scope);
  return `/questions?question=${question}${q ? `&${q.slice(1)}` : ''}`;
};
