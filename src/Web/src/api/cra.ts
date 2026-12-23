// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// CRA reporting clock for actively exploited vulnerabilities (PSCP-085) and severe incidents (PSCP-101, docs/54). A trail
// only: Aftory sends nothing to ENISA or a CSIRT and states nothing about compliance.
import { api } from './client';
import type { ExploitImport, Exploitation } from './exploitData';

export const caseKinds = ['vulnerability', 'severe_incident'] as const;
export type CraCaseKind = (typeof caseKinds)[number];

/** Why a person holds the incident to be severe (CRA art. 14(5)). */
export const incidentCriteria = ['data_or_functions', 'malicious_code'] as const;
export type IncidentCriterion = (typeof incidentCriteria)[number];

export type AwarenessSource = 'customer_report' | 'kev_catalogue' | 'threat_intelligence' | 'authority' | 'researcher' | 'internal_monitoring' | 'other';
export const awarenessSources: AwarenessSource[] = [
  'customer_report',
  'kev_catalogue',
  'threat_intelligence',
  'authority',
  'researcher',
  'internal_monitoring',
  'other',
];

export type CraStepType =
  | 'early_warning_sent'
  | 'notification_sent'
  | 'corrective_measure_available'
  | 'final_report_sent'
  | 'users_informed'
  | 'awareness_corrected'
  | 'note'
  | 'closed';
export const stepTypes: CraStepType[] = [
  'early_warning_sent',
  'notification_sent',
  'corrective_measure_available',
  'final_report_sent',
  'users_informed',
  'awareness_corrected',
  'note',
  'closed',
];

export type CraClosure = 'completed' | 'not_actively_exploited' | 'not_severe';
export type StageState = 'due' | 'overdue' | 'done_on_time' | 'done_late' | 'waiting_for_corrective' | 'waiting_for_notification' | 'not_required';

export interface CraStage {
  dueAt: string | null;
  doneAt: string | null;
  state: StageState;
}

export interface CraClock {
  awareAt: string;
  earlyWarning: CraStage;
  notification: CraStage;
  finalReport: CraStage;
  correctiveAt: string | null;
  usersInformedAt: string | null;
  status: 'open' | 'closed';
  closure: CraClosure | null;
  closedAt: string | null;
  nextDueAt: string | null;
}

export interface CraStep {
  id: string;
  type: CraStepType;
  occurredAt: string;
  reference: string | null;
  memberStates: string[];
  releaseId: string | null;
  closure: CraClosure | null;
  note: string | null;
  recordedAt: string;
  recordedBy: string | null;
}

export interface CraCase {
  id: string;
  kind: CraCaseKind;
  /** Null for an incident, which has a title instead. */
  vulnerabilityId: string | null;
  title: string | null;
  criterion: IncidentCriterion | null;
  /** As known when the case was opened; null when not known then. */
  maliciousSuspected: boolean | null;
  productId: string | null;
  productName: string | null;
  awarenessSource: AwarenessSource;
  awarenessNote: string | null;
  openedAt: string;
  openedBy: string | null;
  exploitation: Exploitation | null;
  clock: CraClock;
  steps: CraStep[] | null;
}

export interface CraCandidates {
  items: { vulnerabilityId: string; exploitation: Exploitation }[];
  kev: ExploitImport | null;
  truncated: boolean;
}

export interface OpenCaseInput {
  kind: CraCaseKind;
  vulnerabilityId?: string;
  title?: string;
  criterion?: IncidentCriterion;
  maliciousSuspected?: boolean | null;
  productId: string | null;
  awareAt: string;
  awarenessSource: AwarenessSource;
  awarenessNote: string | null;
}

export interface StepInput {
  type: CraStepType;
  occurredAt: string;
  reference?: string | null;
  memberStates?: string[];
  releaseId?: string | null;
  closure?: CraClosure | null;
  note?: string | null;
}

const enc = encodeURIComponent;

export const listCraCases = (tenantId: string, signal?: AbortSignal) => api<{ items: CraCase[] }>('/cra-cases', { tenantId, signal }).then((r) => r.items);

export const listCraCandidates = (tenantId: string, signal?: AbortSignal) => api<CraCandidates>('/cra-candidates', { tenantId, signal });

export const openCraCase = (tenantId: string, input: OpenCaseInput) => api<CraCase>('/cra-cases', { method: 'POST', tenantId, body: input });

export const getCraCase = (tenantId: string, caseId: string, signal?: AbortSignal) => api<CraCase>(`/cra-cases/${enc(caseId)}`, { tenantId, signal });

export const recordCraStep = (tenantId: string, caseId: string, input: StepInput) =>
  api<CraCase>(`/cra-cases/${enc(caseId)}/steps`, { method: 'POST', tenantId, body: input });
