// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AiProfile, AiStatus, AiTask, AiTaskDetail } from '../api/ai';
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
  listAiProfiles: vi.fn().mockResolvedValue([]),
  createAiProfile: vi.fn().mockResolvedValue({}),
  updateAiProfile: vi.fn().mockResolvedValue({}),
  deleteAiProfile: vi.fn().mockResolvedValue(undefined),
  ...over,
});

const renderPage = (c: AiClient, locale: 'en' | 'pl' = 'en') =>
  render(
    <I18nProvider initialLocale={locale}>
      <AiSettings tenant={tenant} client={c} pollMs={1} />
    </I18nProvider>,
  );

describe('AiSettings', () => {
  it('shows AI off by default and says nothing else depends on it', async () => {
    renderPage(client());
    expect((await screen.findAllByText('Off for this organisation')).length).toBe(2);
    expect(screen.getAllByText('Off').length).toBeGreaterThan(0);
    expect(screen.getByText(/Without AI nothing else in Aftory changes/)).toBeTruthy();
    expect((screen.getByLabelText('Local and outside services') as HTMLInputElement).disabled).toBe(false);
    expect((screen.getByRole('button', { name: 'Test the connection' }) as HTMLButtonElement).disabled).toBe(true);
  });

  it('says when the operator switched AI off and offers no mode but off', async () => {
    renderPage(client({ getAiStatus: vi.fn().mockResolvedValue(status({ instanceEnabled: false, providers: [] })) }));
    expect(await screen.findByText(/switched off on this installation by its operator/)).toBeTruthy();
    expect((screen.getByLabelText('Local only') as HTMLInputElement).disabled).toBe(true);
    expect((screen.getByLabelText('Local and outside services') as HTMLInputElement).disabled).toBe(true);
  });

  it('saves local only with an adapter and features, sending the revision it showed', async () => {
    const c = client();
    renderPage(c);
    fireEvent.click(await screen.findByLabelText('Local only'));
    expect(screen.getByRole('combobox')).toBeTruthy();
    fireEvent.click(screen.getByRole('checkbox', { name: 'Connection test' }));
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() =>
      expect(c.saveAiSettings).toHaveBeenCalledWith('t1', {
        mode: 'local_only',
        provider: 'fake',
        features: ['connection_test'],
        revision: 0,
        featureProviders: {},
        consents: [],
        tasksPerDay: 0,
        tokensPerMonth: 0,
      }),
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
        { key: 'alert_explain', version: 1, roles: ['administrator'], dataClass: 'organisation', enabled: true, unavailableReason: 'budget_exhausted' },
      ],
    });
    renderPage(client({ getAiStatus: vi.fn().mockResolvedValue(gated) }));
    expect(await screen.findByText(/limit for today or this month is used up/)).toBeTruthy();
    expect(screen.getByRole('option', { name: 'ollama · qwen2.5:1.5b · Locally · With a real model' })).toBeTruthy();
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
    const table = await screen.findByRole('table', { name: 'Available adapters' });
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
    // With outside services allowed the external adapter is offered too, never the broken one.
    fireEvent.click(screen.getByLabelText('Local and outside services'));
    const all = within(screen.getByRole('combobox', { name: 'Adapter' }))
      .getAllByRole('option')
      .map((o) => o.textContent);
    expect(all).toHaveLength(4);
    expect(all.join(' ')).toMatch(/cloud · cloud-model · At an external service/);
    expect(all.join(' ')).not.toMatch(/broken/);
  });

  const external = status({
    mode: 'external_allowed',
    provider: '@team',
    enabledFeatures: ['connection_test', 'alert_explain'],
    revision: 5,
    updatedAt: '2026-12-21T10:00:00Z',
    tokensPerMonth: 50000,
    tasksPerDay: null,
    featureProviders: {},
    externalEndpoints: ['https://llm.example.test/v1', 'https://api.anthropic.example.test'],
    usage: {
      month: '2026-12',
      calls: 4,
      inputTokens: 3000,
      outputTokens: 600,
      estimatedTokens: 0,
      tokens: 3600,
      tasksToday: 2,
      tasksPerDay: 200,
      tokensPerMonth: 50000,
    },
    providers: [
      { kind: 'fake', type: 'synthetic', model: 'synthetic-rules-v1', support: 'validated', location: 'local', synthetic: true, owner: 'installation' },
      {
        kind: '@team',
        type: 'openai_compatible',
        model: 'team-model',
        support: 'validated_with_ollama',
        location: 'external',
        synthetic: false,
        owner: 'organisation',
      },
    ],
    features: [
      {
        key: 'connection_test',
        version: 1,
        roles: ['administrator'],
        dataClass: 'synthetic',
        enabled: true,
        unavailableReason: null,
        provider: '@team',
        externalCategories: ['synthetic_probe'],
        localOnlyCategories: [],
        consent: null,
      },
      {
        key: 'alert_explain',
        version: 1,
        roles: ['administrator', 'security-manager', 'operator'],
        dataClass: 'organisation',
        enabled: true,
        unavailableReason: 'consent_needed',
        provider: '@team',
        externalCategories: ['alert_counts', 'public_advisory'],
        localOnlyCategories: ['product_identity'],
        consent: null,
      },
    ],
  });

  const profile: AiProfile = {
    id: 'p1',
    name: 'team',
    kind: '@team',
    type: 'openai_compatible',
    baseUrl: 'https://llm.example.test/v1',
    model: 'team-model',
    apiVersion: null,
    keySet: true,
    keyUpdatedAt: '2026-12-21T09:00:00Z',
    revision: 2,
    createdAt: '2026-12-21T09:00:00Z',
    updatedAt: '2026-12-21T09:00:00Z',
  };

  it('asks for consent to exactly what an outside service gets, names what never leaves, and sends the limits', async () => {
    const c = client({ getAiStatus: vi.fn().mockResolvedValue(external) });
    renderPage(c);
    expect(await screen.findByText(/agree to what it sends to the outside service/)).toBeTruthy();
    expect(screen.getByText(/the public advisory/)).toBeTruthy();
    expect(screen.getByText("the product's name")).toBeTruthy();
    expect(screen.getByText(/2026-12: 3,600 of 50,000 tokens in 4 calls; today 2 of 200 tasks/)).toBeTruthy();
    fireEvent.click(screen.getByRole('checkbox', { name: /I agree that these data of the organisation are sent to @team/ }));
    fireEvent.change(screen.getByLabelText(/Tasks a day/), { target: { value: '20' } });
    fireEvent.change(screen.getByRole('combobox', { name: 'Adapter for Explain a security alert' }), { target: { value: 'fake' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() =>
      expect(c.saveAiSettings).toHaveBeenCalledWith('t1', {
        mode: 'external_allowed',
        provider: '@team',
        features: ['connection_test', 'alert_explain'],
        revision: 5,
        featureProviders: { alert_explain: 'fake' },
        consents: ['alert_explain'],
        tasksPerDay: 20,
        tokensPerMonth: 50000,
      }),
    );
  });

  it('adds the organisation’s own outside service at an allowed address with the key in a password field', async () => {
    const c = client({ getAiStatus: vi.fn().mockResolvedValue(external) });
    renderPage(c);
    fireEvent.click(await screen.findByText('Add an outside service'));
    const key = screen.getByLabelText('API key') as HTMLInputElement;
    expect(key.type).toBe('password');
    expect(key.autocomplete).toBe('off');
    const address = screen.getByRole('combobox', { name: 'Address' });
    expect(
      within(address)
        .getAllByRole('option')
        .map((o) => o.textContent),
    ).toEqual(['https://llm.example.test/v1', 'https://api.anthropic.example.test']);
    fireEvent.change(screen.getByLabelText(/^Name/), { target: { value: 'claude-team' } });
    fireEvent.change(screen.getByRole('combobox', { name: 'Service' }), { target: { value: 'anthropic' } });
    fireEvent.change(address, { target: { value: 'https://api.anthropic.example.test' } });
    fireEvent.change(screen.getAllByLabelText('Model').slice(-1)[0] as HTMLElement, { target: { value: 'team-model' } });
    fireEvent.change(key, { target: { value: 'synthetic-key-value' } });
    fireEvent.click(screen.getByRole('button', { name: 'Add' }));
    await waitFor(() =>
      expect(c.createAiProfile).toHaveBeenCalledWith('t1', {
        name: 'claude-team',
        type: 'anthropic',
        baseUrl: 'https://api.anthropic.example.test',
        model: 'team-model',
        apiKey: 'synthetic-key-value',
        apiVersion: null,
      }),
    );
  });

  it('lists the own services without a key, and explains why one in use cannot be removed', async () => {
    const c = client({
      getAiStatus: vi.fn().mockResolvedValue(external),
      listAiProfiles: vi.fn().mockResolvedValue([profile]),
      deleteAiProfile: vi.fn().mockRejectedValue(new ApiError(409, 'in_use', undefined, 'in_use')),
    });
    renderPage(c);
    const table = await screen.findByRole('table', { name: 'Your own outside services' });
    expect(within(table).getByText('https://llm.example.test/v1')).toBeTruthy();
    expect(within(table).getByText(/Set, changed/)).toBeTruthy();
    fireEvent.click(within(table).getByRole('button', { name: 'Remove @team' }));
    // The first click only asks.
    expect(c.deleteAiProfile).not.toHaveBeenCalled();
    fireEvent.click(within(within(table).getByRole('group', { name: 'Remove the model “@team”?' })).getByRole('button', { name: 'Remove' }));
    expect((await screen.findByRole('alert')).textContent).toContain('still use this service');
  });

  it('rotates a key with the revision it showed, keeping the key out of the page', async () => {
    const c = client({ getAiStatus: vi.fn().mockResolvedValue(external), listAiProfiles: vi.fn().mockResolvedValue([profile]) });
    renderPage(c);
    const table = await screen.findByRole('table', { name: 'Your own outside services' });
    fireEvent.click(within(table).getByText('Change'));
    const form = within(table).getByRole('form', { name: 'Change @team' });
    fireEvent.change(within(form).getByLabelText(/New API key/), { target: { value: 'rotated-synthetic' } });
    fireEvent.click(within(form).getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(c.updateAiProfile).toHaveBeenCalledWith('t1', 'p1', { model: 'team-model', apiKey: 'rotated-synthetic', revision: 2 }));
  });

  it('says when the operator allows no outside address', async () => {
    renderPage(client({ getAiStatus: vi.fn().mockResolvedValue({ ...external, externalEndpoints: [] }) }));
    expect(await screen.findByText(/has not allowed any outside address/)).toBeTruthy();
    expect(screen.queryByText('Add an outside service')).toBeNull();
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
    expect(screen.getByRole('table', { name: 'Dostępne adaptery' })).toBeTruthy();
    expect(screen.getByText('Własne usługi zewnętrzne')).toBeTruthy();
    expect(screen.getByText('Stałe reguły, to nie model')).toBeTruthy();
  });
});
