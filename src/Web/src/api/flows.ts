// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "When this happens to an alert, do that" (PSCP-150, docs/103). The server runs the flows and remembers what they did.
import type { AlertAudience, AlertPriority } from './alerts';
import { api } from './client';

export type FlowActionKind = 'notify' | 'hand_over' | 'webhook' | 'propose_notice';
export const flowActionKinds: FlowActionKind[] = ['notify', 'hand_over', 'webhook', 'propose_notice'];

/** Only the fields of its kind are set: notify has an audience, hand_over a team, webhook a webhook. */
export interface FlowAction extends Partial<{ [K in keyof AlertAudience]: AlertAudience[K] | null }> {
  kind: FlowActionKind;
  teamId?: string | null;
  webhookId?: string | null;
}

export interface FlowInput {
  name: string;
  enabled: boolean;
  triggers: string[];
  minPriority: AlertPriority;
  productIds: string[];
  teamIds: string[];
  onlyKev: boolean;
  actions: FlowAction[];
  revision?: number;
}

export interface Flow extends FlowInput {
  id: string;
  revision: number;
  updatedAt: string;
  runsIn30Days: number;
  lastRunAt: string | null;
}

export interface FlowList {
  items: Flow[];
  /** The events a flow can wait for. */
  triggers: string[];
  maxFlows: number;
}

export interface FlowRun {
  id: string;
  at: string;
  trigger: string;
  alertId: string;
  vulnerabilityId: string;
  productName: string;
  results: { kind: FlowActionKind; outcome: 'done' | 'skipped'; people: number; reason: string | null }[];
}

const at = (id: string) => `/alert-flows/${encodeURIComponent(id)}`;

export const listFlows = (tenantId: string, signal?: AbortSignal) => api<FlowList>('/alert-flows', { tenantId, signal });

export const saveFlow = (tenantId: string, id: string | null, input: Partial<FlowInput>) =>
  api<Flow>(id ? at(id) : '/alert-flows', { method: id ? 'PUT' : 'POST', tenantId, body: input });

export const removeFlow = (tenantId: string, id: string) => api<undefined>(at(id), { method: 'DELETE', tenantId });

export const listFlowRuns = (tenantId: string, id: string, signal?: AbortSignal) => api<{ items: FlowRun[] }>(`${at(id)}/runs`, { tenantId, signal });

/** How often a flow with these triggers and conditions would have run in the last 30 days. */
export const previewFlow = (
  tenantId: string,
  input: Pick<FlowInput, 'triggers' | 'minPriority' | 'productIds' | 'teamIds' | 'onlyKev'>,
  signal?: AbortSignal,
) => api<{ eventsIn30Days: number }>('/alert-flows/preview', { method: 'POST', tenantId, body: input, signal });
