// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Action catalogue, planning constraints and gap coverage of a campaign (PSCP-031).
import { api } from './client';

export type ActionType =
  | 'monitoring_read'
  | 'api_bulk_read'
  | 'runtime_measurement'
  | 'identity_verification'
  | 'customer_report'
  | 'topology_confirmation'
  | 'assessment_review';
export type GapResolution =
  | 'measure_runtime'
  | 'restart_and_measure'
  | 'register_or_identify_release'
  | 'approve_assessment'
  | 'revise_assessment'
  | 'confirm_topology';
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
  vulnerabilityId: string;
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

export const listConstraints = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: PlanningConstraint[] }>('/planning-constraints', { tenantId, signal });

export const createConstraint = (
  tenantId: string,
  input: { kind: ConstraintKind; customerId: string; actionId?: string; reason: string },
) => api<PlanningConstraint>('/planning-constraints', { method: 'POST', tenantId, body: input });

export const removeConstraint = (tenantId: string, constraintId: string, reason: string) =>
  api<PlanningConstraint>(`/planning-constraints/${enc(constraintId)}/remove`, { method: 'POST', tenantId, body: { reason } });

export const getCoverage = (tenantId: string, campaignId: string, signal?: AbortSignal) =>
  api<Coverage>(`/campaigns/${enc(campaignId)}/coverage`, { tenantId, signal });
