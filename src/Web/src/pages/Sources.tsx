// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { AddForm } from '../components/AddForm';
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as sourcesApi from '../api/sources';
import {
  evidenceKinds,
  healthClass,
  sourceTypes,
  type EvidenceKind,
  type EvidencePolicy,
  type Source,
  type SourceHealthState,
  type SourceType,
} from '../api/sources';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type SourcesClient = Pick<typeof sourcesApi, 'listSources' | 'createSource' | 'getEvidencePolicy' | 'reviseEvidencePolicy' | 'getIntegrationStatus'>;

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

export const sourceStatusClass: Record<Source['status'], string> = {
  pending: 'status status-review',
  active: 'status status-ok',
  suspended: 'status status-unknown',
  revoked: 'status status-unknown',
};

/** Evidence sources (FR-040). Administrators manage them, Security Managers read. */
export function Sources({ tenant, client = sourcesApi }: { tenant: Membership; client?: SourcesClient }) {
  const { t, formatDateTime } = useI18n();
  const isAdmin = hasAnyRole(tenant, 'administrator');
  const [list, setList] = useState<Load<Source[]>>({ kind: 'loading' });
  // The health of each source; the list stands on its own if the status cannot be read.
  const [health, setHealth] = useState<Map<string, SourceHealthState>>(new Map());

  useEffect(() => {
    const controller = new AbortController();
    client.listSources(tenant.tenantId, controller.signal).then(
      (value) => setList({ kind: 'ready', value }),
      () => !controller.signal.aborted && setList({ kind: 'failed' }),
    );
    client.getIntegrationStatus(tenant.tenantId, controller.signal).then(
      (status) => setHealth(new Map(status.sources.map((h) => [h.sourceId, h.state]))),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  return (
    <>
      <header className="page-header">
        <h1>{t('sources.title')}</h1>
        <p className="lead">{t('sources.lead')}</p>
      </header>

      <section className="panel" aria-labelledby="sources-title" aria-busy={list.kind === 'loading'}>
        <h2 id="sources-title">
          {t('sources.list')}
          {list.kind === 'ready' && <span className="count">{list.value.length}</span>}
        </h2>
        {list.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {list.kind === 'ready' && list.value.length === 0 && <p className="hint">{t('sources.none')}</p>}
        {list.kind === 'ready' && list.value.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('sources.name')}</th>
                  <th scope="col">{t('sources.status')}</th>
                  <th scope="col">{t('sources.kinds')}</th>
                  <th scope="col">{t('sources.scope')}</th>
                  <th scope="col">{t('sources.lastSeen')}</th>
                </tr>
              </thead>
              <tbody>
                {list.value.map((s) => (
                  <tr key={s.id} className={s.status === 'revoked' ? 'row--muted' : undefined}>
                    <td data-label={t('sources.name')}>
                      <Link href={`/integrations/sources/${s.id}`}>{s.name}</Link>
                      <span className="hint block">{t(`sources.type.${s.type}` as MessageKey)}</span>
                    </td>
                    <td data-label={t('sources.status')}>
                      <span className={sourceStatusClass[s.status]}>{t(`sources.state.${s.status}` as MessageKey)}</span>
                      <HealthBadge state={health.get(s.id)} status={s.status} />
                    </td>
                    <td data-label={t('sources.kinds')}>
                      {s.allowedKinds.length === 0 ? <span className="hint">{t('sources.noKinds')}</span> : <Kinds kinds={s.allowedKinds} />}
                    </td>
                    <td data-label={t('sources.scope')}>
                      {s.scopeEntries === 0 ? (
                        <span className="hint">{t('sources.noScope')}</span>
                      ) : (
                        t('sources.scopeCount').replace('{n}', String(s.scopeEntries))
                      )}
                      {s.nodeIdentities > 0 && <span className="hint block">{t('sources.identityCount').replace('{n}', String(s.nodeIdentities))}</span>}
                    </td>
                    <td data-label={t('sources.lastSeen')}>
                      {s.lastSeenAt ? (
                        <time dateTime={s.lastSeenAt}>{formatDateTime(new Date(s.lastSeenAt))}</time>
                      ) : (
                        <span className="hint">{t('sources.never')}</span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {isAdmin && <CreateSource tenant={tenant} client={client} />}
    </>
  );
}

/** The health state, shown only where it says more than the status (an active source's real condition). */
function HealthBadge({ state, status }: { state: SourceHealthState | undefined; status: Source['status'] }) {
  const { t } = useI18n();
  if (!state || status !== 'active') return null;
  return (
    <span className="block">
      <span className={healthClass[state]}>{t(`health.state.${state}` as MessageKey)}</span>
    </span>
  );
}

export function Kinds({ kinds }: { kinds: EvidenceKind[] }) {
  const { t } = useI18n();
  return (
    <span className="kind-list">
      {kinds.map((k) => (
        <span key={k} className="tag tag--flush">
          {t(`kind.${k}` as MessageKey)}
        </span>
      ))}
    </span>
  );
}

export function KindPicker({ value, onChange }: { value: EvidenceKind[]; onChange: (next: EvidenceKind[]) => void }) {
  const { t } = useI18n();
  return (
    <fieldset className="roles">
      <legend>{t('sources.kinds')}</legend>
      {evidenceKinds.map((k) => (
        <label key={k} className="check">
          <input
            type="checkbox"
            checked={value.includes(k)}
            onChange={() => onChange(value.includes(k) ? value.filter((x) => x !== k) : evidenceKinds.filter((x) => x === k || value.includes(x)))}
          />
          {t(`kind.${k}` as MessageKey)}
        </label>
      ))}
    </fieldset>
  );
}

function CreateSource({ tenant, client }: { tenant: Membership; client: SourcesClient }) {
  const { t } = useI18n();
  const [name, setName] = useState('');
  const [type, setType] = useState<SourceType>('collector');
  const [kinds, setKinds] = useState<EvidenceKind[]>(['runtime', 'change']);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const created = await client.createSource(tenant.tenantId, { name: name.trim(), type, allowedKinds: kinds });
      navigate(`/integrations/sources/${created.source.id}`);
    } catch (err) {
      setError(err instanceof ApiError && err.status === 409 ? (err.detail ?? t('products.actionFailed')) : t('products.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="panel" aria-labelledby="new-source-title">
      <div>
        <h2 id="new-source-title">{t('sources.new')}</h2>
        <p className="hint">{t('sources.newLead')}</p>
      </div>
      <AddForm label={t('sources.create')}>
        <form className="form" onSubmit={(e) => void submit(e)}>
          <div className="form-row">
            <label className="field">
              <span>{t('sources.name')}</span>
              <input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} required />
            </label>
            <label className="field">
              <span>{t('sources.typeLabel')}</span>
              <select value={type} onChange={(e) => setType(e.target.value as SourceType)}>
                {sourceTypes.map((s) => (
                  <option key={s} value={s}>
                    {t(`sources.type.${s}` as MessageKey)}
                  </option>
                ))}
              </select>
            </label>
          </div>
          <KindPicker value={kinds} onChange={setKinds} />
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
          <div>
            <button type="submit" className="button-primary" disabled={busy || !name.trim()}>
              {t('sources.create')}
            </button>
          </div>
        </form>
      </AddForm>
    </section>
  );
}

/** How long a measurement stays valid and which methods count. Administrators change it, security managers read. */
export function EvidencePolicyPage({ tenant, client = sourcesApi }: { tenant: Membership; client?: SourcesClient }) {
  const { t, formatDateTime } = useI18n();
  const canEdit = hasAnyRole(tenant, 'administrator');
  const [policy, setPolicy] = useState<Load<EvidencePolicy>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [form, setForm] = useState<{ hours: string; tolerance: string; window: string; methods: string; note: string; signedOffline: boolean } | null>(null);
  const [message, setMessage] = useState<{ error: boolean; text: string; fields?: [string, string[]][] } | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.getEvidencePolicy(tenant.tenantId, controller.signal).then(
      (v) => {
        setPolicy({ kind: 'ready', value: v.current });
        setForm({
          hours: String(v.current.runtimeValidityHours),
          tolerance: String(v.current.futureToleranceSeconds),
          window: String(v.current.conflictWindowMinutes),
          methods: v.current.runtimeMethods.join('\n'),
          note: '',
          signedOffline: v.current.signedOfflineReports,
        });
      },
      () => !controller.signal.aborted && setPolicy({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  const save = async (e: FormEvent) => {
    e.preventDefault();
    if (policy.kind !== 'ready' || !form) return;
    setMessage(null);
    try {
      await client.reviseEvidencePolicy(tenant.tenantId, policy.value.revision, {
        runtimeValidityHours: Number(form.hours),
        futureToleranceSeconds: Number(form.tolerance),
        conflictWindowMinutes: Number(form.window),
        runtimeMethods: form.methods
          .split('\n')
          .map((m) => m.trim())
          .filter(Boolean),
        note: form.note.trim() || null,
        signedOfflineReports: form.signedOffline,
      });
      setMessage({ error: false, text: t('policy.saved') });
      setVersion((v) => v + 1);
    } catch (err) {
      if (err instanceof ApiError && err.status === 412) {
        setMessage({ error: true, text: t('policy.stale') });
        setVersion((v) => v + 1);
      } else {
        setMessage({ error: true, text: t('products.actionFailed'), fields: err instanceof ApiError ? Object.entries(err.errors ?? {}) : [] });
      }
    }
  };

  const p = policy.kind === 'ready' ? policy.value : null;
  return (
    <>
      <header className="page-header">
        <h1 id="policy-title">{t('policy.title')}</h1>
        <p className="lead">{t('policy.lead')}</p>
      </header>
      <section className="panel" aria-labelledby="policy-title">
        {policy.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {p && (
          <p className="hint">
            {p.isDefault
              ? t('policy.default')
              : t('policy.revision')
                  .replace('{n}', String(p.revision))
                  .replace('{time}', p.createdAt ? formatDateTime(new Date(p.createdAt)) : '')}
          </p>
        )}
        {p && !canEdit && (
          <dl className="facts">
            <div>
              <dt>{t('policy.validity')}</dt>
              <dd>{t('policy.hours').replace('{n}', String(p.runtimeValidityHours))}</dd>
            </div>
            <div>
              <dt>{t('policy.tolerance')}</dt>
              <dd>{t('policy.seconds').replace('{n}', String(p.futureToleranceSeconds))}</dd>
            </div>
            <div>
              <dt>{t('policy.window')}</dt>
              <dd>{t('policy.minutes').replace('{n}', String(p.conflictWindowMinutes))}</dd>
            </div>
            <div className="facts__wide">
              <dt>{t('policy.methods')}</dt>
              <dd className="mono">{p.runtimeMethods.join(', ')}</dd>
            </div>
            <div className="facts__wide">
              <dt>{t('policy.signedOffline')}</dt>
              <dd>{t(p.signedOfflineReports ? 'policy.signedOffline.on' : 'policy.signedOffline.off')}</dd>
            </div>
          </dl>
        )}
        {p && canEdit && form && (
          <form className="form" onSubmit={(e) => void save(e)}>
            <div className="form-row form-row--three">
              <label className="field">
                <span>{t('policy.validity')}</span>
                <input type="number" min={1} max={720} value={form.hours} onChange={(e) => setForm({ ...form, hours: e.target.value })} />
              </label>
              <label className="field">
                <span>{t('policy.tolerance')}</span>
                <input type="number" min={0} max={3600} value={form.tolerance} onChange={(e) => setForm({ ...form, tolerance: e.target.value })} />
              </label>
              <label className="field">
                <span>{t('policy.window')}</span>
                <input type="number" min={1} max={1440} value={form.window} onChange={(e) => setForm({ ...form, window: e.target.value })} />
              </label>
            </div>
            <label className="field">
              <span>{t('policy.methods')}</span>
              <textarea rows={2} value={form.methods} onChange={(e) => setForm({ ...form, methods: e.target.value })} />
            </label>
            <label className="check">
              <input type="checkbox" checked={form.signedOffline} onChange={(e) => setForm({ ...form, signedOffline: e.target.checked })} />
              {t('policy.signedOffline')}
            </label>
            <p className="hint">{t('policy.signedOfflineHint')}</p>
            <label className="field">
              <span>{t('policy.note')}</span>
              <input value={form.note} maxLength={1000} onChange={(e) => setForm({ ...form, note: e.target.value })} />
            </label>
            {message && (
              <div className={message.error ? 'notice' : 'hint'} role={message.error ? 'alert' : 'status'}>
                <p>{message.text}</p>
                {message.fields && message.fields.length > 0 && (
                  <ul className="field-errors">
                    {message.fields.map(([f, m]) => (
                      <li key={f}>
                        <span className="mono">{f}</span>: {m.join(' ')}
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            )}
            <div>
              <button type="submit" className="button-secondary">
                {t('policy.save').replace('{n}', String(p.revision + 1))}
              </button>
            </div>
          </form>
        )}
      </section>
    </>
  );
}
