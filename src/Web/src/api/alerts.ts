// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Security alerts (PSCP-091, docs/69): the queue of alerts from advisory matches, the routing rules of the organisation,
// a person's channels and their own confirmed addresses. Priorities and states come from the server.
import { api } from './client';
import type { AssessmentOverview, Outcome } from './assessments';
import type { LinkedVulnerability } from './vulnerabilities';

export type AlertPriority = 'immediate' | 'high' | 'normal';
export const alertPriorities: AlertPriority[] = ['immediate', 'high', 'normal'];
export type AlertState = 'new' | 'acknowledged' | 'resolved';
export type AlertChannel = 'in_app' | 'webhook' | 'email' | 'sms';
export const alertChannels: AlertChannel[] = ['in_app', 'webhook', 'email', 'sms'];
export type DeliveryStatus = 'queued' | 'sent' | 'retrying' | 'failed' | 'unavailable' | 'deferred' | 'cancelled' | 'outside_products';

export type DeadlineStep = 'acknowledge' | 'assess' | 'close';
export const deadlineSteps: DeadlineStep[] = ['acknowledge', 'assess', 'close'];

export interface AlertDeadline {
  step: DeadlineStep;
  dueAt: string;
  state: 'on_time' | 'near' | 'missed' | 'done';
}

/** Hours per step; null: no deadline (PSCP-148). */
export interface ResponseTarget {
  priority: AlertPriority;
  acknowledgeHours: number | null;
  assessHours: number | null;
  closeHours: number | null;
}

export interface ResponseTargetsView {
  items: ResponseTarget[];
  /** 0 until the organisation sets any. */
  revision: number;
  updatedAt: string | null;
}

export interface AlertCustomers {
  affected: number;
  /** Not known to be affected, but not decided for every installation either. */
  undecided: number;
  total: number;
}

export interface SecurityAlert {
  id: string;
  vulnerabilityId: string;
  priority: AlertPriority;
  priorityReasons: string[];
  state: AlertState;
  revision: number;
  releases: number;
  matched: number;
  candidates: number;
  kev: boolean;
  raisedAt: string;
  revisedAt: string;
  evaluatedAt: string;
  ownerId: string | null;
  ownerName: string | null;
  /** The team that answers for it: the owner of the product, or the one it was handed over to (PSCP-147). */
  teamId: string | null;
  teamName: string | null;
  acknowledgedAt: string | null;
  resolvedAt: string | null;
  resolvedReason: string | null;
  productId: string;
  productName: string;
  /** Empty for a closed alert and when the organisation set no response times. */
  deadlines: AlertDeadline[];
  /** Customers of the product seen through this vulnerability, each counted once (PSCP-172). Null for a closed alert in a list. */
  customers: AlertCustomers | null;
  advisory: {
    id: string;
    identifier: string;
    aliases: string[];
    summary: string | null;
    severity: 'critical' | 'high' | 'medium' | 'low' | 'unknown';
    cvssScore: number | null;
    url: string | null;
    withdrawnAt: string | null;
  };
}

export interface AlertEvent {
  at: string;
  kind: string;
  revision: number;
  priority: AlertPriority;
  reasons: string[];
  releases: number;
  actor: string | null;
  teamId?: string | null;
  teamName?: string | null;
  /** Of an escalation: which step, from 1. */
  step?: number | null;
  /** Of a deadline that is near or missed. */
  deadline?: DeadlineStep | null;
  note: string | null;
}

export interface AlertDelivery {
  id: string;
  revision: number;
  /** initial, escalation, escalation_2 and on. */
  stage: string;
  channel: AlertChannel;
  userId: string | null;
  recipient: string | null;
  webhookEndpointId: string | null;
  webhookName: string | null;
  status: DeliveryStatus;
  attempts: number;
  createdAt: string;
  notBefore: string | null;
  sentAt: string | null;
  lastError: string | null;
  fallbackFor: string | null;
}

export interface AlertScope {
  matchId: string;
  releaseId: string;
  releaseExternalId: string;
  componentName: string;
  componentVersion: string | null;
  state: 'matched' | 'confirmed' | 'candidate';
  /** What a person decided for the release, and what counts for it now. */
  assessment: AssessmentOverview['state'];
  outcome: Outcome;
}

export interface PackageFixes {
  ecosystem: string;
  package: string;
  introduced: string[];
  fixed: string[];
  lastAffected: string[];
  listedVersions: number;
}

export type AlertConflictCode = 'withdrawn' | 'severity_score_mismatch' | 'severity_differs' | 'fix_differs';
export type AlertGap = 'no_fix_in_source' | 'versions_to_review' | 'no_severity' | 'no_description' | 'not_assessed' | 'review_required';

/** What the sources and the organisation's records say, by rules (PSCP-096, docs/74 §2). The same with AI off. */
export interface AlertFacts {
  packages: PackageFixes[];
  fixInSource: boolean;
  related: {
    identifier: string;
    severity: SecurityAlert['advisory']['severity'];
    cvssScore: number | null;
    withdrawnAt: string | null;
    packages: PackageFixes[];
  }[];
  conflicts: { code: AlertConflictCode; advisory: string | null; package: string | null }[];
  assessments: { affected: number; fixed: number; notAffected: number; unknown: number; reviewRequired: number; notAssessed: number };
  gaps: AlertGap[];
}

export interface AlertDetail {
  alert: SecurityAlert;
  events: AlertEvent[];
  deliveries: AlertDelivery[];
  scope: AlertScope[];
  facts: AlertFacts;
  linked?: LinkedVulnerability[];
  /** What happens while nobody acknowledges, the soonest first. */
  upcoming?: { rule: string; step: number; at: string; people: string[] }[];
}

export type TeamReach = 'on_call' | 'lead' | 'everyone';
export const teamReaches: TeamReach[] = ['on_call', 'lead', 'everyone'];

/** Whom a rule or a step of its escalation tells. */
export interface AlertAudience {
  roles: string[];
  userIds: string[];
  teamIds: string[];
  /** The team that answers for the alert. */
  responsibleTeam: boolean;
  reach: TeamReach;
}

export interface EscalationStep extends AlertAudience {
  afterMinutes: number;
}

export interface AlertRule extends AlertAudience {
  id: string;
  name: string;
  enabled: boolean;
  productIds: string[];
  minPriority: AlertPriority;
  channels: AlertChannel[];
  fallback: 'in_app' | 'email' | null;
  escalation: EscalationStep[];
  quietFrom: string | null;
  quietTo: string | null;
  timeZone: string;
  revision: number;
  updatedAt: string;
}

export type AlertRuleInput = Omit<AlertRule, 'id' | 'revision' | 'updatedAt' | 'fallback' | 'quietFrom' | 'quietTo'> & {
  fallback: string;
  quietFrom: string;
  quietTo: string;
  revision?: number;
};

export interface AlertingStatus {
  channels: { channel: AlertChannel; available: boolean; sent: number; failed: number; unavailable: number; waiting: number }[];
  rules: number;
  enabledRules: number;
  webhookEndpoints: number;
  open: Record<AlertPriority, number>;
}

export interface AlertContact {
  channel: 'email' | 'sms';
  hint: string;
  verifiedAt: string | null;
  codePending: boolean;
  available: boolean;
}

export const listAlerts = (tenantId: string, states: AlertState[], signal?: AbortSignal) =>
  api<{ items: SecurityAlert[]; total: number }>(`/security-alerts?state=${states.join(',')}&limit=500`, { tenantId, signal });

export const getAlert = (tenantId: string, id: string, signal?: AbortSignal) =>
  api<AlertDetail>(`/security-alerts/${encodeURIComponent(id)}`, { tenantId, signal });

export const acknowledgeAlert = (tenantId: string, id: string, takeOwnership: boolean) =>
  api<SecurityAlert>(`/security-alerts/${encodeURIComponent(id)}/acknowledge`, { method: 'POST', tenantId, body: { takeOwnership } });

export const handOverAlert = (tenantId: string, id: string, teamId: string, note: string) =>
  api<SecurityAlert>(`/security-alerts/${encodeURIComponent(id)}/hand-over`, { method: 'POST', tenantId, body: { teamId, note } });

export const resolveAlert = (tenantId: string, id: string, note: string) =>
  api<SecurityAlert>(`/security-alerts/${encodeURIComponent(id)}/resolve`, { method: 'POST', tenantId, body: { note } });

export const getAlertingStatus = (tenantId: string, signal?: AbortSignal) => api<AlertingStatus>('/alerting', { tenantId, signal });

export const listRules = (tenantId: string, signal?: AbortSignal) => api<{ items: AlertRule[]; maxRules: number }>('/alert-rules', { tenantId, signal });

export const createRule = (tenantId: string, input: AlertRuleInput) => api<AlertRule>('/alert-rules', { method: 'POST', tenantId, body: input });

export const updateRule = (tenantId: string, id: string, input: Partial<AlertRuleInput>) =>
  api<AlertRule>(`/alert-rules/${encodeURIComponent(id)}`, { method: 'PUT', tenantId, body: input });

export const removeRule = (tenantId: string, id: string) => api<undefined>(`/alert-rules/${encodeURIComponent(id)}`, { method: 'DELETE', tenantId });

export const getResponseTargets = (tenantId: string, signal?: AbortSignal) => api<ResponseTargetsView>('/response-targets', { tenantId, signal });

export const setResponseTargets = (tenantId: string, input: { items: ResponseTarget[]; revision: number }) =>
  api<ResponseTargetsView>('/response-targets', { method: 'PUT', tenantId, body: input });

export const getPreferences = (tenantId: string, signal?: AbortSignal) => api<{ channels: string[] }>('/alerting/preferences', { tenantId, signal });

export const setPreferences = (tenantId: string, channels: string[]) =>
  api<{ channels: string[] }>('/alerting/preferences', { method: 'PUT', tenantId, body: { channels } });

export const listContacts = (signal?: AbortSignal) => api<{ items: AlertContact[] }>('/me/alert-contacts', { signal });

export const setContact = (channel: string, address: string) => api<AlertContact>(`/me/alert-contacts/${channel}`, { method: 'PUT', body: { address } });

export const confirmContact = (channel: string, code: string) => api<AlertContact>(`/me/alert-contacts/${channel}/confirm`, { method: 'POST', body: { code } });

export const testContact = (channel: string) => api<undefined>(`/me/alert-contacts/${channel}/test`, { method: 'POST' });

export const removeContact = (channel: string) => api<undefined>(`/me/alert-contacts/${channel}`, { method: 'DELETE' });

/** No customer is affected and none waits for a check: the alert can be closed, but a person decides that. */
export const nobodyLeft = (alert: Pick<SecurityAlert, 'customers'>) =>
  alert.customers !== null && alert.customers.affected === 0 && alert.customers.undecided === 0;
