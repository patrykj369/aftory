// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Vulnerability reports from outside (PSCP-099, docs/81): the inbox, the texts to publish and the public form. Aftory
// writes to no reporter and publishes nothing; the screens record what the organisation did.
import { api, ApiError, refusal } from './client';

export const manualChannels = ['email', 'phone', 'customer', 'authority', 'internal', 'other'] as const;
export type ReportChannel = 'public_form' | (typeof manualChannels)[number];
export type ReportStatus = 'new' | 'in_review' | 'accepted' | 'rejected' | 'duplicate';
export type AnswerState = 'due' | 'overdue' | 'done_on_time' | 'done_late' | 'no_contact';
export type ManualStepType = 'acknowledged' | 'more_info_requested' | 'rejected' | 'duplicate' | 'reporter_informed' | 'note' | 'closed';
export type ReportStepType = ManualStepType | 'accepted' | 'contact_erased';
export const severities = ['critical', 'high', 'medium', 'low', 'none', 'unknown'] as const;
export type ReportSeverity = (typeof severities)[number];

export interface Answer {
  dueAt: string;
  doneAt: string | null;
  state: AnswerState;
}

export interface ReportStep {
  id: string;
  type: ReportStepType;
  occurredAt: string;
  note: string | null;
  duplicateOf: string | null;
  vulnerabilityId: string | null;
  severity: ReportSeverity | null;
  componentName: string | null;
  componentVersion: string | null;
  releaseId: string | null;
  recordedAt: string;
  recordedBy: string | null;
}

export interface AcceptedRelease {
  releaseId: string;
  releaseExternalId: string;
  versionLabel: string;
  productName: string;
  importStatus: 'queued' | 'accepted' | 'rejected';
}

export interface VulnerabilityReport {
  id: string;
  reference: string;
  channel: ReportChannel;
  title: string;
  affectedProduct: string | null;
  affectedVersion: string | null;
  exploitationClaimed: boolean;
  publicationPlannedOn: string | null;
  contactGiven: boolean;
  receivedAt: string;
  recordedAt: string;
  recordedBy: string | null;
  status: ReportStatus;
  acknowledgement: Answer;
  decision: Answer;
  reporterInformedAt: string | null;
  closedAt: string | null;
  nextDueAt: string | null;
  vulnerabilityId: string | null;
  /** Null in lists, like the reporter, the releases and the steps. */
  description: string | null;
  reporter: { name: string | null; contact: string | null } | null;
  releases: AcceptedRelease[] | null;
  steps: ReportStep[] | null;
}

export interface ReportText {
  title: string;
  description: string;
  affectedProduct: string | null;
  affectedVersion: string | null;
  exploitationClaimed: boolean;
  publicationPlannedOn: string | null;
  reporterName: string | null;
  reporterContact: string | null;
}

export interface RecordInput extends ReportText {
  channel: (typeof manualChannels)[number];
  receivedAt: string;
}

export interface StepInput {
  type: ManualStepType;
  occurredAt?: string | null;
  note?: string | null;
  duplicateOf?: string | null;
}

export interface AcceptInput {
  releaseIds: string[];
  vulnerabilityId: string | null;
  severity: ReportSeverity;
  componentName: string | null;
  componentVersion: string | null;
  note: string | null;
}

export interface IntakeInput {
  revision: number;
  contacts: string[];
  policyUrl: string | null;
  encryptionUrl: string | null;
  acknowledgmentsUrl: string | null;
  canonicalUrl: string | null;
  languages: string[];
  securityTxtExpiresAt: string | null;
  acknowledgeDays: number;
  decisionDays: number;
  publicForm: boolean;
}

export interface IntakeSettings extends IntakeInput {
  /** The operator's switch: without it no organisation can open a form. */
  publicFormAllowed: boolean;
  formUrl: string | null;
  updatedAt: string | null;
}

export interface PublicForm {
  organisation: string;
  contacts: string[];
  policyUrl: string | null;
  acknowledgeDays: number;
  decisionDays: number;
}

const enc = encodeURIComponent;

export const listReports = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: VulnerabilityReport[] }>('/vulnerability-reports', { tenantId, signal }).then((r) => r.items);

export const getReport = (tenantId: string, reportId: string, signal?: AbortSignal) =>
  api<VulnerabilityReport>(`/vulnerability-reports/${enc(reportId)}`, { tenantId, signal });

export const recordReport = (tenantId: string, input: RecordInput) =>
  api<VulnerabilityReport>('/vulnerability-reports', { method: 'POST', tenantId, body: input });

export const recordStep = (tenantId: string, reportId: string, input: StepInput) =>
  api<VulnerabilityReport>(`/vulnerability-reports/${enc(reportId)}/steps`, { method: 'POST', tenantId, body: input });

export const acceptReport = (tenantId: string, reportId: string, input: AcceptInput) =>
  api<VulnerabilityReport>(`/vulnerability-reports/${enc(reportId)}/acceptance`, { method: 'POST', tenantId, body: input });

export const eraseReporter = (tenantId: string, reportId: string) =>
  api<VulnerabilityReport>(`/vulnerability-reports/${enc(reportId)}/reporter`, { method: 'DELETE', tenantId });

export const getIntake = (tenantId: string, signal?: AbortSignal) => api<IntakeSettings>('/vulnerability-intake', { tenantId, signal });

export const saveIntake = (tenantId: string, input: IntakeInput) => api<IntakeSettings>('/vulnerability-intake', { method: 'PUT', tenantId, body: input });

export const changeFormAddress = (tenantId: string) => api<IntakeSettings>('/vulnerability-intake/form-address', { method: 'POST', tenantId });

async function text(path: string, tenantId: string, signal?: AbortSignal): Promise<string> {
  const response = await fetch(`/api/v1/vulnerability-intake/${path}`, { credentials: 'same-origin', headers: { 'X-Aftory-Tenant': tenantId }, signal });
  if (!response.ok) throw new ApiError(response.status);
  return response.text();
}

export const getSecurityTxt = (tenantId: string, signal?: AbortSignal) => text('security-txt', tenantId, signal);

export const getPolicyTemplate = (tenantId: string, language: string, signal?: AbortSignal) => text(`policy?language=${enc(language)}`, tenantId, signal);

/** Requests of the public form carry no cookie: whoever fills it in is nobody to Aftory, also when they have a session here. */
async function anonymous<T>(formKey: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`/api/v1/public/vulnerability-form/${enc(formKey)}`, { credentials: 'omit', ...init });
  if (!response.ok) {
    let problem: { errors?: Record<string, string[]> } = {};
    try {
      problem = (await response.json()) as typeof problem;
    } catch {
      problem = {};
    }
    throw await refusal(response.status, undefined, problem.errors);
  }
  return (await response.json()) as T;
}

export const getPublicForm = (formKey: string, signal?: AbortSignal) => anonymous<PublicForm>(formKey, { signal });

export const submitPublicReport = (formKey: string, input: ReportText & { submissionId: string }) =>
  anonymous<{ reference: string; receivedAt: string }>(formKey, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(input),
  });
