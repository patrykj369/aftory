// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// AI gateway (PSCP-093, docs/71): optional and off unless the installation's operator switches it on and the
// organisation's administrator chooses local only, an adapter and features. Answers are advisory and validated on the
// server; this client only reads the status, saves the choice and runs the connection test.
import { api } from './client';

export type AiMode = 'disabled' | 'local_only' | 'external_allowed';
export type AiTaskState = 'queued' | 'running' | 'completed' | 'unavailable' | 'failed' | 'cancelled';
export type AiUnavailable = 'ai_disabled' | 'feature_disabled' | 'provider_missing' | 'provider_not_local' | 'privacy_gate';

export const aiFeatureKeys = ['connection_test', 'alert_explain'] as const;
export type AiFeatureKey = (typeof aiFeatureKeys)[number];

export const aiSupportLevels = ['validated', 'validated_with_ollama', 'contract'] as const;
export type AiSupport = (typeof aiSupportLevels)[number];

/** An adapter the operator configured (docs/72 §2): picked by its name; how far it was tested is in `support`. */
export interface AiProvider {
  kind: string;
  type: string;
  model: string | null;
  support: AiSupport | string;
  location: 'local' | 'external';
  synthetic: boolean;
}

/** An operator profile with a mistake: never offered or called. */
export interface AiProviderProblem {
  name: string;
  problem: string;
}

export interface AiFeature {
  key: string;
  version: number;
  roles: string[];
  dataClass: 'synthetic' | 'organisation';
  enabled: boolean;
  unavailableReason: AiUnavailable | null;
}

export interface AiStatus {
  instanceEnabled: boolean;
  mode: AiMode;
  provider: string | null;
  enabledFeatures: string[];
  revision: number;
  updatedAt: string | null;
  providers: AiProvider[];
  providerProblems: AiProviderProblem[];
  features: AiFeature[];
  circuitOpenUntil: string | null;
  queued: number;
  running: number;
  last7Days: Record<string, number>;
  inputTokens7Days: number | null;
  outputTokens7Days: number | null;
}

export interface AiSettingsInput {
  mode: AiMode;
  provider: string | null;
  features: string[];
  revision: number;
}

export interface AiTask {
  id: string;
  feature: string;
  featureVersion: number;
  refs: Record<string, unknown>;
  state: AiTaskState;
  reason: string | null;
  provider: string;
  model: string | null;
  language: 'en' | 'pl';
  attempts: number;
  createdAt: string;
  startedAt: string | null;
  finishedAt: string | null;
  dataAsOf: string | null;
  expiresAt: string;
  inputTokens: number | null;
  outputTokens: number | null;
}

export interface AiTaskDetail {
  task: AiTask;
  result: Record<string, unknown> | null;
  stale: boolean;
  withheld: string | null;
  sources: { id: string; kind: string; url: string | null }[];
  truncated: string[];
  generatedByAi: boolean;
}

const enc = encodeURIComponent;

export const getAiStatus = (tenantId: string, signal?: AbortSignal) => api<AiStatus>('/ai/status', { tenantId, signal });

export const saveAiSettings = (tenantId: string, input: AiSettingsInput) => api<AiStatus>('/ai/settings', { method: 'PUT', tenantId, body: input });

export const requestAiTask = (tenantId: string, feature: string, refs: Record<string, unknown> | null, language: 'en' | 'pl') =>
  api<AiTask>('/ai/tasks', { method: 'POST', tenantId, body: { feature, refs, language } });

export const listAiTasks = (tenantId: string, signal?: AbortSignal) => api<{ items: AiTask[] }>('/ai/tasks', { tenantId, signal }).then((r) => r.items);

export const getAiTask = (tenantId: string, id: string, signal?: AbortSignal) => api<AiTaskDetail>(`/ai/tasks/${enc(id)}`, { tenantId, signal });

export const cancelAiTask = (tenantId: string, id: string) => api<AiTask>(`/ai/tasks/${enc(id)}/cancel`, { method: 'POST', tenantId });

export const finished = (state: AiTaskState) => state !== 'queued' && state !== 'running';
