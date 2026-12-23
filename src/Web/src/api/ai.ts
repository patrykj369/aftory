// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// AI gateway (PSCP-093, docs/71; privacy and limits PSCP-095, docs/73): optional and off unless the installation's
// operator switches it on and the organisation's administrator chooses a mode, adapters and features. Outside services
// need the organisation's own account at an address the operator allows, a monthly token limit and, for organisation
// data, a consent. Answers are advisory and validated on the server; this client reads and saves, and never sees a key.
import { api } from './client';

export type AiMode = 'disabled' | 'local_only' | 'external_allowed';
export type AiTaskState = 'queued' | 'running' | 'completed' | 'unavailable' | 'failed' | 'cancelled';
export type AiUnavailable =
  | 'ai_disabled'
  | 'feature_disabled'
  | 'provider_missing'
  | 'provider_not_local'
  | 'local_only_feature'
  | 'budget_needed'
  | 'consent_needed'
  | 'budget_exhausted';

export const aiFeatureKeys = [
  'connection_test',
  'alert_explain',
  'notice_draft',
  'data_answer',
  'report_narrative',
  'remediation_advice',
  'cra_draft',
] as const;
export type AiFeatureKey = (typeof aiFeatureKeys)[number];

export const aiSupportLevels = ['validated', 'validated_with_ollama', 'contract'] as const;
export type AiSupport = (typeof aiSupportLevels)[number];

/** An adapter: the operator's (docs/72 §2) or the organisation's own ("@name", docs/73 §2); how far it was tested is in `support`. */
export interface AiProvider {
  kind: string;
  type: string;
  model: string | null;
  support: AiSupport | string;
  location: 'local' | 'external';
  synthetic: boolean;
  owner?: 'installation' | 'organisation';
}

/** The Administrator's consent to the categories a feature sends to an outside adapter. */
export interface AiConsent {
  featureVersion: number;
  categories: string[];
  at: string;
}

export interface AiUsage {
  month: string;
  calls: number;
  inputTokens: number;
  outputTokens: number;
  estimatedTokens: number;
  tokens: number;
  tasksToday: number;
  tasksPerDay: number;
  tokensPerMonth: number | null;
}

/** The organisation's own outside adapter; the key is never returned. */
export interface AiProfile {
  id: string;
  name: string;
  kind: string;
  type: string;
  baseUrl: string;
  model: string;
  apiVersion: string | null;
  keySet: boolean;
  keyUpdatedAt: string;
  revision: number;
  createdAt: string;
  updatedAt: string;
  endpointAllowed?: boolean;
}

export interface AiProfileInput {
  name: string;
  type: string;
  baseUrl: string;
  model: string;
  apiKey: string;
  apiVersion: string | null;
}

export interface AiProfileUpdate {
  model?: string;
  apiKey?: string;
  apiVersion?: string | null;
  revision: number;
}

export const aiProfileTypes = ['openai_compatible', 'openai', 'azure_openai', 'anthropic', 'gemini'] as const;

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
  provider?: string | null;
  externalCategories?: string[];
  localOnlyCategories?: string[];
  consent?: AiConsent | null;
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
  featureProviders?: Record<string, string>;
  tasksPerDay?: number | null;
  tokensPerMonth?: number | null;
  externalEndpoints?: string[];
  usage?: AiUsage;
}

/** Fields left out keep their value on the server; 0 clears a limit. */
export interface AiSettingsInput {
  mode: AiMode;
  provider: string | null;
  features: string[];
  revision: number;
  featureProviders?: Record<string, string>;
  consents?: string[];
  tasksPerDay?: number;
  tokensPerMonth?: number;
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
  /** An outside page (url) or a record of this organisation. */
  sources: { id: string; kind: string; url: string | null; record?: { kind: string; id: string } | null }[];
  truncated: string[];
  generatedByAi: boolean;
  omitted?: string[];
  redactions?: number;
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

export const listAiProfiles = (tenantId: string, signal?: AbortSignal) =>
  api<{ items: AiProfile[] }>('/ai/profiles', { tenantId, signal }).then((r) => r.items);

export const createAiProfile = (tenantId: string, input: AiProfileInput) => api<AiProfile>('/ai/profiles', { method: 'POST', tenantId, body: input });

export const updateAiProfile = (tenantId: string, id: string, input: AiProfileUpdate) =>
  api<AiProfile>(`/ai/profiles/${enc(id)}`, { method: 'PUT', tenantId, body: input });

export const deleteAiProfile = (tenantId: string, id: string) => api<undefined>(`/ai/profiles/${enc(id)}`, { method: 'DELETE', tenantId });
