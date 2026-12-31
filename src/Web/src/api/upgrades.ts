// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Requirements of releases, allowed transitions, paths, the readiness of the base and customer plans (docs/115). Aftory
// plans and never updates anything itself.
import { api } from './client';
import { saveFile } from './download';
import type { ComponentRangeInput } from './environment';
import type { ReleaseName } from './knownIssues';

export interface UpgradeRange {
  key: string;
  name: string;
  from: string | null;
  below: string | null;
  versions: string[] | null;
}

export interface UpgradeAlternative {
  range: UpgradeRange;
  status: 'met' | 'unmet' | 'undecided';
  gap: string;
  values: string[];
}

export interface UpgradeDependency {
  productId: string | null;
  productName: string | null;
  versions: string[];
}

export interface UpgradeNeed {
  kind: 'component' | 'product' | 'description';
  role: string | null;
  anyOf: UpgradeAlternative[];
  product: UpgradeDependency | null;
  status: 'met' | 'unmet' | 'undecided';
  gap: string;
  basis: 'confirmed' | 'declared';
  servers: string[];
}

export interface UpgradeWorkOption {
  range: UpgradeRange;
  timing: 'before' | 'together' | 'check';
  values: string[];
}

export interface UpgradeWork {
  role: string | null;
  options: UpgradeWorkOption[];
}

export interface UpgradeStep {
  from: ReleaseName;
  to: ReleaseName;
  schemaMigration: 'unknown' | 'none' | 'automatic' | 'manual';
  reversible: 'unknown' | 'yes' | 'no';
  note: string | null;
  status: 'met' | 'unmet' | 'undecided';
  supportEnded: boolean;
  needs: UpgradeNeed[];
  work: UpgradeWork[];
}

export interface UpgradePath {
  from: ReleaseName;
  supportEnded: boolean;
  supportUntil: string | null;
  outcome: 'no_confirmed_path' | 'insufficient_data' | 'environment_first' | 'via_intermediate' | 'direct' | 'at_target';
  noPath: 'none' | 'forbidden' | 'not_described';
  basis: 'confirmed' | 'declared';
  steps: UpgradeStep[];
}

export interface InstallationUpgrade {
  installationId: string;
  installationExternalId: string;
  customerId: string;
  customerName: string;
  environment: string;
  outcome: 'no_confirmed_path' | 'insufficient_data' | 'environment_first' | 'via_intermediate' | 'direct' | 'at_target';
  noPath: 'none' | 'forbidden' | 'not_described';
  basis: 'confirmed' | 'declared';
  startUnknown: boolean;
  serverList: 'confirmed' | 'unconfirmed' | 'expired' | 'incomplete';
  unconfirmedNodes: string[];
  dependencyCycle: boolean;
  paths: UpgradePath[];
  indicative: UpgradePath[];
  inputSha256: string;
}

export interface UpgradeAnswer {
  target: ReleaseName;
  targetSupportEnded: boolean;
  targetSupportUntil: string | null;
  policyRevision: number | null;
  algorithm: string;
  evaluatedAt: string;
}

export interface UpgradeObstacle {
  kind: 'component' | 'product' | 'description' | 'start' | 'server_list';
  role: string | null;
  anyOf: UpgradeRange[];
  product: UpgradeDependency | null;
  gap: string;
  installations: number;
  release: ReleaseName | null;
}

export interface UpgradeGroupChange {
  installationId: string;
  installationExternalId: string;
  customerName: string;
  from: 'no_confirmed_path' | 'insufficient_data' | 'environment_first' | 'via_intermediate' | 'direct' | 'at_target';
  to: 'no_confirmed_path' | 'insufficient_data' | 'environment_first' | 'via_intermediate' | 'direct' | 'at_target';
}

export interface UpgradeNeedInput {
  anyOf?: ComponentRangeInput[] | null;
  role?: string | null;
}

export interface UpgradeProductNeedInput {
  productId?: string | null;
  releaseIds?: string[] | null;
}

export interface UpgradeRequirementsInput {
  releaseId?: string | null;
  complete?: boolean | null;
  needs?: (UpgradeNeedInput | null)[] | null;
  products?: (UpgradeProductNeedInput | null)[] | null;
}

export interface UpgradeTransitionInput {
  fromReleaseId?: string | null;
  toReleaseId?: string | null;
  rule?: 'allowed' | 'forbidden' | null;
  schemaMigration?: 'unknown' | 'none' | 'automatic' | 'manual' | null;
  reversible?: 'unknown' | 'yes' | 'no' | null;
  note?: string | null;
}

export interface UpgradePolicyInput {
  releases?: (UpgradeRequirementsInput | null)[] | null;
  transitions?: (UpgradeTransitionInput | null)[] | null;
  note?: string | null;
}

export interface UpgradePlanStepInput {
  installationId?: string | null;
  fromReleaseId?: string | null;
  toReleaseId?: string | null;
  type?: 'update' | 'contact' | null;
}

export interface UpgradePolicyRange {
  componentKey: string;
  componentName: string;
  from: string | null;
  below: string | null;
  versions: string[] | null;
}

export interface UpgradePolicyNeed {
  anyOf: UpgradePolicyRange[];
  role: string | null;
}

export interface UpgradeProductNeed {
  productId: string;
  productName: string;
  releaseIds: string[];
}

export interface UpgradeRequirements {
  releaseId: string;
  complete: boolean;
  needs: UpgradePolicyNeed[];
  products: UpgradeProductNeed[];
  hiddenProducts: number;
}

export interface UpgradeTransition {
  fromReleaseId: string;
  toReleaseId: string;
  rule: 'allowed' | 'forbidden';
  schemaMigration: 'unknown' | 'none' | 'automatic' | 'manual';
  reversible: 'unknown' | 'yes' | 'no';
  note: string | null;
}

export interface UpgradePolicy {
  revision: number;
  releases: UpgradeRequirements[];
  transitions: UpgradeTransition[];
  note: string | null;
  createdAt: string | null;
  approvedByName: string | null;
}

export interface UpgradePolicyRevision {
  revision: number;
  note: string | null;
  createdAt: string;
  approvedByName: string | null;
}

export interface UpgradePolicyView {
  policy: UpgradePolicy;
  revisions: UpgradePolicyRevision[];
}

export interface UpgradePathAnswer {
  answer: UpgradeAnswer;
  installation: InstallationUpgrade;
}

export interface UpgradeReadiness {
  answer: UpgradeAnswer;
  groups: Record<string, number>;
  declaredBasis: Record<string, number>;
  total: number;
  truncated: boolean;
  obstacles: UpgradeObstacle[];
  gaps: UpgradeObstacle[];
  matching: number;
  items: InstallationUpgrade[];
  nextCursor: string | null;
}

export interface UpgradeSimulation {
  answer: UpgradeAnswer;
  before: Record<string, number>;
  after: Record<string, number>;
  total: number;
  truncated: boolean;
  obstacles: UpgradeObstacle[];
  gaps: UpgradeObstacle[];
  changed: UpgradeGroupChange[];
}

export interface UpgradePlanSummary {
  id: string;
  customerId: string;
  customerName: string;
  productId: string;
  productName: string;
  target: ReleaseName;
  installations: number;
  dataChanged: boolean | null;
  readable: boolean;
  sha256: string;
  createdAt: string;
  createdByName: string | null;
}

export interface UpgradePlan {
  summary: UpgradePlanSummary;
  document: UpgradePlanDocument;
}

export interface NamedParty {
  id: string;
  externalId: string;
  name: string;
}

export interface UpgradePlanDocument {
  schemaVersion: number;
  planId: string;
  createdAt: string;
  customer: NamedParty;
  product: NamedParty;
  answer: UpgradeAnswer;
  groups: Record<string, number>;
  installations: InstallationUpgrade[];
  statementEn: string;
  statementPl: string;
}

export interface InstallationLink {
  id: string;
  usesInstallationId: string | null;
  externalId: string | null;
  productId: string | null;
  productName: string | null;
  decommissioned: boolean;
  createdAt: string;
}

export interface InstallationLinks {
  uses: InstallationLink[];
  usedBy: InstallationLink[];
  dependencyCycle: boolean;
}

export interface TaskDraft {
  installationId: string | null;
  installationExternalId: string | null;
  type: 'update' | 'contact' | 'analysis';
  title: string;
  status: 'new' | 'exists' | 'created' | 'not_in_campaign';
  taskId: string | null;
}

export interface TaskDraftPreview {
  campaignId: string;
  rows: TaskDraft[];
  new: number;
  previewSha256: string;
}

export type UpgradeOutcome = InstallationUpgrade['outcome'];
export const upgradeOutcomes: UpgradeOutcome[] = ['no_confirmed_path', 'insufficient_data', 'environment_first', 'via_intermediate', 'direct', 'at_target'];

const enc = encodeURIComponent;
const params = (parts: Record<string, string | boolean | null | undefined>) => {
  const set = Object.entries(parts).filter(([, v]) => v !== undefined && v !== null && v !== '' && v !== false);
  return set.length === 0 ? '' : `?${set.map(([k, v]) => `${k}=${enc(String(v))}`).join('&')}`;
};

/** Which release, and whether a release after its end of support is meant. */
export interface UpgradeQuestion {
  targetReleaseId: string;
  allowUnsupported?: boolean;
}

export const getUpgradePolicy = (tenantId: string, productId: string, revision?: number, signal?: AbortSignal) =>
  api<UpgradePolicyView>(`/products/${enc(productId)}/upgrade-policy${revision ? `?revision=${revision}` : ''}`, { tenantId, signal });
export const reviseUpgradePolicy = (tenantId: string, productId: string, revision: number, body: UpgradePolicyInput) =>
  api<UpgradePolicy>(`/products/${enc(productId)}/upgrade-policy`, { method: 'PUT', body, tenantId, headers: { 'If-Match': `"${revision}"` } });
export const simulateUpgradePolicy = (tenantId: string, productId: string, body: UpgradeQuestion & { policy: UpgradePolicyInput }) =>
  api<UpgradeSimulation>(`/products/${enc(productId)}/upgrade-simulations`, { method: 'POST', body, tenantId });

export const getUpgradeReadiness = (
  tenantId: string,
  productId: string,
  question: UpgradeQuestion & { group?: string },
  cursor?: string | null,
  signal?: AbortSignal,
) => api<UpgradeReadiness>(`/products/${enc(productId)}/upgrade-readiness${params({ ...question, cursor })}`, { tenantId, signal });
export const downloadUpgradeReadiness = (
  tenantId: string,
  productId: string,
  question: UpgradeQuestion & { group?: string; content: 'installations' | 'actions'; lang: string },
) => saveFile(`/api/v1/products/${enc(productId)}/upgrade-readiness/export${params({ ...question })}`, tenantId, `upgrade-${question.content}.csv`);
export const getUpgradePath = (tenantId: string, installationId: string, question: UpgradeQuestion, signal?: AbortSignal) =>
  api<UpgradePathAnswer>(`/installations/${enc(installationId)}/upgrade-path${params({ ...question })}`, { tenantId, signal });

export const getInstallationLinks = (tenantId: string, installationId: string, signal?: AbortSignal) =>
  api<InstallationLinks>(`/installations/${enc(installationId)}/links`, { tenantId, signal });
export const addInstallationLink = (tenantId: string, installationId: string, usesInstallationId: string) =>
  api<InstallationLinks>(`/installations/${enc(installationId)}/links`, { method: 'POST', body: { usesInstallationId }, tenantId });
export const removeInstallationLink = (tenantId: string, installationId: string, linkId: string) =>
  api<InstallationLinks>(`/installations/${enc(installationId)}/links/${enc(linkId)}`, { method: 'DELETE', tenantId });

export const listUpgradePlans = (tenantId: string, customerId: string, signal?: AbortSignal) =>
  api<UpgradePlanSummary[]>(`/customers/${enc(customerId)}/upgrade-plans`, { tenantId, signal });
export const createUpgradePlan = (tenantId: string, customerId: string, question: UpgradeQuestion) =>
  api<UpgradePlan>(`/customers/${enc(customerId)}/upgrade-plans`, { method: 'POST', body: question, tenantId });
export const getUpgradePlan = (tenantId: string, id: string, signal?: AbortSignal) => api<UpgradePlan>(`/upgrade-plans/${enc(id)}`, { tenantId, signal });
export const downloadUpgradePlan = (tenantId: string, id: string, format: 'json' | 'csv' | 'html' | 'pdf', lang: string) =>
  saveFile(`/api/v1/upgrade-plans/${enc(id)}/export?format=${format}&lang=${lang}`, tenantId, `upgrade-plan.${format}`);
export const addUpgradePlanTasks = (
  tenantId: string,
  id: string,
  body: { campaignId: string; steps: UpgradePlanStepInput[]; lang: string; previewSha256?: string },
) => api<TaskDraftPreview>(`/upgrade-plans/${enc(id)}/tasks`, { method: 'POST', body, tenantId });
