// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// AI (PSCP-093, docs/71; privacy and limits PSCP-095, docs/73): the administrator chooses whether the organisation uses
// AI at all, with which adapters, for which features, what data may go to an outside service and how much it may use.
// Off by default. The server decides what is allowed (operator switch, mode, consent, limits, circuit); this page shows
// its answer and the reason for anything unavailable, manages the organisation's own outside adapters without ever
// showing a key, and runs the connection test.
import { useEffect, useRef, useState, type FormEvent } from 'react';
import * as aiApi from '../api/ai';
import {
  aiProfileTypes,
  aiSupportLevels,
  finished,
  type AiFeature,
  type AiMode,
  type AiProfile,
  type AiProvider,
  type AiStatus,
  type AiTask,
  type AiTaskDetail,
  type AiUsage,
} from '../api/ai';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { AddForm } from '../components/AddForm';
import { MetricStrip } from '../components/Metric';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

export type AiClient = Pick<
  typeof aiApi,
  | 'getAiStatus'
  | 'saveAiSettings'
  | 'requestAiTask'
  | 'getAiTask'
  | 'listAiTasks'
  | 'listAiProfiles'
  | 'createAiProfile'
  | 'updateAiProfile'
  | 'deleteAiProfile'
>;

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: AiStatus };

const knownCodes = [
  'ai_disabled',
  'feature_disabled',
  'provider_missing',
  'provider_not_local',
  'budget_needed',
  'consent_needed',
  'budget_exhausted',
  'circuit_open',
  'queue_full',
  'changed',
  'role',
  'endpoint_not_allowed',
  'too_many',
  'name_taken',
  'in_use',
];

const codeText = (t: (k: MessageKey) => string, err: unknown, fallback: MessageKey) => {
  const code = err instanceof ApiError ? err.code : undefined;
  return code && knownCodes.includes(code) ? t(`ai.code.${code}` as MessageKey) : t(fallback);
};

const categoryKeys = ['synthetic_probe', 'public_advisory', 'alert_counts', 'product_identity'];

const categoryText = (t: (k: MessageKey) => string, c: string) => (categoryKeys.includes(c) ? t(`ai.category.${c}` as MessageKey) : c);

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
          <OwnAdapters key={`own-${version}`} tenant={tenant} client={client} status={load.value} onChanged={refresh} />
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
      {status.usage && <UsageLine usage={status.usage} />}
    </section>
  );
}

/** This month's tokens and today's tasks against the organisation's limits (docs/73 §4). */
function UsageLine({ usage: u }: { usage: AiUsage }) {
  const { t, locale } = useI18n();
  const formatNumber = (n: number) => n.toLocaleString(locale === 'pl' ? 'pl-PL' : 'en-GB');
  const tokens =
    u.tokensPerMonth !== null
      ? t('ai.usage.tokensOf').replace('{n}', formatNumber(u.tokens)).replace('{max}', formatNumber(u.tokensPerMonth))
      : t('ai.usage.tokens').replace('{n}', formatNumber(u.tokens));
  return (
    <p className="hint">
      {t('ai.usage')
        .replace('{month}', u.month)
        .replace('{tokens}', tokens)
        .replace('{calls}', formatNumber(u.calls))
        .replace('{today}', formatNumber(u.tasksToday))
        .replace('{perDay}', formatNumber(u.tasksPerDay))}
      {u.estimatedTokens > 0 && ` ${t('ai.usage.estimated').replace('{n}', formatNumber(u.estimatedTokens))}`}
    </p>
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
                <th scope="col">{t('ai.adapters.owner')}</th>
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
                  <td data-label={t('ai.adapters.owner')}>{t(p.owner === 'organisation' ? 'ai.owner.organisation' : 'ai.owner.installation')}</td>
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

/** The organisation's own outside adapters (BYOK, docs/73 §2): only at addresses the operator allows; the key is never shown. */
function OwnAdapters({ tenant, client, status, onChanged }: { tenant: Membership; client: AiClient; status: AiStatus; onChanged: () => void }) {
  const { t, formatDateTime } = useI18n();
  const [profiles, setProfiles] = useState<AiProfile[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const endpoints = status.externalEndpoints ?? [];

  useEffect(() => {
    const controller = new AbortController();
    client.listAiProfiles(tenant.tenantId, controller.signal).then(
      (items) => setProfiles(items),
      () => !controller.signal.aborted && setProfiles([]),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const remove = (p: AiProfile) => {
    setError(null);
    client.deleteAiProfile(tenant.tenantId, p.id).then(onChanged, (err: unknown) => setError(codeText(t, err, 'ai.own.failed')));
  };

  return (
    <section className="panel" aria-labelledby="ai-own">
      <h2 id="ai-own">{t('ai.own')}</h2>
      <p className="hint">{t('ai.own.lead')}</p>
      {profiles && profiles.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <caption className="visually-hidden">{t('ai.own')}</caption>
            <thead>
              <tr>
                <th scope="col">{t('ai.adapters.name')}</th>
                <th scope="col">{t('ai.adapters.type')}</th>
                <th scope="col">{t('ai.own.address')}</th>
                <th scope="col">{t('ai.adapters.model')}</th>
                <th scope="col">{t('ai.own.key')}</th>
                <th scope="col">
                  <span className="visually-hidden">{t('ai.own.actions')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {profiles.map((p) => (
                <tr key={p.id}>
                  <td data-label={t('ai.adapters.name')} className="mono">
                    {p.kind}
                  </td>
                  <td data-label={t('ai.adapters.type')}>{typeText(t, p.type)}</td>
                  <td data-label={t('ai.own.address')}>
                    <span className="mono">{p.baseUrl}</span>
                    {p.endpointAllowed === false && <span className="observation__sub">{t('ai.own.endpointGone')}</span>}
                  </td>
                  <td data-label={t('ai.adapters.model')} className="mono">
                    {p.model}
                  </td>
                  <td data-label={t('ai.own.key')}>
                    {t('ai.own.keySet')}{' '}
                    <span className="hint">
                      <time dateTime={p.keyUpdatedAt}>{formatDateTime(new Date(p.keyUpdatedAt))}</time>
                    </span>
                  </td>
                  <td data-label={t('ai.own.actions')}>
                    <RotateKey tenant={tenant} client={client} profile={p} onChanged={onChanged} />
                    <button type="button" className="button-quiet" onClick={() => remove(p)} aria-label={t('ai.own.remove').replace('{name}', p.kind)}>
                      {t('ai.own.removeShort')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      {endpoints.length === 0 ? (
        <p className="hint">{t('ai.own.noEndpoints')}</p>
      ) : (
        <AddForm label={t('ai.own.add')}>
          <AddProfile tenant={tenant} client={client} endpoints={endpoints} onAdded={onChanged} />
        </AddForm>
      )}
    </section>
  );
}

function AddProfile({ tenant, client, endpoints, onAdded }: { tenant: Membership; client: AiClient; endpoints: string[]; onAdded: () => void }) {
  const { t } = useI18n();
  const [name, setName] = useState('');
  const [type, setType] = useState<string>('openai_compatible');
  const [baseUrl, setBaseUrl] = useState(endpoints[0] ?? '');
  const [model, setModel] = useState('');
  const [apiKey, setApiKey] = useState('');
  const [apiVersion, setApiVersion] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client
      .createAiProfile(tenant.tenantId, {
        name: name.trim(),
        type,
        baseUrl,
        model: model.trim(),
        apiKey,
        apiVersion: type === 'azure_openai' && apiVersion ? apiVersion : null,
      })
      .then(
        () => {
          setBusy(false);
          setApiKey('');
          onAdded();
        },
        (err: unknown) => {
          setBusy(false);
          setError(codeText(t, err, 'ai.own.failed'));
        },
      );
  };

  return (
    <form className="form" onSubmit={submit}>
      <div className="form-row form-row--three">
        <label className="field">
          <span>{t('ai.own.name')}</span>
          <input value={name} onChange={(e) => setName(e.target.value)} required maxLength={30} pattern="[A-Za-z0-9._\-]+" className="mono" />
        </label>
        <label className="field">
          <span>{t('ai.adapters.type')}</span>
          <select value={type} onChange={(e) => setType(e.target.value)}>
            {aiProfileTypes.map((x) => (
              <option key={x} value={x}>
                {typeText(t, x)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('ai.own.address')}</span>
          <select value={baseUrl} onChange={(e) => setBaseUrl(e.target.value)}>
            {endpoints.map((x) => (
              <option key={x} value={x}>
                {x}
              </option>
            ))}
          </select>
        </label>
      </div>
      <div className="form-row form-row--three">
        <label className="field">
          <span>{t(type === 'azure_openai' ? 'ai.own.deployment' : 'ai.adapters.model')}</span>
          <input value={model} onChange={(e) => setModel(e.target.value)} required maxLength={200} className="mono" />
        </label>
        <label className="field">
          <span>{t('ai.own.apiKey')}</span>
          <input type="password" autoComplete="off" value={apiKey} onChange={(e) => setApiKey(e.target.value)} required maxLength={1000} />
        </label>
        {type === 'azure_openai' && (
          <label className="field">
            <span>{t('ai.own.apiVersion')}</span>
            <input value={apiVersion} onChange={(e) => setApiVersion(e.target.value)} maxLength={40} className="mono" />
          </label>
        )}
      </div>
      <p className="hint">{t('ai.own.keyLead')}</p>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy}>
          {t('ai.own.addSubmit')}
        </button>
      </div>
    </form>
  );
}

/** A new key (rotation) or model; tasks still waiting on the adapter stop. */
function RotateKey({ tenant, client, profile, onChanged }: { tenant: Membership; client: AiClient; profile: AiProfile; onChanged: () => void }) {
  const { t } = useI18n();
  const [apiKey, setApiKey] = useState('');
  const [model, setModel] = useState(profile.model);
  const [error, setError] = useState<string | null>(null);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    client
      .updateAiProfile(tenant.tenantId, profile.id, { model: model.trim(), ...(apiKey ? { apiKey } : {}), revision: profile.revision })
      .then(onChanged, (err: unknown) => setError(codeText(t, err, 'ai.own.failed')));
  };

  return (
    <details className="ai-rotate">
      <summary className="button-quiet">{t('ai.own.change')}</summary>
      <form className="form" onSubmit={submit} aria-label={t('ai.own.changeOf').replace('{name}', profile.kind)}>
        <label className="field">
          <span>{t('ai.adapters.model')}</span>
          <input value={model} onChange={(e) => setModel(e.target.value)} required maxLength={200} className="mono" />
        </label>
        <label className="field">
          <span>{t('ai.own.newKey')}</span>
          <input type="password" autoComplete="off" value={apiKey} onChange={(e) => setApiKey(e.target.value)} maxLength={1000} />
        </label>
        <p className="hint">{t('ai.own.changeLead')}</p>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <button type="submit" className="button-secondary">
          {t('ai.save')}
        </button>
      </form>
    </details>
  );
}

const providerLabel = (t: (k: MessageKey) => string, p: AiProvider) =>
  `${p.kind} · ${p.synthetic ? t('ai.provider.synthetic') : `${p.model ?? typeText(t, p.type)} · ${t(p.location === 'local' ? 'ai.where.local' : 'ai.where.external')} · ${supportText(t, p)}`}`;

const numberOrZero = (text: string) => (text.trim() === '' ? 0 : Math.max(0, Math.floor(Number(text))));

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
  const { t, formatDateTime } = useI18n();
  const [mode, setMode] = useState<AiMode>(status.mode);
  const [provider, setProvider] = useState<string>(status.provider ?? status.providers.find((p) => p.location === 'local')?.kind ?? '');
  const [features, setFeatures] = useState<string[]>(status.enabledFeatures);
  const [featureProviders, setFeatureProviders] = useState<Record<string, string>>(status.featureProviders ?? {});
  const [consents, setConsents] = useState<string[]>(status.features.filter((f) => f.consent).map((f) => f.key));
  const [tasksPerDay, setTasksPerDay] = useState(status.tasksPerDay != null ? String(status.tasksPerDay) : '');
  const [tokensPerMonth, setTokensPerMonth] = useState(status.tokensPerMonth != null ? String(status.tokensPerMonth) : '');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const offered = status.providers.filter((p) => mode === 'external_allowed' || p.location === 'local');
  const toggle = (key: string) => setFeatures((fs) => (fs.includes(key) ? fs.filter((f) => f !== key) : [...fs, key]));
  const toggleConsent = (key: string) => setConsents((cs) => (cs.includes(key) ? cs.filter((c) => c !== key) : [...cs, key]));
  const adapterOf = (f: AiFeature) => status.providers.find((p) => p.kind === (featureProviders[f.key] || provider));

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    onSaving();
    const on = mode !== 'disabled';
    client
      .saveAiSettings(tenant.tenantId, {
        mode,
        provider: on ? provider || null : null,
        features,
        revision: status.revision,
        featureProviders: on ? Object.fromEntries(Object.entries(featureProviders).filter(([, v]) => v)) : {},
        consents: mode === 'external_allowed' ? consents : [],
        tasksPerDay: numberOrZero(tasksPerDay),
        tokensPerMonth: numberOrZero(tokensPerMonth),
      })
      .then(
        (value) => {
          setBusy(false);
          onSaved(value);
        },
        (err: unknown) => {
          setBusy(false);
          setError(codeText(t, err, 'ai.saveFailed'));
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
                disabled={m !== 'disabled' && !status.instanceEnabled}
                onChange={() => setMode(m)}
              />
              {t(`ai.mode.${m}` as MessageKey)}
            </label>
          ))}
        </fieldset>
        <p className="hint">{t(mode === 'external_allowed' ? 'ai.externalLead' : 'ai.localLead')}</p>

        {mode !== 'disabled' && (
          <label className="field">
            <span>{t('ai.provider')}</span>
            {offered.length === 0 ? (
              <span className="hint">{t('ai.noProviders')}</span>
            ) : (
              <select value={provider} onChange={(e) => setProvider(e.target.value)}>
                {offered.map((p) => (
                  <option key={p.kind} value={p.kind}>
                    {providerLabel(t, p)}
                  </option>
                ))}
              </select>
            )}
          </label>
        )}

        <fieldset className="roles ai-features">
          <legend>{t('ai.features')}</legend>
          {status.features.map((f) => {
            const adapter = adapterOf(f);
            const outside = mode === 'external_allowed' && adapter?.location === 'external';
            return (
              <div key={f.key} className="ai-feature">
                <label className="check">
                  <input type="checkbox" checked={features.includes(f.key)} onChange={() => toggle(f.key)} />
                  {t(`ai.feature.${f.key}` as MessageKey)}
                </label>
                <p className="hint">
                  {t(`ai.feature.${f.key}.what` as MessageKey)} {t(f.dataClass === 'organisation' ? 'ai.data.organisation' : 'ai.data.synthetic')}
                </p>
                {mode !== 'disabled' && features.includes(f.key) && offered.length > 1 && (
                  <label className="field field--narrow">
                    <span>{t('ai.featureProvider')}</span>
                    <select
                      value={featureProviders[f.key] ?? ''}
                      onChange={(e) => setFeatureProviders((fp) => ({ ...fp, [f.key]: e.target.value }))}
                      aria-label={t('ai.featureProviderOf').replace('{feature}', t(`ai.feature.${f.key}` as MessageKey))}
                    >
                      <option value="">{t('ai.featureProvider.default')}</option>
                      {offered.map((p) => (
                        <option key={p.kind} value={p.kind}>
                          {providerLabel(t, p)}
                        </option>
                      ))}
                    </select>
                  </label>
                )}
                {outside && f.dataClass === 'organisation' && features.includes(f.key) && (
                  <div className="ai-consent">
                    <p>
                      {t('ai.consent.sends')} <strong>{(f.externalCategories ?? []).map((c) => categoryText(t, c)).join('; ')}</strong>
                    </p>
                    {(f.localOnlyCategories ?? []).length > 0 && (
                      <p>
                        {t('ai.consent.never')} <strong>{(f.localOnlyCategories ?? []).map((c) => categoryText(t, c)).join('; ')}</strong>
                      </p>
                    )}
                    <label className="check">
                      <input type="checkbox" checked={consents.includes(f.key)} onChange={() => toggleConsent(f.key)} />
                      {t('ai.consent.agree').replace('{adapter}', adapter?.kind ?? '')}
                    </label>
                    {f.consent && (
                      <p className="hint">
                        {t('ai.consent.given')} <time dateTime={f.consent.at}>{formatDateTime(new Date(f.consent.at))}</time>
                      </p>
                    )}
                  </div>
                )}
                {f.enabled && f.unavailableReason && f.unavailableReason !== 'feature_disabled' && (
                  <p className="observation__sub">
                    <span className="tag tag--review">{t('ai.unavailable')}</span> {t(`ai.code.${f.unavailableReason}` as MessageKey)}
                  </p>
                )}
              </div>
            );
          })}
        </fieldset>

        {mode !== 'disabled' && (
          <fieldset className="roles">
            <legend>{t('ai.limits')}</legend>
            <div className="form-row form-row--even">
              <label className="field">
                <span>{t('ai.limits.tasksPerDay').replace('{max}', String(status.usage?.tasksPerDay ?? ''))}</span>
                <input type="number" min={0} inputMode="numeric" value={tasksPerDay} onChange={(e) => setTasksPerDay(e.target.value)} />
              </label>
              <label className="field">
                <span>{t('ai.limits.tokensPerMonth')}</span>
                <input type="number" min={0} inputMode="numeric" value={tokensPerMonth} onChange={(e) => setTokensPerMonth(e.target.value)} />
              </label>
            </div>
            <p className="hint">{t('ai.limits.lead')}</p>
          </fieldset>
        )}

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
      setError(codeText(t, err, 'ai.testFailed'));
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
    'budget_exhausted',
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
