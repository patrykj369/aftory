// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Action catalogue, planning constraints and gap coverage of a campaign (PSCP-031).
import { api } from './client';
import type { SubjectRef } from './knownIssues';

export type ActionType =
  'monitoring_read' | 'api_bulk_read' | 'runtime_measurement' | 'identity_verification' | 'customer_report' | 'topology_confirmation' | 'assessment_review';
export type GapResolution =
  'measure_runtime' | 'restart_and_measure' | 'register_or_identify_release' | 'approve_assessment' | 'revise_assessment' | 'confirm_topology';
export type CostMode = 'once' | 'per_installation';
export type ConstraintKind = 'no_customer_contact' | 'action_unavailable';

export const actionTypes: ActionType[] = [
  'monitoring_read',
  'api_bulk_read',
  'runtime_measurement',
  'identity_verification',
  'customer_report',
  'topology_confirmation',
  'assessment_review',
];

export const resolutions: GapResolution[] = [
  'measure_runtime',
  'restart_and_measure',
  'register_or_identify_release',
  'approve_assessment',
  'revise_assessment',
  'confirm_topology',
];

/** Same defaults as the server: what an action of this type usually provides. */
export const suggestedResolutions: Record<ActionType, GapResolution[]> = {
  monitoring_read: ['measure_runtime'],
  api_bulk_read: ['measure_runtime'],
  runtime_measurement: ['measure_runtime', 'restart_and_measure'],
  identity_verification: ['register_or_identify_release'],
  customer_report: ['measure_runtime', 'confirm_topology'],
  topology_confirmation: ['confirm_topology'],
  assessment_review: ['approve_assessment', 'revise_assessment'],
};

export interface CatalogAction {
  id: string;
  name: string;
  type: ActionType;
  ownerRef: string;
  resolutions: GapResolution[];
  costMode: CostMode;
  expectedMinutes: number;
  waitHours: number | null;
  requiresCustomerContact: boolean;
  offlineReport: boolean;
  sourceId: string | null;
  productId: string | null;
  customerId: string | null;
  environment: string | null;
  active: boolean;
  revision: number;
  createdAt: string;
  updatedAt: string;
}

export interface ActionInput {
  name: string;
  type: ActionType;
  ownerRef: string;
  resolutions: GapResolution[];
  costMode: CostMode;
  expectedMinutes: number;
  requiresCustomerContact: boolean;
}

export interface PlanningConstraint {
  id: string;
  kind: ConstraintKind;
  customerId: string | null;
  installationId: string | null;
  actionId: string | null;
  reason: string;
  validUntil: string | null;
  inForce: boolean;
  createdAt: string;
  removedAt: string | null;
  removalReason: string | null;
}

export interface ActionRef {
  id: string;
  name: string;
  type: ActionType;
  revision: number;
  requiresCustomerContact: boolean;
  offlineReport: boolean;
}

export type ExclusionReason = 'action_inactive' | 'source_not_active' | 'customer_contact_forbidden' | 'action_unavailable_here';

export interface Coverage {
  campaignId: string;
  subject: SubjectRef;
  vulnerabilityId: string | null;
  totals: { gaps: number; coverable: number; uncovered: number };
  gaps: {
    id: string;
    installationId: string;
    installationExternalId: string;
    nodeId: string | null;
    nodeExternalId: string | null;
    reason: string;
    resolution: GapResolution;
    coveredBy: string[];
  }[];
  candidates: { id: string; action: ActionRef; installationId: string | null; installationExternalId: string | null; minutes: number; gapIds: string[] }[];
  exclusions: { action: ActionRef; installationId: string | null; installationExternalId: string | null; reason: ExclusionReason; gapIds: string[] }[];
  uncoveredGapIds: string[];
  policyRevision: number;
  evaluatedAt: string;
}

const enc = encodeURIComponent;

export const listActions = (tenantId: string, signal?: AbortSignal) => api<{ items: CatalogAction[] }>('/actions', { tenantId, signal });

export const createAction = (tenantId: string, input: ActionInput) => api<CatalogAction>('/actions', { method: 'POST', tenantId, body: input });

export const updateAction = (tenantId: string, actionId: string, revision: number, changes: { expectedMinutes?: number; active?: boolean }) =>
  api<CatalogAction>(`/actions/${enc(actionId)}`, { method: 'PATCH', tenantId, body: { revision, ...changes } });

export const listConstraints = (tenantId: string, signal?: AbortSignal) => api<{ items: PlanningConstraint[] }>('/planning-constraints', { tenantId, signal });

export const createConstraint = (tenantId: string, input: { kind: ConstraintKind; customerId: string; actionId?: string; reason: string }) =>
  api<PlanningConstraint>('/planning-constraints', { method: 'POST', tenantId, body: input });

export const removeConstraint = (tenantId: string, constraintId: string, reason: string) =>
  api<PlanningConstraint>(`/planning-constraints/${enc(constraintId)}/remove`, { method: 'POST', tenantId, body: { reason } });

export const getCoverage = (tenantId: string, campaignId: string, signal?: AbortSignal) =>
  api<Coverage>(`/campaigns/${enc(campaignId)}/coverage`, { tenantId, signal });

// Plans (PSCP-032/033): computed as a job, explained, approved into campaign tasks.
export type PlanStatus = 'computing' | 'ready' | 'failed';
export type UncoveredReason = 'no_candidate' | 'excluded_by_plan_settings' | 'over_budget';

export interface PlanStep {
  order: number;
  candidateId: string;
  actionId: string;
  actionName: string;
  installationId: string | null;
  minutes: number;
  waitHours: number | null;
  newGapIds: string[];
  alternativeCandidateIds: string[];
}

export interface PlanSnapshot {
  gaps: { id: string; installationId: string; installationExternalId: string; nodeExternalId: string | null; reason: string; resolution: GapResolution }[];
  candidates: { id: string; actionId: string; actionName: string; installationId: string | null; minutes: number; requiresCustomerContact: boolean }[];
}

export interface Plan {
  id: string;
  campaignId: string;
  status: PlanStatus;
  minutesBudget: number | null;
  allowCustomerContact: boolean;
  allowOfflineReports: boolean;
  algorithm: string | null;
  mode: 'optimal' | 'heuristic' | null;
  heuristicReason: 'too_many_candidates' | 'time_limit' | null;
  expectedMinutes: number | null;
  coveredGaps: number | null;
  totalGaps: number | null;
  elapsedMs: number | null;
  failure: string | null;
  stale: boolean | null;
  createdAt: string;
  computedAt: string | null;
  approvedAt: string | null;
  snapshot: PlanSnapshot | null;
  result: { steps: PlanStep[]; uncovered: { gapId: string; reason: UncoveredReason; exclusionReasons: string[] }[] } | null;
}

export interface PlanSettings {
  minutesBudget?: number;
  allowCustomerContact: boolean;
  allowOfflineReports: boolean;
}

export const computePlan = (tenantId: string, campaignId: string, settings: PlanSettings) =>
  api<{ plan: Plan }>(`/campaigns/${enc(campaignId)}/plans`, { method: 'POST', tenantId, body: settings });

export const listPlans = (tenantId: string, campaignId: string, signal?: AbortSignal) =>
  api<{ items: Plan[] }>(`/campaigns/${enc(campaignId)}/plans`, { tenantId, signal });

export const getPlan = (tenantId: string, planId: string, signal?: AbortSignal) => api<Plan>(`/plans/${enc(planId)}`, { tenantId, signal });

export const approvePlan = (tenantId: string, planId: string) =>
  api<{ plan: Plan; tasks: { id: string }[]; created: number; reused: number }>(`/plans/${enc(planId)}/approve`, { method: 'POST', tenantId });

// The gap planner across every running campaign (PSCP-143): one read answers for a whole range of time budgets.
export interface CompanyGap {
  id: string;
  campaignId: string;
  installationId: string;
  installationExternalId: string;
  nodeExternalId: string | null;
  reason: string;
  resolution: GapResolution;
  coverable: boolean;
  exclusionReasons: string[];
}

export interface CompanyCheck {
  id: string;
  actionId: string;
  actionName: string;
  actionType: ActionType;
  ownerRef: string;
  installationId: string | null;
  installationExternalId: string | null;
  /** Set only for reviewing assessments, which answers one vulnerability. */
  campaignId: string | null;
  minutes: number;
  waitHours: number | null;
  requiresCustomerContact: boolean;
  gapIds: string[];
}

export interface CompanyPoint {
  budgetMinutes: number;
  minutes: number;
  covered: number;
  mode: 'optimal' | 'heuristic';
  checkIds: string[];
}

export interface CompanyPlanner {
  campaigns: {
    id: string;
    title: string;
    subject: SubjectRef;
    vulnerabilityIdentifier: string | null;
    productId: string;
    productName: string;
    dueAt: string | null;
    gaps: number;
  }[];
  gaps: CompanyGap[];
  checks: CompanyCheck[];
  points: CompanyPoint[];
  stepMinutes: number;
  inputDigest: string;
  moreCampaigns: number;
  evaluatedAt: string;
}

export interface CompanySettings {
  /** One campaign alone; without it, every running one. */
  campaignId?: string;
  allowCustomerContact: boolean;
  allowOfflineReports: boolean;
}

export const getCompanyPlanner = (tenantId: string, settings: CompanySettings, signal?: AbortSignal) =>
  api<CompanyPlanner>(
    `/planner?allowCustomerContact=${settings.allowCustomerContact}&allowOfflineReports=${settings.allowOfflineReports}${settings.campaignId ? `&campaignId=${enc(settings.campaignId)}` : ''}`,
    {
      tenantId,
      signal,
    },
  );

export const approveCompanyPlan = (tenantId: string, input: CompanySettings & { minutesBudget: number; inputDigest: string }) =>
  api<{ planId: string; tasks: { id: string; campaignId: string }[]; created: number; reused: number }>('/planner/approve', {
    method: 'POST',
    tenantId,
    body: input,
  });

// A drill (PSCP-145): the same engine and planner for a vulnerability that does not exist. Reads only.
export interface DrillComponent {
  ecosystem: string;
  name: string;
  versions: string[];
  releases: number;
  products: number;
  /** The versions of the ecosystem can be compared, so a drill may take a range. */
  ranges: boolean;
}

export interface DrillQuestion {
  ecosystem: string;
  name: string;
  introduced?: string;
  fixedIn?: string;
}

export type DrillVerdict = 'hit' | 'clear' | 'undecided' | 'no_sbom';

export interface Drill extends Pick<CompanyPlanner, 'gaps' | 'checks' | 'points' | 'stepMinutes' | 'evaluatedAt'> {
  releases: {
    id: string;
    externalId: string;
    versionLabel: string;
    productId: string;
    productName: string;
    componentVersions: string[];
    verdict: DrillVerdict;
    installations: number;
  }[];
  installations: {
    id: string;
    externalId: string;
    customerId: string;
    customerName: string;
    productName: string;
    state: string;
    reason: string;
  }[];
  totals: Record<string, number>;
  affectedCustomers: number;
  truncated: boolean;
  elapsedMs: number;
}

export const listDrillComponents = (tenantId: string, search: string, signal?: AbortSignal) =>
  api<{ items: DrillComponent[] }>(`/drill/components${search ? `?search=${enc(search)}` : ''}`, { tenantId, signal });

export const runDrill = (tenantId: string, q: DrillQuestion, signal?: AbortSignal) =>
  api<Drill>(
    `/drill?ecosystem=${enc(q.ecosystem)}&name=${enc(q.name)}${q.introduced ? `&introduced=${enc(q.introduced)}` : ''}${q.fixedIn ? `&fixedIn=${enc(q.fixedIn)}` : ''}&allowCustomerContact=true&allowOfflineReports=true`,
    { tenantId, signal },
  );
