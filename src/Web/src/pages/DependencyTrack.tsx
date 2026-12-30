// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { everyPage, largestPage } from '../api/everyPage';
import { Fragment, useCallback, useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as dtApi from '../api/dependencyTrack';
import type { DtMapping, DtProject, DtStatus, DtSync } from '../api/dependencyTrack';
import type { Membership } from '../api/identity';
import * as productsApi from '../api/products';
import type { Product, Release } from '../api/products';
import * as sourcesApi from '../api/sources';
import type { SyncHealth } from '../api/sources';
import { AddForm } from '../components/AddForm';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type DependencyTrackClient = typeof dtApi & Pick<typeof productsApi, 'listProducts' | 'listReleases'> & Pick<typeof sourcesApi, 'getIntegrationStatus'>;

const defaultClient: DependencyTrackClient = {
  ...dtApi,
  listProducts: productsApi.listProducts,
  listReleases: productsApi.listReleases,
  getIntegrationStatus: sourcesApi.getIntegrationStatus,
};

type Load<T> = { kind: 'loading' } | { kind: 'failed'; code?: string } | { kind: 'ready'; value: T };

const knownCodes = [
  'timeout',
  'unreachable',
  'redirected',
  'unauthorized',
  'forbidden',
  'not_found',
  'server_error',
  'unexpected_response',
  'too_large',
  'not_analysed',
  'disabled',
  'key_unreadable',
  'rejected',
  'conflict',
];

const mappingClass: Record<DtMapping['status'], string> = {
  proposed: 'status status-review',
  approved: 'status status-ok',
  retired: 'status status-unknown',
};

/** The cause of a failure in words; an unknown code is shown as it came. */
function useCause() {
  const { t } = useI18n();
  return (code: string | null | undefined) => (code && knownCodes.includes(code) ? t(`dtrack.error.${code}` as MessageKey) : (code ?? ''));
}

function failure(err: unknown, fallback: string, cause: (code: string | undefined) => string) {
  if (err instanceof ApiError) {
    if (err.code) return cause(err.code);
    const field = Object.values(err.errors ?? {})[0]?.[0];
    if (field) return field;
    if (err.status === 409 && err.detail) return err.detail;
  }
  return fallback;
}

/**
 * Dependency-Track (FR-071): the connection, the projects of the server, and which release each one feeds.
 * Nothing is imported before a Security Manager or administrator approves a mapping; every run is listed.
 */
export function DependencyTrackPanel({ tenant, client = defaultClient }: { tenant: Membership; client?: DependencyTrackClient }) {
  const { t, formatDateTime } = useI18n();
  const cause = useCause();
  const isAdmin = hasAnyRole(tenant, 'administrator');
  const [status, setStatus] = useState<Load<DtStatus>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [editing, setEditing] = useState(false);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    client.getDependencyTrack(tenant.tenantId, controller.signal).then(
      (value) => setStatus({ kind: 'ready', value }),
      () => !controller.signal.aborted && setStatus({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  const connection = status.kind === 'ready' ? status.value.connection : null;
  const toggle = async () => {
    if (!connection) return;
    await client.updateDependencyTrack(tenant.tenantId, { enabled: !connection.enabled }).then(reload, reload);
  };

  const connectForm = (allowed: string[]) => (
    <ConnectForm
      tenant={tenant}
      client={client}
      allowed={allowed}
      current={connection?.baseUrl ?? null}
      onDone={() => {
        setEditing(false);
        reload();
      }}
      onCancel={connection ? () => setEditing(false) : undefined}
    />
  );

  return (
    <>
      <section className="panel" aria-labelledby="dtrack-title" aria-busy={status.kind === 'loading'}>
        <div>
          <h2 id="dtrack-title">{t('dtrack.title')}</h2>
          <p className="hint">{t('dtrack.lead')}</p>
        </div>
        {status.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {status.kind === 'ready' && !connection && !isAdmin && <p className="hint">{t('dtrack.notConnected')}</p>}
        {connection && (
          <dl className="facts">
            <div>
              <dt>{t('dtrack.server')}</dt>
              <dd className="mono">{connection.baseUrl}</dd>
            </div>
            <div>
              <dt>{t('dtrack.version')}</dt>
              <dd>{connection.serverVersion ?? '—'}</dd>
            </div>
            <div>
              <dt>{t('dtrack.key')}</dt>
              <dd className="mono">{t('dtrack.keyHint').replace('{hint}', connection.apiKeyHint)}</dd>
            </div>
            <div>
              <dt>{t('dtrack.state')}</dt>
              <dd>
                <span className={connection.enabled ? 'status status-ok' : 'status status-unknown'}>
                  {t(connection.enabled ? 'dtrack.enabled' : 'dtrack.disabled')}
                </span>
                <span className="hint block">{t('dtrack.every').replace('{n}', String(connection.syncIntervalMinutes))}</span>
              </dd>
            </div>
          </dl>
        )}
        {connection && isAdmin && !editing && (
          <div className="actions-row">
            <button type="button" className="button-secondary" onClick={() => void toggle()}>
              {t(connection.enabled ? 'dtrack.disable' : 'dtrack.enable')}
            </button>
            <button type="button" className="button-quiet" onClick={() => setEditing(true)}>
              {t('dtrack.replaceKey')}
            </button>
          </div>
        )}
        {status.kind === 'ready' &&
          isAdmin &&
          !connection &&
          (status.value.allowedBaseUrls.length > 0 ? (
            <AddForm label={t('connect.open').replace('{name}', 'Dependency-Track')}>{connectForm(status.value.allowedBaseUrls)}</AddForm>
          ) : (
            connectForm([])
          ))}
        {status.kind === 'ready' && isAdmin && connection && editing && connectForm(status.value.allowedBaseUrls)}
        {connection && !connection.enabled && <p className="hint">{t('dtrack.pausedHint')}</p>}
        {connection?.lastCheckedAt && (
          <p className="hint">
            {t('dtrack.checked').replace('{time}', formatDateTime(new Date(connection.lastCheckedAt)))}
            {connection.lastCheckError && ` ${cause(connection.lastCheckError)}`}
          </p>
        )}
      </section>
      {connection && <Mappings tenant={tenant} client={client} />}
    </>
  );
}

function ConnectForm({
  tenant,
  client,
  allowed,
  current,
  onDone,
  onCancel,
}: {
  tenant: Membership;
  client: DependencyTrackClient;
  allowed: string[];
  current: string | null;
  onDone: () => void;
  onCancel?: () => void;
}) {
  const { t } = useI18n();
  const cause = useCause();
  const [baseUrl, setBaseUrl] = useState(current && allowed.includes(current) ? current : (allowed[0] ?? ''));
  const [apiKey, setApiKey] = useState('');
  const [interval, setInterval] = useState('60');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  if (allowed.length === 0) return <p className="notice">{t('dtrack.noAllowed')}</p>;

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await client.connectDependencyTrack(tenant.tenantId, { baseUrl, apiKey: apiKey.trim(), syncIntervalMinutes: Number(interval) });
      setApiKey('');
      onDone();
    } catch (err) {
      setError(failure(err, t('products.actionFailed'), cause));
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className="form" onSubmit={(e) => void submit(e)} aria-label={t('dtrack.connect')}>
      <div className="form-row form-row--three">
        <label className="field">
          <span>{t('dtrack.server')}</span>
          <select value={baseUrl} onChange={(e) => setBaseUrl(e.target.value)}>
            {allowed.map((u) => (
              <option key={u} value={u}>
                {u}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('dtrack.apiKey')}</span>
          <input type="password" autoComplete="off" value={apiKey} onChange={(e) => setApiKey(e.target.value)} minLength={8} maxLength={500} required />
        </label>
        <label className="field">
          <span>{t('dtrack.interval')}</span>
          <input type="number" min={15} max={10080} value={interval} onChange={(e) => setInterval(e.target.value)} />
        </label>
      </div>
      <p className="hint">{t('dtrack.keyLead')}</p>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy || apiKey.trim().length < 8}>
          {t('dtrack.connect')}
        </button>
        {onCancel && (
          <button type="button" className="button-quiet" onClick={onCancel}>
            {t('dtrack.cancel')}
          </button>
        )}
      </div>
    </form>
  );
}

function Mappings({ tenant, client }: { tenant: Membership; client: DependencyTrackClient }) {
  const { t, formatDateTime } = useI18n();
  const cause = useCause();
  const canDecide = hasAnyRole(tenant, 'administrator', 'security-manager');
  const [mappings, setMappings] = useState<Load<DtMapping[]>>({ kind: 'loading' });
  // Retry state and next attempt per mapping (docs/40); readers without access to the status simply do not see it.
  const [health, setHealth] = useState<Map<string, SyncHealth>>(new Map());
  const [projects, setProjects] = useState<Load<{ items: DtProject[]; total: number }>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [message, setMessage] = useState<{ error: boolean; text: string } | null>(null);
  const [open, setOpen] = useState<string | null>(null);
  const [retiring, setRetiring] = useState<{ id: string; reason: string } | null>(null);
  const reload = () => setVersion((v) => v + 1);

  useEffect(() => {
    const controller = new AbortController();
    client.listDtMappings(tenant.tenantId, controller.signal).then(
      (value) => setMappings({ kind: 'ready', value }),
      () => !controller.signal.aborted && setMappings({ kind: 'failed' }),
    );
    client.getIntegrationStatus(tenant.tenantId, controller.signal).then(
      (status) => setHealth(new Map((status.dependencyTrack?.mappings ?? []).map((h) => [h.mappingId, h]))),
      () => undefined,
    );
    client.listDtProjects(tenant.tenantId, 1, controller.signal).then(
      (value) => setProjects({ kind: 'ready', value }),
      (err: unknown) => !controller.signal.aborted && setProjects({ kind: 'failed', code: err instanceof ApiError ? err.code : undefined }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, version]);

  const act = async (work: () => Promise<unknown>, done: MessageKey) => {
    setMessage(null);
    try {
      await work();
      setMessage({ error: false, text: t(done) });
    } catch (err) {
      setMessage({ error: true, text: failure(err, t('products.actionFailed'), cause) });
    }
    reload();
  };

  const active = mappings.kind === 'ready' ? mappings.value.filter((m) => m.status !== 'retired') : [];
  const retired = mappings.kind === 'ready' ? mappings.value.filter((m) => m.status === 'retired') : [];

  return (
    <>
      <section className="panel" aria-labelledby="dtrack-mappings-title" aria-busy={mappings.kind === 'loading'}>
        <div>
          <h2 id="dtrack-mappings-title">
            {t('dtrack.mappings')}
            {mappings.kind === 'ready' && <span className="count">{active.length}</span>}
          </h2>
          <p className="hint">{t('dtrack.mappingsLead')}</p>
        </div>
        {mappings.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {message && (
          <p className={message.error ? 'notice' : 'hint'} role={message.error ? 'alert' : 'status'}>
            {message.text}
          </p>
        )}
        {mappings.kind === 'ready' && active.length === 0 && <p className="hint">{t('dtrack.noMappings')}</p>}
        {active.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('dtrack.project')}</th>
                  <th scope="col">{t('dtrack.release')}</th>
                  <th scope="col">{t('dtrack.mappingState')}</th>
                  <th scope="col">{t('dtrack.lastSync')}</th>
                  <th scope="col">
                    <span className="visually-hidden">{t('dtrack.actions')}</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {active.map((m) => (
                  <Fragment key={m.id}>
                    <tr>
                      <td data-label={t('dtrack.project')}>
                        {m.projectName}
                        {m.projectVersion && <span className="hint block mono dtrack-id">{m.projectVersion}</span>}
                      </td>
                      <td data-label={t('dtrack.release')}>
                        <Link href={`/releases/${m.releaseId}`} className="dtrack-id">
                          {m.releaseExternalId}
                        </Link>
                        <span className="hint block">
                          {m.productName} · {m.releaseVersionLabel}
                        </span>
                      </td>
                      <td data-label={t('dtrack.mappingState')}>
                        <span className={mappingClass[m.status]}>{t(`dtrack.mapping.${m.status}` as MessageKey)}</span>
                      </td>
                      <td data-label={t('dtrack.lastSync')}>
                        <LastSync mapping={m} health={health.get(m.id)} />
                      </td>
                      <td className="cell-actions">
                        {m.status === 'proposed' && canDecide && (
                          <button
                            type="button"
                            className="button-primary"
                            onClick={() => void act(() => client.approveDtMapping(tenant.tenantId, m.id), 'dtrack.approved')}
                          >
                            {t('dtrack.approve')}
                          </button>
                        )}
                        {m.status === 'proposed' && !canDecide && <span className="hint">{t('dtrack.awaitsApproval')}</span>}
                        {m.status === 'approved' && (
                          <button
                            type="button"
                            className="button-secondary"
                            onClick={() => void act(() => client.syncDtMapping(tenant.tenantId, m.id), 'dtrack.queued')}
                          >
                            {t('dtrack.syncNow')}
                          </button>
                        )}
                        {m.lastSync && (
                          <button type="button" className="button-quiet" aria-expanded={open === m.id} onClick={() => setOpen(open === m.id ? null : m.id)}>
                            {t('dtrack.history')}
                          </button>
                        )}
                        {canDecide && (
                          <button type="button" className="button-quiet" onClick={() => setRetiring({ id: m.id, reason: '' })}>
                            {t('dtrack.retire')}
                          </button>
                        )}
                      </td>
                    </tr>
                    {retiring?.id === m.id && (
                      <tr>
                        <td colSpan={5}>
                          <form
                            className="form"
                            onSubmit={(e) => {
                              e.preventDefault();
                              const reason = retiring.reason.trim();
                              setRetiring(null);
                              void act(() => client.retireDtMapping(tenant.tenantId, m.id, reason), 'dtrack.retired');
                            }}
                          >
                            <label className="field">
                              <span>{t('dtrack.retireReason')}</span>
                              <input value={retiring.reason} maxLength={500} required onChange={(e) => setRetiring({ id: m.id, reason: e.target.value })} />
                            </label>
                            <p className="hint">{t('dtrack.retireLead')}</p>
                            <div className="actions-row">
                              <button type="submit" className="button-danger" disabled={!retiring.reason.trim()}>
                                {t('dtrack.retireConfirm')}
                              </button>
                              <button type="button" className="button-quiet" onClick={() => setRetiring(null)}>
                                {t('dtrack.cancel')}
                              </button>
                            </div>
                          </form>
                        </td>
                      </tr>
                    )}
                    {open === m.id && (
                      <tr>
                        <td colSpan={5}>
                          <SyncHistory tenant={tenant} client={client} mappingId={m.id} version={version} />
                        </td>
                      </tr>
                    )}
                  </Fragment>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {retired.length > 0 && (
          <details className="retired-list">
            <summary>{t('dtrack.retiredList').replace('{n}', String(retired.length))}</summary>
            <ul className="change-list">
              {retired.map((m) => (
                <li key={m.id}>
                  {m.projectName} {m.projectVersion} → {m.releaseExternalId}
                  <span className="hint block">
                    {m.retiredAt && formatDateTime(new Date(m.retiredAt))} · {m.retireReason}
                  </span>
                </li>
              ))}
            </ul>
          </details>
        )}
      </section>

      <section className="panel" aria-labelledby="dtrack-projects-title" aria-busy={projects.kind === 'loading'}>
        <div>
          <h2 id="dtrack-projects-title">
            {t('dtrack.projects')}
            {projects.kind === 'ready' && <span className="count">{projects.value.total}</span>}
          </h2>
          <p className="hint">{t('dtrack.projectsLead')}</p>
        </div>
        {projects.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('dtrack.projectsFailed')} {cause(projects.code)}
          </p>
        )}
        {projects.kind === 'ready' && projects.value.items.length === 0 && <p className="hint">{t('dtrack.noProjects')}</p>}
        {projects.kind === 'ready' && projects.value.items.length > 0 && (
          <>
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('dtrack.project')}</th>
                    <th scope="col">{t('dtrack.analysed')}</th>
                    <th scope="col">{t('dtrack.mappingState')}</th>
                  </tr>
                </thead>
                <tbody>
                  {projects.value.items.map((p) => (
                    <tr key={p.uuid}>
                      <td data-label={t('dtrack.project')}>
                        {p.name}
                        {p.version && <span className="hint block mono">{p.version}</span>}
                      </td>
                      <td data-label={t('dtrack.analysed')}>
                        {p.lastVulnerabilityAnalysis ? (
                          <time dateTime={p.lastVulnerabilityAnalysis}>{formatDateTime(new Date(p.lastVulnerabilityAnalysis))}</time>
                        ) : (
                          <span className="hint">{t('dtrack.notAnalysed')}</span>
                        )}
                      </td>
                      <td data-label={t('dtrack.mappingState')}>
                        {p.mappingStatus ? (
                          <span className={mappingClass[p.mappingStatus]}>{t(`dtrack.mapping.${p.mappingStatus}` as MessageKey)}</span>
                        ) : (
                          <span className="hint">{t('dtrack.unmapped')}</span>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <ProposeForm
              tenant={tenant}
              client={client}
              projects={projects.value.items.filter((p) => !p.mappingId)}
              onDone={(text, error) => {
                setMessage({ error, text });
                reload();
              }}
            />
          </>
        )}
      </section>
    </>
  );
}

function LastSync({ mapping, health }: { mapping: DtMapping; health?: SyncHealth }) {
  const { t, formatDateTime } = useI18n();
  const cause = useCause();
  const s = mapping.lastSync;
  if (!s) return <span className="hint">{t(mapping.status === 'approved' ? 'dtrack.pending' : 'dtrack.never')}</span>;
  const next = health?.nextAttemptAt ? formatDateTime(new Date(health.nextAttemptAt)) : null;
  return (
    <>
      {health && (health.state === 'retrying' || health.state === 'needs_action') && (
        <span className="status status-review sync-state">{t(`dtrack.sync.${health.state}` as MessageKey)}</span>
      )}
      <span className={s.outcome === 'failed' ? 'status status-review' : 'status status-ok'}>{t(`dtrack.outcome.${s.outcome}` as MessageKey)}</span>
      <span className="hint block">
        <time dateTime={s.finishedAt}>{formatDateTime(new Date(s.finishedAt))}</time>
        {s.outcome !== 'failed' && ` · ${t('dtrack.findingsCount').replace('{n}', String(s.findings))}`}
      </span>
      {s.outcome === 'failed' && <span className="block">{cause(s.error)}</span>}
      {s.outcome === 'failed' && mapping.lastSuccessAt && (
        <span className="hint block">{t('dtrack.keptSince').replace('{time}', formatDateTime(new Date(mapping.lastSuccessAt)))}</span>
      )}
      {health && next && health.state !== 'disabled' && (
        <span className="hint block">
          {t(health.state === 'retrying' ? 'dtrack.sync.retryAt' : health.state === 'needs_action' ? 'dtrack.sync.regularAt' : 'dtrack.sync.nextAt')
            .replace('{time}', next)
            .replace('{n}', String(health.consecutiveFailures))}
        </span>
      )}
    </>
  );
}

function SyncHistory({ tenant, client, mappingId, version }: { tenant: Membership; client: DependencyTrackClient; mappingId: string; version: number }) {
  const { t, formatDateTime } = useI18n();
  const cause = useCause();
  const [syncs, setSyncs] = useState<Load<DtSync[]>>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.listDtSyncs(tenant.tenantId, mappingId, controller.signal).then(
      (value) => setSyncs({ kind: 'ready', value }),
      () => !controller.signal.aborted && setSyncs({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, mappingId, version]);

  if (syncs.kind === 'failed') return <p className="notice">{t('product.failed')}</p>;
  if (syncs.kind === 'loading') return null;
  return (
    <ol className="change-list" aria-label={t('dtrack.history')}>
      {syncs.value.map((s) => (
        <li key={s.id}>
          <time dateTime={s.startedAt}>{formatDateTime(new Date(s.startedAt))}</time> · {t(`dtrack.outcome.${s.outcome}` as MessageKey)}
          {s.outcome === 'failed' ? (
            <span className="block">{cause(s.error)}</span>
          ) : (
            <span className="hint block">
              {t('dtrack.syncFacts')
                .replace('{findings}', String(s.findings))
                .replace('{suppressed}', String(s.suppressed))
                .replace('{skipped}', String(s.skipped))}
              {s.analysedAt && ` · ${t('dtrack.analysedAt').replace('{time}', formatDateTime(new Date(s.analysedAt)))}`}
            </span>
          )}
        </li>
      ))}
    </ol>
  );
}

function ProposeForm({
  tenant,
  client,
  projects,
  onDone,
}: {
  tenant: Membership;
  client: DependencyTrackClient;
  projects: DtProject[];
  onDone: (text: string, error: boolean) => void;
}) {
  const { t } = useI18n();
  const cause = useCause();
  const [project, setProject] = useState('');
  const [products, setProducts] = useState<Product[]>([]);
  const [product, setProduct] = useState('');
  const [loaded, setLoaded] = useState<{ product: string; items: Release[] }>({ product: '', items: [] });
  const [release, setRelease] = useState('');
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    everyPage((c) => client.listProducts(tenant.tenantId, false, c, controller.signal, undefined, largestPage)).then(setProducts, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  useEffect(() => {
    if (!product) return;
    const controller = new AbortController();
    everyPage((c) => client.listReleases(tenant.tenantId, product, c, controller.signal)).then(
      (items) => setLoaded({ product, items }),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, product]);

  const releases = loaded.product === product ? loaded.items : [];
  if (projects.length === 0) return null;

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    try {
      await client.proposeDtMapping(tenant.tenantId, project, release);
      setProject('');
      setRelease('');
      onDone(t('dtrack.proposed'), false);
    } catch (err) {
      onDone(failure(err, t('products.actionFailed'), cause), true);
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className="form" onSubmit={(e) => void submit(e)} aria-labelledby="dtrack-propose-title">
      <div>
        <h3 id="dtrack-propose-title">{t('dtrack.propose')}</h3>
        <p className="hint">{t('dtrack.proposeLead')}</p>
      </div>
      <div className="form-row form-row--three">
        <label className="field">
          <span>{t('dtrack.project')}</span>
          <select value={project} onChange={(e) => setProject(e.target.value)} required>
            <option value="">{t('dtrack.choose')}</option>
            {projects.map((p) => (
              <option key={p.uuid} value={p.uuid}>
                {p.version ? `${p.name} ${p.version}` : p.name}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('dtrack.product')}</span>
          <select
            value={product}
            onChange={(e) => {
              setProduct(e.target.value);
              setRelease('');
            }}
            required
          >
            <option value="">{t('dtrack.choose')}</option>
            {products.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('dtrack.release')}</span>
          <select value={release} onChange={(e) => setRelease(e.target.value)} required disabled={!product}>
            <option value="">{t('dtrack.choose')}</option>
            {releases.map((r) => (
              <option key={r.id} value={r.id}>
                {r.releaseExternalId} · {r.versionLabel}
              </option>
            ))}
          </select>
        </label>
      </div>
      <div>
        <button type="submit" className="button-secondary" disabled={busy || !project || !release}>
          {t('dtrack.proposeSubmit')}
        </button>
      </div>
    </form>
  );
}
