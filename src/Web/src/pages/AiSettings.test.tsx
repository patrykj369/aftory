// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AiStatus, AiTask, AiTaskDetail } from '../api/ai';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { I18nProvider } from '../i18n/I18nProvider';
import { AiSettings, type AiClient } from './AiSettings';

afterEach(cleanup);

const tenant: Membership = { tenantId: 't1', slug: 'acme', name: 'Acme', roles: ['administrator'] };

const status = (over: Partial<AiStatus> = {}): AiStatus => ({
  instanceEnabled: true,
  mode: 'disabled',
  provider: null,
  enabledFeatures: [],
  revision: 0,
  updatedAt: null,
  providers: [{ kind: 'fake', type: 'synthetic', model: 'synthetic-rules-v1', support: 'validated', location: 'local', synthetic: true }],
  providerProblems: [],
  features: [
    { key: 'connection_test', version: 1, roles: ['administrator'], dataClass: 'synthetic', enabled: false, unavailableReason: 'feature_disabled' },
    {
      key: 'alert_explain',
      version: 1,
      roles: ['administrator', 'security-manager', 'operator'],
      dataClass: 'organisation',
      enabled: false,
      unavailableReason: 'feature_disabled',
    },
  ],
  circuitOpenUntil: null,
  queued: 0,
  running: 0,
  last7Days: {},
  inputTokens7Days: null,
  outputTokens7Days: null,
  ...over,
});

const enabled = status({
  mode: 'local_only',
  provider: 'fake',
  enabledFeatures: ['connection_test'],
  revision: 3,
  updatedAt: '2026-12-20T17:00:00Z',
  features: [
    { key: 'connection_test', version: 1, roles: ['administrator'], dataClass: 'synthetic', enabled: true, unavailableReason: null },
    {
      key: 'alert_explain',
      version: 1,
      roles: ['administrator', 'security-manager', 'operator'],
      dataClass: 'organisation',
      enabled: false,
      unavailableReason: 'feature_disabled',
    },
  ],
});

const task = (over: Partial<AiTask> = {}): AiTask => ({
  id: 'k1',
  feature: 'connection_test',
  featureVersion: 1,
  refs: {},
  state: 'queued',
  reason: null,
  provider: 'fake',
  model: null,
  language: 'en',
  attempts: 0,
  createdAt: '2026-12-20T17:01:00Z',
  startedAt: null,
  finishedAt: null,
  dataAsOf: null,
  expiresAt: '2027-01-19T17:01:00Z',
  inputTokens: null,
  outputTokens: null,
  ...over,
});

const detail = (t: AiTask): AiTaskDetail => ({ task: t, result: null, stale: false, withheld: null, sources: [], truncated: [], generatedByAi: false });

const client = (over: Partial<AiClient> = {}): AiClient => ({
  getAiStatus: vi.fn().mockResolvedValue(status()),
  saveAiSettings: vi.fn().mockResolvedValue(enabled),
  requestAiTask: vi.fn().mockResolvedValue(task()),
  getAiTask: vi.fn().mockResolvedValue(detail(task())),
  listAiTasks: vi.fn().mockResolvedValue([]),
  ...over,
});

const renderPage = (c: AiClient, locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <AiSettings tenant={tenant} client={c} pollMs={1} />
    </I18nProvider>,
  );

describe('AiSettings', () => {
  it('shows AI off by default, says nothing else depends on it and keeps external providers closed', async () => {
    renderPage(client());
    expect((await screen.findAllByText('Off for this organisation')).length).toBe(2);
    expect(screen.getAllByText('Off').length).toBeGreaterThan(0);
    expect(screen.getByText(/Without AI nothing else in Aftory changes/)).toBeTruthy();
    expect((screen.getByLabelText('External provider') as HTMLInputElement).disabled).toBe(true);
    expect((screen.getByRole('button', { name: 'Test the connection' }) as HTMLButtonElement).disabled).toBe(true);
  });

  it('says when the operator switched AI off and does not offer local only', async () => {
    renderPage(client({ getAiStatus: vi.fn().mockResolvedValue(status({ instanceEnabled: false, providers: [] })) }));
    expect(await screen.findByText(/switched off on this installation by its operator/)).toBeTruthy();
    expect((screen.getByLabelText('Local only') as HTMLInputElement).disabled).toBe(true);
  });

  it('saves local only with an adapter and features, sending the revision it showed', async () => {
    const c = client();
    renderPage(c);
    fireEvent.click(await screen.findByLabelText('Local only'));
    expect(screen.getByRole('combobox')).toBeTruthy();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Connection test' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() =>
      expect(c.saveAiSettings).toHaveBeenCalledWith('t1', { mode: 'local_only', provider: 'fake', features: ['connection_test'], revision: 0 }),
    );
    expect(await screen.findByText('Saved.')).toBeTruthy();
    expect(await screen.findByText('On')).toBeTruthy();
  });

  it('explains a refusal by its code', async () => {
    const c = client({ saveAiSettings: vi.fn().mockRejectedValue(new ApiError(409, 'changed', undefined, 'changed')) });
    renderPage(c);
    fireEvent.click(await screen.findByLabelText('Local only'));
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    expect((await screen.findByRole('alert')).textContent).toContain('Someone changed the settings meanwhile');
  });

  it('shows why a switched-on feature cannot run', async () => {
    const gated = status({
      ...enabled,
      enabledFeatures: ['connection_test', 'alert_explain'],
      providers: [{ kind: 'ollama', type: 'ollama', model: 'qwen2.5:1.5b', support: 'validated', location: 'local', synthetic: false }],
      provider: 'ollama',
      features: [
        { key: 'connection_test', version: 1, roles: ['administrator'], dataClass: 'synthetic', enabled: true, unavailableReason: null },
        { key: 'alert_explain', version: 1, roles: ['administrator'], dataClass: 'organisation', enabled: true, unavailableReason: 'privacy_gate' },
      ],
    });
    renderPage(client({ getAiStatus: vi.fn().mockResolvedValue(gated) }));
    expect(await screen.findByText(/runs only on the synthetic adapter/)).toBeTruthy();
    expect(screen.getByRole('option', { name: 'ollama · qwen2.5:1.5b · With a real model' })).toBeTruthy();
  });

  it('runs the connection test until the task ends and shows the outcome', async () => {
    const done = task({ state: 'completed', model: 'synthetic-rules-v1', startedAt: '2026-12-20T17:01:01.000Z', finishedAt: '2026-12-20T17:01:01.400Z' });
    const getAiTask = vi
      .fn()
      .mockResolvedValueOnce(detail(task()))
      .mockResolvedValueOnce(detail(task({ state: 'running' })))
      .mockResolvedValue(detail(done));
    const c = client({ getAiStatus: vi.fn().mockResolvedValue(enabled), getAiTask });
    renderPage(c);
    fireEvent.click(await screen.findByRole('button', { name: 'Test the connection' }));
    const outcome = await screen.findByText(/answered in the expected shape/);
    expect(outcome.textContent).toContain('fake answered in the expected shape in 0.4 s (model synthetic-rules-v1).');
    expect(c.requestAiTask).toHaveBeenCalledWith('t1', 'connection_test', null, 'en');
    expect(getAiTask).toHaveBeenCalledTimes(3);
  });

  it('names a failed test by its reason, and the circuit when it is open', async () => {
    const failed = task({ state: 'failed', reason: 'invalid_output:not_json' });
    const c = client({
      getAiStatus: vi.fn().mockResolvedValue({ ...enabled, circuitOpenUntil: '2026-12-20T17:10:00Z' }),
      getAiTask: vi.fn().mockResolvedValue(detail(failed)),
    });
    renderPage(c);
    expect(await screen.findByText(/does not call it again until/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Test the connection' }));
    expect(await screen.findByText(/refused by validation \(not_json\)/)).toBeTruthy();
  });

  it('lists the person’s recent tasks with their state in words', async () => {
    const c = client({ listAiTasks: vi.fn().mockResolvedValue([task({ state: 'cancelled', reason: 'policy_changed' })]) });
    renderPage(c);
    const table = await screen.findByRole('table', { name: 'Your recent AI tasks' });
    expect(within(table).getByText('Stopped')).toBeTruthy();
    expect(within(table).getByText(/settings changed/)).toBeTruthy();
  });

  it('lists the operator’s adapters with how far each was tested, and profiles with a mistake without offering them', async () => {
    const configured = status({
      providers: [
        { kind: 'fake', type: 'synthetic', model: 'synthetic-rules-v1', support: 'validated', location: 'local', synthetic: true },
        { kind: 'lab-ollama', type: 'ollama', model: 'qwen2.5:1.5b', support: 'validated', location: 'local', synthetic: false },
        { kind: 'lan-vllm', type: 'openai_compatible', model: 'lan-model', support: 'validated_with_ollama', location: 'local', synthetic: false },
        { kind: 'cloud', type: 'anthropic', model: 'cloud-model', support: 'contract', location: 'external', synthetic: false },
      ],
      providerProblems: [{ name: 'broken', problem: 'baseUrl: external adapters need https' }],
    });
    renderPage(client({ getAiStatus: vi.fn().mockResolvedValue(configured) }));
    const table = await screen.findByRole('table', { name: 'Adapters on this installation' });
    const row = (name: string) => within(table).getByText(name).closest('tr') as HTMLElement;
    expect(within(row('lab-ollama')).getByText('With a real model').className).toContain('tag--verified');
    expect(within(row('fake')).getByText('Fixed rules, not a model')).toBeTruthy();
    expect(within(row('lan-vllm')).getByText('Protocol tested with Ollama only')).toBeTruthy();
    expect(within(row('lan-vllm')).getByText('OpenAI-compatible server')).toBeTruthy();
    expect(within(row('cloud')).getByText('Against recorded answers only, not live').className).toContain('tag--review');
    expect(within(row('cloud')).getByText('At an external service')).toBeTruthy();
    expect(screen.getByText(/mistake in the operator’s configuration|mistake in the operator's configuration/)).toBeTruthy();
    expect(screen.getByText('baseUrl: external adapters need https')).toBeTruthy();
    fireEvent.click(screen.getByLabelText('Local only'));
    const offered = within(screen.getByRole('combobox'))
      .getAllByRole('option')
      .map((o) => o.textContent);
    expect(offered).toHaveLength(3);
    expect(offered.join(' ')).not.toMatch(/broken|cloud/);
  });

  it('names the new adapter failures in words', async () => {
    const c = client({
      getAiStatus: vi.fn().mockResolvedValue(enabled),
      listAiTasks: vi.fn().mockResolvedValue([task({ state: 'failed', reason: 'egress_refused' }), task({ id: 'k2', state: 'failed', reason: 'auth_failed' })]),
    });
    renderPage(c);
    const table = await screen.findByRole('table', { name: 'Your recent AI tasks' });
    expect(within(table).getByText(/outside the networks the operator allowed/)).toBeTruthy();
    expect(within(table).getByText(/refused its credentials/)).toBeTruthy();
  });

  it('is translated into Polish', async () => {
    renderPage(client(), 'pl');
    expect((await screen.findAllByText('Wyłączone dla tej organizacji')).length).toBe(2);
    expect(screen.getByRole('button', { name: 'Przetestuj połączenie' })).toBeTruthy();
    expect(screen.getByRole('table', { name: 'Adaptery w tej instalacji' })).toBeTruthy();
    expect(screen.getByText('Stałe reguły, to nie model')).toBeTruthy();
  });
});
