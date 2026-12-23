// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Test doubles for the AI help on record pages (PSCP-096): a status with one feature on or off, tasks and answers.
import { vi } from 'vitest';
import type { AiFeatureKey, AiStatus, AiTask, AiTaskDetail, AiUnavailable } from '../api/ai';
import type { AiAssistClient } from '../components/AiAssist';

export const aiStatus = (feature: AiFeatureKey | null, unavailableReason: AiUnavailable | null = null): AiStatus => ({
  instanceEnabled: true,
  mode: feature ? 'local_only' : 'disabled',
  provider: feature ? 'ollama-qwen' : null,
  enabledFeatures: feature ? [feature] : [],
  revision: 1,
  updatedAt: null,
  providers: [],
  providerProblems: [],
  features: (['alert_explain', 'notice_draft', 'data_answer', 'report_narrative', 'remediation_advice', 'cra_draft'] as const).map((key) => ({
    key,
    version: 1,
    roles: ['administrator', 'security-manager', 'operator'],
    dataClass: 'organisation' as const,
    enabled: key === feature,
    unavailableReason: key === feature ? unavailableReason : 'feature_disabled',
  })),
  circuitOpenUntil: null,
  queued: 0,
  running: 0,
  last7Days: {},
  inputTokens7Days: null,
  outputTokens7Days: null,
});

export const aiTask = (over: Partial<AiTask> = {}): AiTask => ({
  id: 'task-1',
  feature: 'alert_explain',
  featureVersion: 2,
  refs: {},
  state: 'queued',
  reason: null,
  provider: 'ollama-qwen',
  model: 'qwen2.5:1.5b',
  language: 'en',
  attempts: 0,
  createdAt: '2026-12-21T19:00:00Z',
  startedAt: null,
  finishedAt: null,
  dataAsOf: null,
  expiresAt: '2027-01-20T19:00:00Z',
  inputTokens: null,
  outputTokens: null,
  ...over,
});

export const aiAnswer = (result: Record<string, unknown> | null, over: Partial<AiTask> = {}, extra: Partial<AiTaskDetail> = {}): AiTaskDetail => ({
  task: aiTask({
    state: 'completed',
    startedAt: '2026-12-21T19:00:01Z',
    finishedAt: '2026-12-21T19:00:09Z',
    dataAsOf: '2026-12-21T18:00:00Z',
    ...over,
  }),
  result,
  stale: false,
  withheld: null,
  sources: [{ id: 'advisory', kind: 'advisory', url: 'https://osv.dev/vulnerability/GHSA-xxxx-yyyy-zzzz' }],
  truncated: [],
  generatedByAi: true,
  omitted: [],
  redactions: 0,
  ...extra,
});

/** AI switched off: the pages show no AI help at all. */
export const noAi: AiAssistClient = {
  getAiStatus: vi.fn(() => Promise.resolve(aiStatus(null))),
  requestAiTask: vi.fn(() => Promise.reject(new Error('not expected'))),
  getAiTask: vi.fn(() => Promise.reject(new Error('not expected'))),
  cancelAiTask: vi.fn(() => Promise.reject(new Error('not expected'))),
};

export const aiClient = (feature: AiFeatureKey, answer: AiTaskDetail, unavailableReason: AiUnavailable | null = null): AiAssistClient => ({
  getAiStatus: vi.fn(() => Promise.resolve(aiStatus(feature, unavailableReason))),
  requestAiTask: vi.fn(() => Promise.resolve(aiTask({ id: answer.task.id, feature }))),
  getAiTask: vi.fn(() => Promise.resolve(answer)),
  cancelAiTask: vi.fn(() => Promise.resolve(aiTask({ state: 'cancelled' }))),
});
