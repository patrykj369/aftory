// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Where to release a fix and whom it reaches: strategies compared, decided and carried out by a campaign (docs/116).
import { api } from './client';
import { saveFile } from './download';
import type { ReleaseName, SubjectRef } from './knownIssues';
import type { NamedParty, TaskDraftPreview, UpgradeNeedInput } from './upgrades';

export interface PatchEstimate {
  from?: number | null;
  to?: number | null;
  source?: string | null;
  date?: string | null;
}

export interface PatchPlannedReleaseInput {
  label?: string | null;
  basedOnReleaseId?: string | null;
  complete?: boolean | null;
  needs?: (UpgradeNeedInput | null)[] | null;
  fromReleaseIds?: string[] | null;
}

export interface PatchBranchInput {
  name?: string | null;
  fix?: 'unknown' | 'possible' | 'not_possible' | null;
  fixNote?: string | null;
  releaseId?: string | null;
  planned?: PatchPlannedReleaseInput | null;
  development?: PatchEstimate | null;
  testing?: PatchEstimate | null;
  release?: PatchEstimate | null;
  maintenance?: PatchEstimate | null;
  maintenanceMonths?: number | null;
}

export interface PatchCosts {
  rolloutDirect?: PatchEstimate | null;
  rolloutViaIntermediate?: PatchEstimate | null;
  rolloutWithEnvironment?: PatchEstimate | null;
  customerService?: PatchEstimate | null;
}

export interface PatchCapacity {
  development?: number | null;
  testing?: number | null;
  rollout?: number | null;
  service?: number | null;
}

export interface PatchBranchPlanInput {
  branch?: string | null;
  action?: 'fix_here' | 'move_to' | 'not_covered' | null;
  moveTo?: string | null;
  reason?: string | null;
}

export interface PatchStrategyInput {
  key?: string | null;
  name?: string | null;
  branches?: (PatchBranchPlanInput | null)[] | null;
}

export interface PatchStrategyRequest {
  productId?: string | null;
  vulnerabilityId?: string | null;
  knownIssueId?: string | null;
  title?: string | null;
  startsOn?: string | null;
  deadline?: string | null;
  undecidedLimitPercent?: number | null;
  /** Null: the channel whose name says so. Empty: there is none. */
  ltsBranch?: string | null;
  backportBranches?: string[] | null;
  branches?: (PatchBranchInput | null)[] | null;
  costs?: PatchCosts | null;
  capacity?: PatchCapacity | null;
  strategies?: (PatchStrategyInput | null)[] | null;
  /** Null: the default channel of the lifecycle. */
  newestBranch?: string | null;
  /** True: no deadline, also when the campaign has a due date. */
  noDeadline?: boolean | null;
}

export interface PatchFixTarget {
  releaseId: string | null;
  label: string;
  planned: boolean;
  basedOn: ReleaseName | null;
  assumed: boolean;
}

export interface PatchBranch {
  name: string;
  newest: boolean;
  lts: boolean;
  supported: boolean;
  supportUntil: string | null;
  releases: ReleaseName[];
  installations: number;
  fix: 'unknown' | 'possible' | 'not_possible';
  fixNote: string | null;
  target: PatchFixTarget | null;
}

export interface PatchEffortKey {
  item: 'development' | 'testing' | 'release' | 'maintenance' | 'rollout_direct' | 'rollout_via_intermediate' | 'rollout_with_environment' | 'customer_service';
  branch: string | null;
}

export interface PatchEffort {
  from: number;
  to: number;
  missing: PatchEffortKey[];
}

export interface PatchStrategyTime {
  weeksFrom: number | null;
  weeksTo: number | null;
  missingCapacity: ('development' | 'testing' | 'rollout' | 'service')[];
  deadline: 'none' | 'meets' | 'misses' | 'uncertain';
}

export interface PatchBranchPlan {
  branch: string;
  action: 'fix_here' | 'move_to' | 'not_covered';
  moveTo: string | null;
  reason: string | null;
}

export interface PatchOpenInstallation {
  installationId: string;
  installationExternalId: string;
  customerName: string;
  production: boolean;
  group: 'not_covered' | 'undecided' | 'needs_environment' | 'covered_by_move' | 'covered_in_branch';
  reason:
    | 'none'
    | 'release_unknown'
    | 'release_not_assessed'
    | 'no_branch'
    | 'branch_not_covered'
    | 'path_not_described'
    | 'path_forbidden'
    | 'data_missing'
    | 'environment_first';
  gap: string | null;
  branch: string | null;
  target: string | null;
}

export interface PatchStrategy {
  key: string;
  name: string | null;
  template: 'newest_only' | 'newest_and_lts' | 'every_supported' | 'chosen_branches' | null;
  branches: PatchBranchPlan[];
  groups: Record<string, number>;
  covered: number;
  coveredProduction: number;
  coveredCustomers: number;
  coveredDeclared: number;
  afterEnvironment: number;
  engineering: PatchEffort;
  maintenance: PatchEffort;
  rollout: PatchEffort;
  service: PatchEffort;
  total: PatchEffort;
  time: PatchStrategyTime;
  fixedBranches: number;
  dominated: boolean;
  productionLeft: number;
  open: PatchOpenInstallation[];
  /** Which installations the strategy takes to which release, right away or after a change of the environment. */
  reached: { releaseId: string | null; label: string; planned: boolean; installationIds: string[] }[];
}

export interface PatchTemplateNotBuilt {
  template: 'newest_only' | 'newest_and_lts' | 'every_supported' | 'chosen_branches';
  reason: 'no_lts_channel' | 'fix_not_possible' | 'no_channels_chosen' | 'no_branch_with_a_fix' | 'same';
  sameAs: string | null;
}

export interface PatchScope {
  installations: number;
  production: number;
  customers: number;
  leftOut: number;
  truncated: boolean;
  installationIds: string[];
}

export interface PatchAspect {
  key: string;
  other: string;
  aspect: 'coverage' | 'production_coverage' | 'effort' | 'time' | 'branches';
  answer: 'better' | 'same' | 'worse' | 'depends' | 'unknown';
}

export interface PatchComparisonDocument {
  schemaVersion: number;
  evaluatedAt: string;
  algorithm: string;
  product: NamedParty;
  subject: SubjectRef;
  title: string;
  startsOn: string;
  deadline: string | null;
  undecidedLimitPercent: number;
  lifecycleRevision: number | null;
  upgradePolicyRevision: number | null;
  scope: PatchScope;
  branches: PatchBranch[];
  strategies: PatchStrategy[];
  notBuilt: PatchTemplateNotBuilt[];
  verdict: 'recommended' | 'trade_off' | 'not_enough_data';
  recommended: string | null;
  missing: ('estimate_missing' | 'capacity_missing' | 'fix_possibility_unknown' | 'too_many_undecided' | 'one_strategy' | 'nothing_in_scope')[];
  comparisons: PatchAspect[];
  assumptions: string[];
  request: PatchStrategyRequest;
  inputSha256: string;
}

export interface PatchApprovalInput {
  strategyKey?: string | null;
  reason?: string | null;
  inputSha256?: string | null;
  replacesDecisionId?: string | null;
  campaignOwnerRef?: string | null;
  campaignTitle?: string | null;
}

export interface PatchComparisonSummary {
  id: string;
  productId: string;
  productName: string;
  subject: SubjectRef;
  title: string;
  inputSha256: string;
  sha256: string;
  dataChanged: boolean | null;
  createdAt: string;
  createdByName: string | null;
}

export interface PatchDecision {
  id: string;
  comparisonId: string;
  comparisonTitle: string | null;
  campaignId: string;
  strategyKey: string;
  strategyName: string | null;
  template: 'newest_only' | 'newest_and_lts' | 'every_supported' | 'chosen_branches' | null;
  reason: string;
  wasRecommended: boolean;
  replacesId: string | null;
  createdAt: string;
  createdByName: string | null;
}

export interface PatchComparison {
  summary: PatchComparisonSummary;
  document: PatchComparisonDocument;
  decisions: PatchDecision[];
  runningCampaignId: string | null;
}

export interface PatchApproved {
  decision: PatchDecision;
  campaignId: string;
  campaignCreated: boolean;
  targetsSet: number;
  waiting: number;
  outsideCampaign: number;
}

const enc = encodeURIComponent;

export const previewPatchStrategies = (tenantId: string, body: PatchStrategyRequest, signal?: AbortSignal) =>
  api<PatchComparisonDocument>('/patch-strategies/preview', { method: 'POST', body, tenantId, signal });
export const savePatchComparison = (tenantId: string, body: PatchStrategyRequest) =>
  api<PatchComparison>('/patch-strategies', { method: 'POST', body, tenantId });
export const listPatchComparisons = (tenantId: string, productId: string, subject: SubjectRef, signal?: AbortSignal) =>
  api<PatchComparisonSummary[]>(
    `/patch-strategies?productId=${enc(productId)}&${subject.kind === 'known_issue' ? `knownIssueId=${enc(subject.id)}` : `vulnerabilityId=${enc(subject.identifier)}`}`,
    { tenantId, signal },
  );
export const getPatchComparison = (tenantId: string, id: string, signal?: AbortSignal) =>
  api<PatchComparison>(`/patch-strategies/${enc(id)}`, { tenantId, signal });
export const downloadPatchComparison = (tenantId: string, id: string, format: 'json' | 'csv' | 'html' | 'pdf', lang: string) =>
  saveFile(`/api/v1/patch-strategies/${enc(id)}/export?format=${format}&lang=${lang}`, tenantId, `patch-strategies.${format}`);
export const approvePatchStrategy = (tenantId: string, id: string, body: PatchApprovalInput) =>
  api<PatchApproved>(`/patch-strategies/${enc(id)}/approve`, { method: 'POST', body, tenantId });
export const listPatchDecisions = (tenantId: string, campaignId: string, signal?: AbortSignal) =>
  api<PatchDecision[]>(`/campaigns/${enc(campaignId)}/patch-decisions`, { tenantId, signal });
export const addPatchDecisionTasks = (
  tenantId: string,
  decisionId: string,
  body: { backports: boolean; installationIds: string[]; lang: string; previewSha256?: string },
) => api<TaskDraftPreview>(`/patch-decisions/${enc(decisionId)}/tasks`, { method: 'POST', body, tenantId });
