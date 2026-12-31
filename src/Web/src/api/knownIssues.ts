// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Known issues of the company's own products (docs/114): the register, decisions about releases, who has the fault, and
// what customers said. They never appear among vulnerabilities.
import { api } from './client';
import { saveFile } from './download';
import type { ComponentRange, ComponentRangeInput } from './environment';

export interface KnownIssueContentInput {
  category?: 'regression' | 'performance' | 'integration' | 'functional' | 'migration' | 'data_integrity' | null;
  severity?: 'critical' | 'high' | 'medium' | 'low' | null;
  title?: string | null;
  symptoms?: string | null;
  businessImpact?: string | null;
  workaround?: 'unknown' | 'none' | 'available' | null;
  workaroundText?: string | null;
  componentPurls?: string[] | null;
  relatedIssueIds?: string[] | null;
  conditionNote?: string | null;
  conditions?: ComponentRangeInput[] | null;
}

export interface KnownIssueAssessmentInput {
  releaseId?: string | null;
  revision?: number | null;
  outcome?: 'affected' | 'fixed' | 'not_affected' | 'unknown' | null;
  reason?: string | null;
}

export interface NamedRecord {
  id: string;
  name: string;
}

export interface KnownIssueContent {
  category: 'regression' | 'performance' | 'integration' | 'functional' | 'migration' | 'data_integrity';
  severity: 'critical' | 'high' | 'medium' | 'low';
  title: string;
  symptoms: string;
  businessImpact: string | null;
  workaround: 'unknown' | 'none' | 'available';
  workaroundText: string | null;
  componentPurls: string[];
  conditionNote: string | null;
  conditions: ComponentRange[];
}

export interface KnownIssue {
  id: string;
  externalId: string;
  product: NamedRecord;
  status: 'draft' | 'approved' | 'withdrawn';
  revision: number;
  approvedRevision: number | null;
  changesWaiting: boolean;
  content: KnownIssueContent;
  createdAt: string;
  updatedAt: string;
  withdrawnAt: string | null;
  withdrawnReason: string | null;
}

export interface RelatedKnownIssue {
  id: string;
  externalId: string;
  title: string;
  product: NamedRecord;
  status: 'draft' | 'approved' | 'withdrawn';
  /** Written on this issue; the others are changed on the other one. */
  own: boolean;
  /** Only in a change nobody approved yet. */
  waiting: boolean;
}

export interface KnownIssueReference {
  id: string;
  system: 'jira' | 'azure_devops' | 'other';
  key: string;
  url: string;
  createdAt: string;
}

export interface KnownIssueDetail {
  issue: KnownIssue;
  waiting: KnownIssueContent | null;
  related: RelatedKnownIssue[];
  relatedElsewhere: number;
  references: KnownIssueReference[];
}

export interface KnownIssueAssessment {
  id: string;
  releaseId: string;
  revision: number;
  outcome: 'affected' | 'fixed' | 'not_affected' | 'unknown';
  reason: string;
  status: 'draft' | 'approved' | 'review_required' | 'superseded';
  createdAt: string;
  approvedAt: string | null;
  reviewReason: string | null;
  reviewRequiredAt: string | null;
  supersededAt: string | null;
}

export interface KnownIssueRelease {
  releaseId: string;
  releaseExternalId: string;
  versionLabel: string;
  publishedAt: string | null;
  registeredAt: string;
  counting: KnownIssueAssessment | null;
  draft: KnownIssueAssessment | null;
  latestRevision: number;
  containsComponent: boolean | null;
}

export interface KnownIssueRevision {
  number: number;
  content: KnownIssueContent;
  createdAt: string;
  createdBy: string | null;
  approvedAt: string | null;
  approvedBy: string | null;
}

export interface KnownIssueAssessmentHistory {
  assessment: KnownIssueAssessment;
  versionLabel: string;
  createdBy: string | null;
  approvedBy: string | null;
  reviewRequiredBy: string | null;
}

export interface KnownIssueHistory {
  revisions: KnownIssueRevision[];
  assessments: KnownIssueAssessmentHistory[];
}

export interface KnownIssueCounts {
  installations: Record<string, number>;
  customers: Record<string, number>;
  nodes: Record<string, number>;
}

export interface ListedKnownIssue {
  issue: KnownIssue;
  counts: KnownIssueCounts | null;
  /** The running campaign about it. */
  campaign: { id: string; title: string } | null;
}

export interface KnownIssuePage {
  items: ListedKnownIssue[];
  total: number;
  moreThanListed: boolean;
  nextCursor: string | null;
}

export interface ReleaseName {
  id: string;
  releaseExternalId: string;
  versionLabel: string;
}

export interface KnownIssueInstallation {
  installationId: string;
  installationExternalId: string;
  customer: NamedRecord;
  environment: string;
  group: 'in_scope' | 'possibly_in_scope' | 'insufficient_data' | 'out_of_scope';
  reason: string;
  evidenceState: string;
  gaps: string[];
  releases: ReleaseName[];
  assessmentRevisions: number[];
  observedAt: string | null;
  validUntil: string | null;
  declaredVersions: string[];
  nodesInScope: number;
  inputObservationIds: string[];
  conditions: KnownIssueConditionResult[];
}

export interface KnownIssueConditionResult {
  condition: ComponentRange;
  result: 'met' | 'not_met' | 'undecided';
  gap:
    | 'none'
    | 'missing'
    | 'expired'
    | 'source_not_trusted'
    | 'sources_disagree'
    | 'declared_only'
    | 'not_comparable'
    | 'component_removed'
    | 'role_unknown'
    | 'requirements_incomplete'
    | 'not_linked'
    | 'dependency_unconfirmed'
    | 'outside_access';
  dataClass: 'unknown' | 'confirmed' | 'declared' | 'stale' | 'conflicting';
  values: string[];
}

export interface KnownIssueImpact {
  issueId: string;
  externalId: string;
  issueRevision: number;
  counts: KnownIssueCounts;
  total: number;
  truncated: boolean;
  items: KnownIssueInstallation[];
  nextCursor: string | null;
  algorithm: string;
  policyRevision: number;
  evaluatedAt: string;
}

export interface InstallationKnownIssue {
  issue: KnownIssue;
  state: KnownIssueInstallation;
}

export interface ReleaseKnownIssue {
  issue: KnownIssue;
  assessment: KnownIssueAssessment;
}

export interface KnownIssueStatementInput {
  installationId?: string | null;
  kind?: 'occurrence_reported' | 'resolution_confirmed' | 'still_occurs' | null;
  statedAt?: string | null;
  source?: string | null;
  note?: string | null;
}

export interface KnownIssueStatement {
  id: string;
  installationId: string;
  installationExternalId: string;
  customerName: string;
  kind: 'occurrence_reported' | 'resolution_confirmed' | 'still_occurs';
  statedAt: string;
  source: string;
  note: string | null;
  recordedAt: string;
  recordedByName: string | null;
}

export interface KnownIssueReview {
  issueId: string;
  issueNumber: string;
  statementId: string;
  installationId: string;
  installationExternalId: string;
  customerName: string;
  statedAt: string;
  releaseIds: string[];
}

export interface KnownIssueStatements {
  confirmed: number;
  stillOccurs: number;
  reported: number;
  items: KnownIssueStatement[];
  toReview: KnownIssueReview[];
}

/** What a campaign, a notice or a comparison is about. */
export interface SubjectRef {
  kind: 'vulnerability' | 'known_issue';
  id: string;
  identifier: string;
  title: string | null;
}

/** The screen of the subject. */
export const subjectHref = (s: SubjectRef) =>
  s.kind === 'known_issue' ? `/known-issues/${s.id}` : `/vulnerabilities?vulnerabilityId=${encodeURIComponent(s.identifier)}`;

export type IssueStatus = KnownIssue['status'];
export type IssueSeverity = KnownIssueContent['severity'];
export type IssueCategory = KnownIssueContent['category'];
export type IssueGroup = KnownIssueInstallation['group'];
export type IssueOutcome = KnownIssueAssessment['outcome'];
export type StatementKind = KnownIssueStatement['kind'];
export type ReferenceSystem = KnownIssueReference['system'];

export const issueStatuses: IssueStatus[] = ['draft', 'approved', 'withdrawn'];
export const issueSeverities: IssueSeverity[] = ['critical', 'high', 'medium', 'low'];
export const issueCategories: IssueCategory[] = ['regression', 'performance', 'integration', 'functional', 'migration', 'data_integrity'];
export const issueGroups: IssueGroup[] = ['in_scope', 'possibly_in_scope', 'insufficient_data', 'out_of_scope'];
export const issueOutcomes: IssueOutcome[] = ['affected', 'fixed', 'not_affected', 'unknown'];
export const statementKinds: StatementKind[] = ['occurrence_reported', 'resolution_confirmed', 'still_occurs'];
export const referenceSystems: ReferenceSystem[] = ['jira', 'azure_devops', 'other'];

export interface IssueFilter {
  productId?: string;
  category?: string;
  severity?: string;
  status?: string;
  q?: string;
}

const query = (parts: Record<string, string | number | null | undefined>) => {
  const set = Object.entries(parts).filter(([, v]) => v !== undefined && v !== null && v !== '');
  return set.length === 0 ? '' : `?${set.map(([k, v]) => `${k}=${encodeURIComponent(String(v))}`).join('&')}`;
};
const at = (id: string) => `/known-issues/${encodeURIComponent(id)}`;
const seen = (revision: number) => ({ 'If-Match': `"${revision}"` });

export const listKnownIssues = (tenantId: string, filter: IssueFilter, cursor?: string | null, signal?: AbortSignal) =>
  api<KnownIssuePage>(`/known-issues${query({ ...filter, cursor })}`, { tenantId, signal });
export const getKnownIssue = (tenantId: string, id: string, signal?: AbortSignal) => api<KnownIssueDetail>(at(id), { tenantId, signal });
export const createKnownIssue = (tenantId: string, body: { productId: string; externalId: string; content: KnownIssueContentInput }) =>
  api<{ id: string }>('/known-issues', { method: 'POST', body, tenantId });
export const reviseKnownIssue = (tenantId: string, id: string, revision: number, body: KnownIssueContentInput) =>
  api<KnownIssue>(at(id), { method: 'PUT', body, tenantId, headers: seen(revision) });
export const approveKnownIssue = (tenantId: string, id: string, revision: number) =>
  api<KnownIssue>(`${at(id)}/approve`, { method: 'POST', tenantId, headers: seen(revision) });
export const withdrawKnownIssue = (tenantId: string, id: string, reason: string) =>
  api<KnownIssue>(`${at(id)}/withdraw`, { method: 'POST', body: { reason }, tenantId });

export const listIssueReleases = (tenantId: string, id: string, signal?: AbortSignal) =>
  api<{ items: KnownIssueRelease[] }>(`${at(id)}/releases`, { tenantId, signal });
export const assessIssueReleases = (tenantId: string, id: string, items: KnownIssueAssessmentInput[], approve: boolean, issueRevision: number) =>
  api<{ items: KnownIssueAssessment[] }>(`${at(id)}/assessments`, { method: 'PUT', body: { items, approve, ...(approve && { issueRevision }) }, tenantId });
export const approveIssueAssessments = (tenantId: string, id: string, items: { releaseId: string; revision: number }[]) =>
  api<{ items: KnownIssueAssessment[] }>(`${at(id)}/assessments/approve`, { method: 'POST', body: { items }, tenantId });
export const reviewIssueAssessment = (tenantId: string, id: string, body: { releaseId: string; revision: number; reason: string }) =>
  api<KnownIssueAssessment>(`${at(id)}/assessments/review`, { method: 'POST', body, tenantId });

export const getIssueImpact = (tenantId: string, id: string, filter: { customerId?: string; group?: string }, cursor?: string | null, signal?: AbortSignal) =>
  api<KnownIssueImpact>(`${at(id)}/impact${query({ ...filter, cursor })}`, { tenantId, signal });
export const downloadIssueImpact = (tenantId: string, id: string, filter: { customerId?: string; group?: string }) =>
  saveFile(`/api/v1${at(id)}/impact/export${query(filter)}`, tenantId, 'known-issue-installations.csv');
export const getIssueHistory = (tenantId: string, id: string, signal?: AbortSignal) => api<KnownIssueHistory>(`${at(id)}/history`, { tenantId, signal });

export const listIssueStatements = (tenantId: string, id: string, signal?: AbortSignal) =>
  api<KnownIssueStatements>(`${at(id)}/statements`, { tenantId, signal });
export const addIssueStatement = (tenantId: string, id: string, body: KnownIssueStatementInput) =>
  api<{ id: string }>(`${at(id)}/statements`, { method: 'POST', body, tenantId });
export const addIssueReference = (tenantId: string, id: string, body: { system: ReferenceSystem; key: string; url: string }) =>
  api<KnownIssueReference>(`${at(id)}/references`, { method: 'POST', body, tenantId });
export const removeIssueReference = (tenantId: string, id: string, referenceId: string) =>
  api<undefined>(`${at(id)}/references/${encodeURIComponent(referenceId)}`, { method: 'DELETE', tenantId });

export const listInstallationIssues = (tenantId: string, installationId: string, signal?: AbortSignal) =>
  api<{ items: InstallationKnownIssue[] }>(`/installations/${encodeURIComponent(installationId)}/known-issues`, { tenantId, signal });
export const listReleaseIssues = (tenantId: string, releaseId: string, signal?: AbortSignal) =>
  api<{ items: ReleaseKnownIssue[] }>(`/releases/${encodeURIComponent(releaseId)}/known-issues`, { tenantId, signal });
