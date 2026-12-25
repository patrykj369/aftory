// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Assessments of a release per vulnerability (PSCP-015, FR-031/032). Every change is a new revision; only an
// approved revision counts, everything else is unknown. Writes name the revision they build on (If-Match).
import { api } from './client';
import type { ExploitSources, Exploitation } from './exploitData';
import type { Severity } from './findings';

export type Outcome = 'affected' | 'fixed' | 'not_affected' | 'unknown';
export const outcomes: Outcome[] = ['affected', 'not_affected', 'fixed', 'unknown'];
/** Closing outcomes need at least one evidence reference (docs/24). */
export const needsEvidence = (o: Outcome) => o === 'fixed' || o === 'not_affected';

export interface Assessment {
  id: string;
  releaseId: string;
  vulnerabilityId: string;
  revision: number;
  outcome: Outcome;
  reason: string;
  evidenceRefs: string[];
  status: 'draft' | 'approved' | 'review_required' | 'superseded';
  sbomRevisionId: string | null;
  createdAt: string;
  approvedAt: string | null;
  approvedBy: string | null;
  reviewReason: 'sbom_changed' | 'finding_not_reported' | null;
  reviewRequiredAt: string | null;
  supersededAt: string | null;
}

export interface AssessmentOverview {
  vulnerabilityId: string;
  /** `disagree`: confirmed identifiers carry different approved assessments, so nothing counts until a new one (PSCP-121). */
  state: 'unassessed' | 'draft' | 'review_required' | 'approved' | 'disagree';
  effectiveOutcome: Outcome;
  findings: { reported: number; notReported: number };
  highestSeverity: Severity | null;
  current: Assessment | null;
  latest: Assessment | null;
  /** KEV and EPSS of the vulnerability; orders the list only (PSCP-083). */
  exploitation?: Exploitation | null;
  /** Other identifiers a source links by an alias, with their approved assessment of this release (PSCP-120). */
  linked?: { vulnerabilityId: string; approved: Assessment | null; confirmed?: boolean }[];
}

export interface AssessmentList {
  items: AssessmentOverview[];
  exploitSources: ExploitSources;
}

export interface AssessmentHistory {
  vulnerabilityId: string;
  latestRevision: number;
  revisions: Assessment[];
}

export interface AssessmentInput {
  outcome: Outcome;
  reason: string;
  evidenceRefs: string[];
}

const path = (releaseId: string, vulnerabilityId: string) => `/releases/${encodeURIComponent(releaseId)}/assessments/${encodeURIComponent(vulnerabilityId)}`;
const tag = (revision: number) => `"${revision}"`;

export const listAssessments = (tenantId: string, releaseId: string, signal?: AbortSignal) =>
  api<AssessmentList>(`/releases/${encodeURIComponent(releaseId)}/assessments`, { tenantId, signal });

export const getAssessmentHistory = (tenantId: string, releaseId: string, vulnerabilityId: string, signal?: AbortSignal) =>
  api<AssessmentHistory>(path(releaseId, vulnerabilityId), { tenantId, signal });

/** Writes a new draft on top of revision `basedOn` (0 for the first). A 412 means someone else wrote meanwhile. */
export const reviseAssessment = (tenantId: string, releaseId: string, vulnerabilityId: string, basedOn: number, input: AssessmentInput) =>
  api<Assessment>(path(releaseId, vulnerabilityId), { method: 'PUT', tenantId, body: input, headers: { 'If-Match': tag(basedOn) } });

export const approveAssessment = (tenantId: string, assessment: Assessment) =>
  api<Assessment>(`/assessments/${encodeURIComponent(assessment.id)}/approve`, {
    method: 'POST',
    tenantId,
    headers: { 'If-Match': tag(assessment.revision) },
  });

/** Same identifiers the API accepts (contracts: VulnerabilityId). */
export const isVulnerabilityId = (value: string) =>
  value.length <= 100 && /^(CVE-[0-9]{4}-[0-9]{4,}|GHSA(-[23456789cfghjmpqrvwx]{4}){3}|[A-Z][A-Z0-9]*-[A-Za-z0-9._:-]+)$/.test(value);
