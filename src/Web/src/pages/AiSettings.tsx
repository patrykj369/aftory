// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// AI (PSCP-093, docs/71): the administrator chooses whether the organisation uses AI at all, with which local adapter,
// and for which features. Off by default. The server decides what is allowed (operator switch, local only, privacy
// gate, circuit); this page shows its answer and the reason for anything unavailable, and runs the connection test.
import { useEffect, useRef, useState, type FormEvent } from 'react';
import * as aiApi from '../api/ai';
import { aiSupportLevels, finished, type AiMode, type AiProvider, type AiStatus, type AiTask, type AiTaskDetail } from '../api/ai';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { MetricStrip } from '../components/Metric';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

export type AiClient = Pick<typeof aiApi, 'getAiStatus' | 'saveAiSettings' | 'requestAiTask' | 'getAiTask' | 'listAiTasks'>;

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: AiStatus };

const knownCodes = [
  'ai_disabled',
  'feature_disabled',
  'provider_missing',
  'provider_not_local',
  'privacy_gate',
  'circuit_open',
  'queue_full',
  'external_not_available',
  'changed',
  'role',
];

const stateTag = (state: AiTask['state']) =>
  state === 'completed'
    ? 'tag tag--verified'
    : state === 'failed'
      ? 'tag tag--affected'
      : state === 'queued' || state === 'running'
        ? 'tag tag--info'
        : 'tag tag--review';

/** Organisation page for administrators: AI mode, adapter, features and the connection test. */
export function AiSettings({ tenant, client = aiApi, pollMs = 1500 }: { tenant: Membership; client?: AiClient; pollMs?: number }) {
  const { t } = useI18n();
  const [load, setLoad] = useState<Load>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  // Kept here: saving changes the revision, which gives the form a fresh state.
  const [saved, setSaved] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    client.getAiStatus(tenant.tenantId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  const refresh = () => setVersion((v) => v + 1);

  return (
    <>
      <header className="page-header">
        <h1>{t('ai.title')}</h1>
        <p className="lead">{t('ai.lead')}</p>
      </header>

      {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {load.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('ai.failed')}
        </p>
      )}
      {load.kind === 'ready' && (
        <>
          <StatusPanel status={load.value} />
          <AdaptersPanel status={load.value} />
          <SettingsForm
            key={load.value.revision}
            tenant={tenant}
            client={client}
            status={load.value}
            saved={saved}
            onSaving={() => setSaved(false)}
            onSaved={(value) => {
              setSaved(true);
              setLoad({ kind: 'ready', value });
            }}
          />
          <ConnectionTest tenant={tenant} client={client} status={load.value} pollMs={pollMs} onFinished={refresh} />
          <RecentTasks key={version} tenant={tenant} client={client} />
        </>
      )}
    </>
  );
}

function StatusPanel({ status }: { status: AiStatus }) {
  const { t, formatDateTime } = useI18n();
  const on = status.instanceEnabled && status.mode !== 'disabled';
  const counts = status.last7Days;
  return (
    <section className="panel" aria-labelledby="ai-status">
      <h2 id="ai-status">{t('ai.status')}</h2>
      <p>
        <span className={on ? 'tag tag--verified' : 'tag tag--unknown'}>{t(on ? 'ai.state.on' : 'ai.state.off')}</span>{' '}
        <span className="hint">{t(`ai.mode.${status.mode}` as MessageKey)}</span>
        {status.revision > 0 && status.updatedAt && (
          <span className="hint">
            {' '}
            · {t('ai.revision').replace('{n}', String(status.revision))}, <time dateTime={status.updatedAt}>{formatDateTime(new Date(status.updatedAt))}</time>
          </span>
        )}
      </p>
      {!status.instanceEnabled && (
        <p className="notice" role="status">
          {t('ai.instanceOff')}
        </p>
      )}
      {status.circuitOpenUntil && (
        <p className="notice" role="status">
          {t('ai.circuit').replace('{time}', formatDateTime(new Date(status.circuitOpenUntil)))}
        </p>
      )}
      {!on && <p className="hint">{t('ai.withoutAi')}</p>}
      <MetricStrip
        label={t('ai.counts')}
        items={[
          { key: 'queued', label: t('ai.count.queued'), value: status.queued },
          { key: 'running', label: t('ai.count.running'), value: status.running },
          { key: 'completed', label: t('ai.count.completed'), value: counts.completed ?? 0 },
          { key: 'failed', label: t('ai.count.failed'), value: counts.failed ?? 0, attention: 'affected' },
          { key: 'unavailable', label: t('ai.count.unavailable'), value: (counts.unavailable ?? 0) + (counts.cancelled ?? 0), attention: 'review' },
        ]}
      />
      {status.inputTokens7Days !== null && status.outputTokens7Days !== null && (status.inputTokens7Days > 0 || status.outputTokens7Days > 0) && (
        <p className="hint">{t('ai.tokens').replace('{in}', String(status.inputTokens7Days)).replace('{out}', String(status.outputTokens7Days))}</p>
      )}
    </section>
  );
}

const aiTypes = ['synthetic', 'ollama', 'openai_compatible', 'openai', 'azure_openai', 'anthropic', 'gemini'];

const typeText = (t: (k: MessageKey) => string, type: string) => (aiTypes.includes(type) ? t(`ai.type.${type}` as MessageKey) : type);

const supportTag = (p: AiProvider) =>
  p.synthetic ? 'tag tag--info' : p.support === 'validated' ? 'tag tag--verified' : p.support === 'validated_with_ollama' ? 'tag tag--info' : 'tag tag--review';

// The synthetic adapter is "validated" as code, but it is not a model: it says so instead.
const supportText = (t: (k: MessageKey) => string, p: AiProvider) =>
  p.synthetic ? t('ai.support.synthetic') : (aiSupportLevels as readonly string[]).includes(p.support) ? t(`ai.support.${p.support}` as MessageKey) : p.support;

/** What the operator configured: each adapter's service, model, where it runs and how far it was tested (docs/72 §5). */
function AdaptersPanel({ status }: { status: AiStatus }) {
  const { t } = useI18n();
  return (
    <section className="panel" aria-labelledby="ai-adapters">
      <h2 id="ai-adapters">{t('ai.adapters')}</h2>
      <p className="hint">{t('ai.adapters.lead')}</p>
      {status.providers.length === 0 ? (
        <p className="hint">{t('ai.adapters.none')}</p>
      ) : (
        <div className="table-wrap">
          <table className="table table--stack">
            <caption className="visually-hidden">{t('ai.adapters')}</caption>
            <thead>
              <tr>
                <th scope="col">{t('ai.adapters.name')}</th>
                <th scope="col">{t('ai.adapters.type')}</th>
                <th scope="col">{t('ai.adapters.model')}</th>
                <th scope="col">{t('ai.adapters.where')}</th>
                <th scope="col">{t('ai.adapters.support')}</th>
              </tr>
            </thead>
            <tbody>
              {status.providers.map((p) => (
                <tr key={p.kind}>
                  <td data-label={t('ai.adapters.name')} className="mono">
                    {p.kind}
                  </td>
                  <td data-label={t('ai.adapters.type')}>{typeText(t, p.type)}</td>
                  <td data-label={t('ai.adapters.model')} className="mono">
                    {p.model ?? '—'}
                  </td>
                  <td data-label={t('ai.adapters.where')}>{t(p.location === 'local' ? 'ai.where.local' : 'ai.where.external')}</td>
                  <td data-label={t('ai.adapters.support')}>
                    <span className={supportTag(p)}>{supportText(t, p)}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {status.providerProblems.length > 0 && (
        <div className="notice" role="status">
          <p>{t('ai.adapters.problems')}</p>
          <ul>
            {status.providerProblems.map((p) => (
              <li key={`${p.name}:${p.problem}`}>
                <span className="mono">{p.name}</span>: <span className="mono">{p.problem}</span>
              </li>
            ))}
          </ul>
        </div>
      )}
    </section>
  );
}

function SettingsForm({
  tenant,
  client,
  status,
  saved,
  onSaving,
  onSaved,
}: {
  tenant: Membership;
  client: AiClient;
  status: AiStatus;
  saved: boolean;
  onSaving: () => void;
  onSaved: (s: AiStatus) => void;
}) {
  const { t } = useI18n();
  const [mode, setMode] = useState<AiMode>(status.mode);
  const [provider, setProvider] = useState<string>(status.provider ?? status.providers.find((p) => p.location === 'local')?.kind ?? '');
  const [features, setFeatures] = useState<string[]>(status.enabledFeatures);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const local = status.providers.filter((p) => p.location === 'local');
  const toggle = (key: string) => setFeatures((fs) => (fs.includes(key) ? fs.filter((f) => f !== key) : [...fs, key]));

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    onSaving();
    client.saveAiSettings(tenant.tenantId, { mode, provider: mode === 'disabled' ? null : provider || null, features, revision: status.revision }).then(
      (value) => {
        setBusy(false);
        onSaved(value);
      },
      (err: unknown) => {
        setBusy(false);
        const code = err instanceof ApiError ? err.code : undefined;
        setError(code && knownCodes.includes(code) ? t(`ai.code.${code}` as MessageKey) : t('ai.saveFailed'));
      },
    );
  };

  return (
    <section className="panel" aria-labelledby="ai-settings">
      <h2 id="ai-settings">{t('ai.settings')}</h2>
      <form className="form" onSubmit={submit}>
        <fieldset className="roles">
          <legend>{t('ai.modeLabel')}</legend>
          {(['disabled', 'local_only', 'external_allowed'] as AiMode[]).map((m) => (
            <label key={m} className="check">
              <input
                type="radio"
                name="ai-mode"
                value={m}
                checked={mode === m}
                disabled={m === 'external_allowed' || (m === 'local_only' && !status.instanceEnabled)}
                onChange={() => setMode(m)}
              />
              {t(`ai.mode.${m}` as MessageKey)}
            </label>
          ))}
        </fieldset>
        <p className="hint">{t('ai.externalLater')}</p>

        {mode === 'local_only' && (
          <label className="field">
            <span>{t('ai.provider')}</span>
            {local.length === 0 ? (
              <span className="hint">{t('ai.noProviders')}</span>
            ) : (
              <select value={provider} onChange={(e) => setProvider(e.target.value)}>
                {local.map((p) => (
                  <option key={p.kind} value={p.kind}>
                    {p.kind} · {p.synthetic ? t('ai.provider.synthetic') : `${p.model ?? typeText(t, p.type)} · ${supportText(t, p)}`}
                  </option>
                ))}
              </select>
            )}
          </label>
        )}

        <fieldset className="roles ai-features">
          <legend>{t('ai.features')}</legend>
          {status.features.map((f) => (
            <div key={f.key} className="ai-feature">
              <label className="check">
                <input type="checkbox" checked={features.includes(f.key)} onChange={() => toggle(f.key)} />
                {t(`ai.feature.${f.key}` as MessageKey)}
              </label>
              <p className="hint">
                {t(`ai.feature.${f.key}.what` as MessageKey)} {t(f.dataClass === 'organisation' ? 'ai.data.organisation' : 'ai.data.synthetic')}
              </p>
              {f.enabled && f.unavailableReason && f.unavailableReason !== 'feature_disabled' && (
                <p className="observation__sub">
                  <span className="tag tag--review">{t('ai.unavailable')}</span> {t(`ai.code.${f.unavailableReason}` as MessageKey)}
                </p>
              )}
            </div>
          ))}
        </fieldset>

        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        {saved && (
          <p className="hint" role="status">
            {t('ai.saved')}
          </p>
        )}
        <div className="actions-row">
          <button type="submit" className="button-primary" disabled={busy}>
            {t('ai.save')}
          </button>
        </div>
        <p className="hint">{t('ai.switchOffStops')}</p>
      </form>
    </section>
  );
}

function ConnectionTest({
  tenant,
  client,
  status,
  pollMs,
  onFinished,
}: {
  tenant: Membership;
  client: AiClient;
  status: AiStatus;
  pollMs: number;
  onFinished: () => void;
}) {
  const { t, locale } = useI18n();
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<AiTaskDetail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const alive = useRef(true);
  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  const feature = status.features.find((f) => f.key === 'connection_test');
  const blocked = !feature || !feature.enabled || feature.unavailableReason !== null;

  const run = async () => {
    setBusy(true);
    setError(null);
    setResult(null);
    try {
      const task = await client.requestAiTask(tenant.tenantId, 'connection_test', null, locale);
      let detail = await client.getAiTask(tenant.tenantId, task.id);
      for (let i = 0; i < 80 && !finished(detail.task.state) && alive.current; i++) {
        await new Promise((r) => setTimeout(r, pollMs));
        detail = await client.getAiTask(tenant.tenantId, task.id);
      }
      if (!alive.current) return;
      setResult(detail);
      onFinished();
    } catch (err) {
      if (!alive.current) return;
      const code = err instanceof ApiError ? err.code : undefined;
      setError(code && knownCodes.includes(code) ? t(`ai.code.${code}` as MessageKey) : t('ai.testFailed'));
    } finally {
      if (alive.current) setBusy(false);
    }
  };

  const seconds = (task: AiTask) =>
    task.startedAt && task.finishedAt ? ((new Date(task.finishedAt).getTime() - new Date(task.startedAt).getTime()) / 1000).toFixed(1) : '—';

  return (
    <section className="panel" aria-labelledby="ai-test">
      <h2 id="ai-test">{t('ai.test')}</h2>
      <p className="hint">{t('ai.test.lead')}</p>
      {blocked && <p className="hint">{t('ai.test.blocked')}</p>}
      <div className="actions-row">
        <button type="button" className="button-secondary" disabled={blocked || busy} onClick={() => void run()}>
          {busy ? t('ai.test.running') : t('ai.test.run')}
        </button>
      </div>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {result && (
        <p role="status">
          <span className={stateTag(result.task.state)}>{t(`ai.taskState.${result.task.state}` as MessageKey)}</span>{' '}
          {result.task.state === 'completed'
            ? t('ai.test.ok')
                .replace('{provider}', result.task.provider)
                .replace('{model}', result.task.model ?? '—')
                .replace('{s}', seconds(result.task))
            : reasonText(t, result.task.reason)}
        </p>
      )}
    </section>
  );
}

const reasonText = (t: (k: MessageKey) => string, reason: string | null) => {
  if (!reason) return t('ai.reason.none');
  if (reason.startsWith('invalid_output:')) return `${t('ai.reason.invalid_output')} (${reason.slice('invalid_output:'.length)})`;
  const known = [
    'timeout',
    'rate_limited',
    'provider_error',
    'provider_refused',
    'auth_failed',
    'model_missing',
    'redirect_refused',
    'egress_refused',
    'bad_response',
    'policy_changed',
    'access_revoked',
    'cancelled_by_person',
    'feature_changed',
    'ai_disabled',
    'circuit_open',
  ];
  return known.includes(reason) ? t(`ai.reason.${reason}` as MessageKey) : reason;
};

function RecentTasks({ tenant, client }: { tenant: Membership; client: AiClient }) {
  const { t, formatDateTime } = useI18n();
  const [tasks, setTasks] = useState<AiTask[] | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listAiTasks(tenant.tenantId, controller.signal).then(
      (items) => setTasks(items.slice(0, 10)),
      () => !controller.signal.aborted && setTasks([]),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  if (!tasks || tasks.length === 0) return null;
  return (
    <section className="panel" aria-labelledby="ai-recent">
      <h2 id="ai-recent">{t('ai.recent')}</h2>
      <p className="hint">{t('ai.recent.lead')}</p>
      <div className="table-wrap">
        <table className="table table--stack">
          <caption className="visually-hidden">{t('ai.recent')}</caption>
          <thead>
            <tr>
              <th scope="col">{t('ai.recent.feature')}</th>
              <th scope="col">{t('ai.recent.state')}</th>
              <th scope="col">{t('ai.recent.provider')}</th>
              <th scope="col">{t('ai.recent.asked')}</th>
            </tr>
          </thead>
          <tbody>
            {tasks.map((task) => (
              <tr key={task.id}>
                <td data-label={t('ai.recent.feature')}>{t(`ai.feature.${task.feature}` as MessageKey)}</td>
                <td data-label={t('ai.recent.state')}>
                  <span className={stateTag(task.state)}>{t(`ai.taskState.${task.state}` as MessageKey)}</span>
                  {task.reason && <span className="observation__sub">{reasonText(t, task.reason)}</span>}
                </td>
                <td data-label={t('ai.recent.provider')} className="mono">
                  {task.provider}
                </td>
                <td data-label={t('ai.recent.asked')}>
                  <time dateTime={task.createdAt}>{formatDateTime(new Date(task.createdAt))}</time>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}
