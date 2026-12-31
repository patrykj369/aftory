// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { everyPage, largestPage } from '../api/everyPage';
import { ShortListSearch } from '../components/ListTools';
import { holds } from '../components/listOrder';
import { Pick as PickOne } from '../components/PickField';
import { useShown } from '../components/ShowMore';
import { useCallback, useEffect, useState, type FormEvent, type ReactNode } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as installedBaseApi from '../api/installedBase';
import * as offlineApi from '../api/offlineReports';
import type { OfflineKey } from '../api/offlineReports';
import type { Installation, InstalledNode } from '../api/installedBase';
import * as sourcesApi from '../api/sources';
import {
  healthClass,
  sourceTypes,
  type EvidenceKind,
  type Observation,
  type ObservationValidation,
  type SourceDetail as Detail,
  type SourceHealth,
  type SourceType,
} from '../api/sources';
import { AddForm } from '../components/AddForm';
import { explained, flaggedBy, qualityClass } from '../components/observation';
import { Tabs } from '../components/Tabs';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { ConfirmButton } from '../components/ConfirmButton';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, useSearchParam } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { KindPicker, Kinds, sourceStatusClass } from './Sources';

export type SourceDetailClient = Pick<
  typeof sourcesApi,
  | 'getSource'
  | 'updateSource'
  | 'setSourceScope'
  | 'activateSource'
  | 'suspendSource'
  | 'revokeSource'
  | 'issueCredential'
  | 'revokeCredential'
  | 'addNodeIdentity'
  | 'removeNodeIdentity'
  | 'listObservations'
  | 'getSourceHealth'
  | 'recheckObservation'
>;
export type OfflineKeysClient = Pick<typeof offlineApi, 'listOfflineKeys' | 'registerOfflineKey' | 'retireOfflineKey' | 'revokeOfflineKey'>;
export type InstallationsClient = Pick<typeof installedBaseApi, 'listInstallations' | 'listNodes'>;

const tabs = ['status', 'data', 'scope', 'setup', 'settings'] as const;
type Tab = (typeof tabs)[number];

type State = { kind: 'loading' } | { kind: 'missing' } | { kind: 'failed' } | { kind: 'ready'; detail: Detail };

/**
 * One source: what it may send, about which nodes, under which names, with which credentials (FR-040, T-SEC-02). One
 * question per tab, kept in the address (docs/63 §11): does it work, what it sent, about what, how to connect it.
 */
export function SourceDetail({
  tenant,
  sourceId,
  client = sourcesApi,
  installations = installedBaseApi,
  offline = offlineApi,
}: {
  tenant: Membership;
  sourceId: string;
  client?: SourceDetailClient;
  installations?: InstallationsClient;
  offline?: OfflineKeysClient;
}) {
  const { t } = useI18n();
  const asked = useSearchParam('tab');
  const isAdmin = hasAnyRole(tenant, 'administrator');
  const [state, setState] = useState<State>({ kind: 'loading' });
  const [notice, setNotice] = useState<{ error: boolean; text: string } | null>(null);

  const load = useCallback(
    (signal?: AbortSignal) =>
      client.getSource(tenant.tenantId, sourceId, signal).then(
        (detail) => setState({ kind: 'ready', detail }),
        (e: unknown) => !signal?.aborted && setState({ kind: e instanceof ApiError && e.status === 404 ? 'missing' : 'failed' }),
      ),
    [client, tenant.tenantId, sourceId],
  );

  useEffect(() => {
    const controller = new AbortController();
    void load(controller.signal);
    return () => controller.abort();
  }, [load]);

  /** Runs a write; on success shows the returned detail, on refusal the server's reason. */
  const act = async (work: () => Promise<Detail | unknown>, done?: string) => {
    setNotice(null);
    try {
      const result = await work();
      if (result && typeof result === 'object' && 'source' in result) setState({ kind: 'ready', detail: result as Detail });
      else await load();
      if (done) setNotice({ error: false, text: done });
      return true;
    } catch (err) {
      const fields = err instanceof ApiError && err.errors ? Object.values(err.errors).flat().join(' ') : '';
      setNotice({ error: true, text: (err instanceof ApiError && (err.detail || fields)) || t('products.actionFailed') });
      return false;
    }
  };

  if (state.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (state.kind !== 'ready') {
    return (
      <section className="panel">
        <p className={state.kind === 'failed' ? 'notice' : undefined} role={state.kind === 'failed' ? 'alert' : undefined}>
          {t(state.kind === 'missing' ? 'sources.missing' : 'product.failed')}
        </p>
        <Link href="/integrations">{t('sources.back')}</Link>
      </section>
    );
  }

  const { detail } = state;
  const s = detail.source;
  const editable = isAdmin && s.status !== 'revoked';
  const shown = tabs.filter((x) => x !== 'settings' || editable);
  const tab: Tab = shown.find((x) => x === asked) ?? 'status';
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/integrations">{t('sources.title')}</Link>
        </nav>
        <h1>{s.name}</h1>
        <p className="lead">
          <span className={sourceStatusClass[s.status]}>{t(`sources.state.${s.status}` as MessageKey)}</span> {t(`sources.stateLead.${s.status}` as MessageKey)}
        </p>
      </header>

      {notice && (
        <p className={notice.error ? 'notice' : 'hint'} role={notice.error ? 'alert' : 'status'}>
          {notice.text}
        </p>
      )}

      <Tabs
        label={s.name}
        items={shown.map((x) => ({
          href: x === 'status' ? `/integrations/sources/${s.id}` : `/integrations/sources/${s.id}?tab=${x}`,
          label: t(`sources.tab.${x}` as MessageKey),
          current: x === tab,
        }))}
      />

      {tab === 'status' && (
        <Health key={`health-${s.trustRevision}-${s.status}-${s.lastSeenAt ?? ''}`} tenant={tenant} source={s} client={client}>
          {editable && (
            <StatusActions
              status={s.status}
              onActivate={() => act(() => client.activateSource(tenant.tenantId, s.id), t('sources.activated'))}
              onSuspend={(reason) => act(() => client.suspendSource(tenant.tenantId, s.id, reason))}
              onRevoke={(reason) => act(() => client.revokeSource(tenant.tenantId, s.id, reason))}
            />
          )}
        </Health>
      )}

      {tab === 'data' && <Observations tenant={tenant} sourceId={s.id} client={client} canRecheck={editable} />}

      {tab === 'scope' && (
        <>
          <Scope
            key={`scope-${s.trustRevision}`}
            tenant={tenant}
            detail={detail}
            editable={editable}
            installations={installations}
            onSave={(ids, nodeIds) => act(() => client.setSourceScope(tenant.tenantId, s.id, ids, nodeIds), t('sources.saved'))}
          />

          <Identities
            key={`identities-${s.trustRevision}`}
            tenant={tenant}
            detail={detail}
            editable={editable}
            installations={installations}
            onAdd={(ref, nodeId) => act(() => client.addNodeIdentity(tenant.tenantId, s.id, ref, nodeId))}
            onRemove={(id) => act(() => client.removeNodeIdentity(tenant.tenantId, s.id, id))}
          />
        </>
      )}

      {tab === 'setup' && (
        <>
          <Credentials
            detail={detail}
            editable={editable}
            onIssue={async (days) => {
              setNotice(null);
              try {
                const issued = await client.issueCredential(tenant.tenantId, s.id, days);
                await load();
                return issued.token;
              } catch (err) {
                setNotice({ error: true, text: (err instanceof ApiError && err.detail) || t('products.actionFailed') });
                return null;
              }
            }}
            onRevoke={(id) => act(() => client.revokeCredential(tenant.tenantId, s.id, id))}
          />

          {s.allowedKinds.includes('offline-runtime') && (
            <OfflineKeys
              key={`offline-${s.trustRevision}`}
              tenant={tenant}
              sourceId={s.id}
              editable={editable}
              client={offline}
              onRevoked={() => void load()}
            />
          )}

          {s.allowedKinds.includes('pipeline') && <PipelineUse />}
          {s.allowedKinds.includes('installed-base') && <InstalledBaseUse apply={s.applyInstalledBase} />}
          {s.allowedKinds.includes('environment') && <EnvironmentUse />}
          {s.allowedKinds.includes('runtime') && s.type === 'collector' && <CollectorUse />}
          {s.allowedKinds.includes('runtime') && <MeasurementUse />}
        </>
      )}

      {tab === 'settings' && (
        <Settings
          key={`settings-${s.trustRevision}`}
          detail={detail}
          onSave={(input) => act(() => client.updateSource(tenant.tenantId, s.id, input), t('sources.saved'))}
        />
      )}
    </>
  );
}

function StatusActions({
  status,
  onActivate,
  onSuspend,
  onRevoke,
}: {
  status: Detail['source']['status'];
  onActivate: () => Promise<boolean>;
  onSuspend: (reason: string) => Promise<boolean>;
  onRevoke: (reason: string) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const [mode, setMode] = useState<'suspend' | 'revoke' | null>(null);
  const [reason, setReason] = useState('');
  const submit = async (e: FormEvent) => {
    e.preventDefault();
    if ((await (mode === 'suspend' ? onSuspend : onRevoke)(reason.trim())) === true) {
      setMode(null);
      setReason('');
    }
  };
  return (
    <div className="actions-row">
      {status !== 'active' && (
        <button type="button" className="button-primary" onClick={() => void onActivate()}>
          {t('sources.activate')}
        </button>
      )}
      {status !== 'suspended' && (
        <button type="button" className="button-secondary" onClick={() => setMode('suspend')}>
          {t('sources.suspend')}
        </button>
      )}
      <button type="button" className="button-danger" onClick={() => setMode('revoke')}>
        {t('sources.revoke')}
      </button>
      {mode && (
        <form className="form-inline form-inline__full" onSubmit={(e) => void submit(e)}>
          <label className="field">
            <span>{t(mode === 'suspend' ? 'sources.suspendReason' : 'sources.revokeReason')}</span>
            <input value={reason} onChange={(e) => setReason(e.target.value)} minLength={3} maxLength={1000} required />
          </label>
          <button type="submit" className={mode === 'revoke' ? 'button-danger' : 'button-secondary'} disabled={reason.trim().length < 3}>
            {t(mode === 'suspend' ? 'sources.suspend' : 'sources.revokeConfirm')}
          </button>
          <button type="button" className="button-quiet" onClick={() => setMode(null)}>
            {t('sources.cancel')}
          </button>
        </form>
      )}
    </div>
  );
}

function Settings({ detail, onSave }: { detail: Detail; onSave: (input: sourcesApi.SourceInput) => Promise<boolean> }) {
  const { t } = useI18n();
  const s = detail.source;
  const [name, setName] = useState(s.name);
  const [type, setType] = useState<SourceType>(s.type);
  const [description, setDescription] = useState(s.description ?? '');
  const [kinds, setKinds] = useState<EvidenceKind[]>(s.allowedKinds);
  const [apply, setApply] = useState(s.applyInstalledBase);
  const installedBase = kinds.includes('installed-base');
  return (
    <section className="panel" aria-labelledby="source-settings">
      <h2 id="source-settings">{t('sources.settings')}</h2>
      <form
        className="form"
        onSubmit={(e) => {
          e.preventDefault();
          void onSave({ name: name.trim(), type, description: description.trim() || null, allowedKinds: kinds, applyInstalledBase: installedBase && apply });
        }}
      >
        <div className="form-row">
          <label className="field">
            <span>{t('sources.name')}</span>
            <input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} required />
          </label>
          <label className="field">
            <span>{t('sources.typeLabel')}</span>
            <select value={type} onChange={(e) => setType(e.target.value as SourceType)}>
              {sourceTypes.map((x) => (
                <option key={x} value={x}>
                  {t(`sources.type.${x}` as MessageKey)}
                </option>
              ))}
            </select>
          </label>
        </div>
        <label className="field">
          <span>{t('sources.description')}</span>
          <input value={description} onChange={(e) => setDescription(e.target.value)} maxLength={2000} />
        </label>
        <KindPicker value={kinds} onChange={setKinds} />
        <p className="hint">{t('sources.kindsHint')}</p>
        {installedBase && (
          <label className="check">
            <input type="checkbox" checked={apply} onChange={(e) => setApply(e.target.checked)} />
            {t('sources.applyInstalledBase')}
          </label>
        )}
        {installedBase && <p className="hint">{t('sources.applyInstalledBaseHint')}</p>}
        <div>
          <button type="submit" className="button-secondary" disabled={!name.trim()}>
            {t('sources.save')}
          </button>
        </div>
      </form>
    </section>
  );
}

function useInstallations(tenant: Membership, client: InstallationsClient) {
  const [items, setItems] = useState<Installation[] | null>(null);
  useEffect(() => {
    const controller = new AbortController();
    everyPage((c) => client.listInstallations(tenant.tenantId, { limit: largestPage }, c, controller.signal)).then(setItems, () => setItems([]));
    return () => controller.abort();
  }, [client, tenant.tenantId]);
  return items;
}

/** The server takes no more entries for one source (SourceRegistry.MaxScopeEntries). */
const scopeLimit = 1000;

function Scope({
  tenant,
  detail,
  editable,
  installations,
  onSave,
}: {
  tenant: Membership;
  detail: Detail;
  editable: boolean;
  installations: InstallationsClient;
  onSave: (installationIds: string[], nodeIds: string[]) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const all = useInstallations(tenant, installations);
  const whole = detail.scope.filter((e) => !e.nodeId).map((e) => e.installationId);
  const single = detail.scope.filter((e) => e.nodeId);
  const covered = useShown(
    detail.scope.filter((e) => !e.nodeId),
    '',
  );
  const [selected, setSelected] = useState<ReadonlySet<string>>(() => new Set(whole));
  const [q, setQ] = useState('');
  // What the source already covers stands first, so it can be checked and taken out without a search.
  const covers = new Set(whole);
  const found = (all ?? [])
    .filter((i) => holds(q, i.externalId, i.customerName, i.productName))
    .sort((a, b) => Number(covers.has(b.id)) - Number(covers.has(a.id)));
  const { shown, more } = useShown(found, q);
  const entries = selected.size + single.length;
  const allFound = found.length > 0 && found.every((i) => selected.has(i.id));
  const set = (ids: string[], on: boolean) => {
    const next = new Set(selected);
    for (const id of ids) {
      if (on) next.add(id);
      else next.delete(id);
    }
    setSelected(next);
  };
  const changed = selected.size !== covers.size || whole.some((id) => !selected.has(id));
  return (
    <section className="panel" aria-labelledby="source-scope">
      <div>
        <h2 id="source-scope">
          {t('sources.scope')}
          <span className="count">{detail.scope.length}</span>
        </h2>
        <p className="hint">{t('sources.scopeLead')}</p>
      </div>
      {detail.scope.length === 0 && <p className="hint">{t('sources.noScope')}</p>}
      {single.length > 0 && (
        <ul className="change-list">
          {single.map((e) => (
            <li key={e.nodeId}>
              <span className="mono">
                {e.installationExternalId} / {e.nodeExternalId}
              </span>{' '}
              <span className="hint">{t('sources.nodeOnly')}</span>
            </li>
          ))}
        </ul>
      )}
      {!editable && whole.length > 0 && (
        <>
          <ul className="change-list">
            {covered.shown.map((e) => (
              <li key={e.installationId} className="mono">
                {e.installationExternalId}
              </li>
            ))}
          </ul>
          {covered.more}
        </>
      )}
      {editable && all && (
        <form
          className="form"
          onSubmit={(e) => {
            e.preventDefault();
            void onSave(
              [...selected],
              single.flatMap((x) => (x.nodeId ? [x.nodeId] : [])),
            );
          }}
        >
          <ShortListSearch label={t('sources.scopeSearch')} value={q} rows={all.length} onChange={setQ} />
          {found.length > 1 && (
            <div>
              <button
                type="button"
                className="button-quiet"
                onClick={() =>
                  set(
                    found.map((i) => i.id),
                    !allFound,
                  )
                }
              >
                {t(allFound ? 'sources.scopeNoneOf' : 'sources.scopeAll').replace('{n}', String(found.length))}
              </button>
            </div>
          )}
          {found.length === 0 && all.length > 0 && <p className="hint">{t('list.none')}</p>}
          <fieldset className="scope-list">
            <legend className="visually-hidden">{t('sources.scope')}</legend>
            {shown.map((i) => (
              <label key={i.id} className="check">
                <input type="checkbox" checked={selected.has(i.id)} onChange={(e) => set([i.id], e.target.checked)} />
                <span className="mono">{i.externalId}</span>
                <span className="hint">
                  {i.customerName} · {i.productName}
                </span>
              </label>
            ))}
          </fieldset>
          {more}
          <p className={entries > scopeLimit ? 'notice' : 'hint'} role="status">
            {t(entries > scopeLimit ? 'sources.scopeOver' : 'sources.scopeChosen')
              .replace('{n}', String(entries))
              .replace('{max}', String(scopeLimit))}
          </p>
          <div>
            <button type="submit" className="button-secondary" disabled={!changed || entries > scopeLimit}>
              {t('sources.saveScope')}
            </button>
          </div>
        </form>
      )}
    </section>
  );
}

function Identities({
  tenant,
  detail,
  editable,
  installations,
  onAdd,
  onRemove,
}: {
  tenant: Membership;
  detail: Detail;
  editable: boolean;
  installations: InstallationsClient;
  onAdd: (externalRef: string, nodeId: string) => Promise<boolean>;
  onRemove: (mappingId: string) => Promise<boolean>;
}) {
  const { t } = useI18n();
  const [nodes, setNodes] = useState<{ of: string; items: InstalledNode[] } | null>(null);
  const [ref, setRef] = useState('');
  const [chosen, setChosen] = useState('');
  const [nodeId, setNodeId] = useState('');
  const known = useShown(detail.nodeIdentities, '');
  const inScope = [...new Map(detail.scope.map((e) => [e.installationId, e.installationExternalId]))].map(([value, label]) => ({ value, label }));
  // One installation needs no choice.
  const installationId = inScope.length === 1 ? (inScope[0]?.value ?? '') : inScope.some((o) => o.value === chosen) ? chosen : '';

  // The servers of one installation at a time: a source may cover a thousand of them.
  useEffect(() => {
    if (!editable || !installationId) return;
    const controller = new AbortController();
    const entries = detail.scope.filter((e) => e.installationId === installationId);
    const whole = entries.some((e) => !e.nodeId);
    everyPage((c) => installations.listNodes(tenant.tenantId, installationId, c, controller.signal)).then(
      (items) => setNodes({ of: installationId, items: items.filter((n) => whole || entries.some((e) => e.nodeId === n.id)) }),
      () => undefined,
    );
    return () => controller.abort();
  }, [editable, installations, tenant.tenantId, detail.scope, installationId]);
  const offered = nodes?.of === installationId ? nodes.items : [];

  return (
    <section className="panel" aria-labelledby="source-identities">
      <div>
        <h2 id="source-identities">
          {t('sources.identities')}
          <span className="count">{detail.nodeIdentities.length}</span>
        </h2>
        <p className="hint">{t('sources.identitiesLead')}</p>
      </div>
      {detail.nodeIdentities.length > 0 && (
        <ul className="change-list">
          {known.shown.map((m) => (
            <li key={m.id} className="identity-row">
              <span className="mono">{m.externalRef}</span>
              <span aria-hidden="true">→</span>
              <span className="mono">
                {m.installationExternalId} / {m.nodeExternalId}
              </span>
              {editable && (
                <ConfirmButton
                  label={t('sources.remove')}
                  question={t('sources.removeAsk').replace('{name}', m.externalRef)}
                  consequence={t('sources.removeHint')}
                  onConfirm={() => void onRemove(m.id)}
                />
              )}
            </li>
          ))}
        </ul>
      )}
      {known.more}
      {editable && (
        <AddForm label={t('sources.addIdentity')}>
          <form
            className="form-inline"
            onSubmit={(e) => {
              e.preventDefault();
              void onAdd(ref.trim(), nodeId).then((ok) => {
                if (ok) {
                  setRef('');
                  setNodeId('');
                }
              });
            }}
          >
            <label className="field">
              <span>{t('sources.externalRef')}</span>
              <input className="mono" value={ref} onChange={(e) => setRef(e.target.value)} maxLength={128} placeholder="host-7f3a" />
            </label>
            {inScope.length > 1 && (
              <label className="field">
                <span>{t('sources.identityInstallation')}</span>
                <PickOne
                  value={installationId}
                  all={t('sources.pickInstallation')}
                  options={inScope}
                  onChange={(v) => {
                    setChosen(v);
                    setNodeId('');
                  }}
                />
              </label>
            )}
            <label className="field">
              <span>{t('sources.node')}</span>
              <PickOne
                value={nodeId}
                all={t(offered.length > 0 || (inScope.length > 1 && !installationId) ? 'sources.pickNode' : 'sources.noNodes')}
                options={offered.map((n) => ({ value: n.id, label: n.externalId }))}
                onChange={setNodeId}
              />
            </label>
            <button type="submit" className="button-secondary" disabled={!ref.trim() || !nodeId}>
              {t('sources.map')}
            </button>
          </form>
        </AddForm>
      )}
    </section>
  );
}

function Credentials({
  detail,
  editable,
  onIssue,
  onRevoke,
}: {
  detail: Detail;
  editable: boolean;
  onIssue: (days: number | null) => Promise<string | null>;
  onRevoke: (credentialId: string) => Promise<boolean>;
}) {
  const { t, formatDateTime } = useI18n();
  const [days, setDays] = useState('365');
  const [token, setToken] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);
  return (
    <section className="panel" aria-labelledby="source-credentials">
      <div>
        <h2 id="source-credentials">
          {t('sources.credentials')}
          <span className="count">{detail.source.usableCredentials}</span>
        </h2>
        <p className="hint">{t('sources.credentialsLead')}</p>
      </div>
      {token && (
        <div className="issued" role="status">
          <p>{t('sources.tokenOnce')}</p>
          <div className="issued__row">
            <input className="mono" readOnly value={token} aria-label={t('sources.token')} onFocus={(e) => e.target.select()} />
            <button
              type="button"
              className="button-secondary"
              onClick={() =>
                navigator.clipboard?.writeText(token).then(
                  () => setCopied(true),
                  () => setCopied(false),
                )
              }
            >
              {copied ? t('invite.copied') : t('invite.copy')}
            </button>
          </div>
        </div>
      )}
      {detail.credentials.length > 0 && (
        <ul className="change-list">
          {detail.credentials.map((c) => (
            <li key={c.id} className={c.state === 'active' ? 'identity-row' : 'identity-row row--muted'}>
              <span className="mono">{c.prefix}…</span>
              <span className={c.state === 'active' ? 'tag tag--flush' : 'tag tag--review tag--flush'}>{t(`sources.credential.${c.state}` as MessageKey)}</span>
              <span className="hint">
                {c.expiresAt ? t('sources.expires').replace('{time}', formatDateTime(new Date(c.expiresAt))) : t('sources.noExpiry')}
                {' · '}
                {c.lastUsedAt ? t('sources.used').replace('{time}', formatDateTime(new Date(c.lastUsedAt))) : t('sources.unused')}
              </span>
              {editable && c.state === 'active' && (
                <button type="button" className="button-quiet" onClick={() => void onRevoke(c.id)}>
                  {t('sources.revokeCredential')}
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      {editable && (
        <form
          className="form-inline"
          onSubmit={(e) => {
            e.preventDefault();
            setCopied(false);
            void onIssue(days ? Number(days) : null).then(setToken);
          }}
        >
          <label className="field field--narrow">
            <span>{t('sources.validDays')}</span>
            <input type="number" min={1} max={730} value={days} onChange={(e) => setDays(e.target.value)} />
          </label>
          <button type="submit" className="button-secondary" disabled={detail.source.usableCredentials >= 2}>
            {t('sources.issue')}
          </button>
          {detail.source.usableCredentials >= 2 && <p className="hint form-inline__full">{t('sources.rotateHint')}</p>}
        </form>
      )}
    </section>
  );
}

const offlineKeyClass: Record<OfflineKey['status'], string> = {
  active: 'tag tag--flush',
  retired: 'tag tag--review tag--flush',
  revoked: 'tag tag--review tag--flush',
};

/**
 * Keys that sign offline reports for this source (FR-047, docs/60). The private key stays with the operator; Aftory keeps
 * the public key. Retiring rotates with a grace period, revoking is for a compromised key and takes back what it signed.
 */
function OfflineKeys({
  tenant,
  sourceId,
  editable,
  client,
  onRevoked,
}: {
  tenant: Membership;
  sourceId: string;
  editable: boolean;
  client: OfflineKeysClient;
  onRevoked: () => void;
}) {
  const { t, formatDateTime } = useI18n();
  const [keys, setKeys] = useState<OfflineKey[] | 'loading' | 'failed'>('loading');
  const [version, setVersion] = useState(0);
  const [name, setName] = useState('');
  const [pem, setPem] = useState('');
  const [grace, setGrace] = useState<Record<string, string>>({});
  const [reason, setReason] = useState<Record<string, string>>({});
  const [revoking, setRevoking] = useState<string | null>(null);
  const [notice, setNotice] = useState<{ error: boolean; text: string } | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listOfflineKeys(tenant.tenantId, sourceId, controller.signal).then(setKeys, () => !controller.signal.aborted && setKeys('failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId, sourceId, version]);

  const run = async (work: () => Promise<unknown>, done: string) => {
    setNotice(null);
    try {
      await work();
      setNotice({ error: false, text: done });
      setVersion((v) => v + 1);
      return true;
    } catch (err) {
      const fields = err instanceof ApiError && err.errors ? Object.values(err.errors).flat().join(' ') : '';
      setNotice({ error: true, text: (err instanceof ApiError && (fields || err.detail)) || t('products.actionFailed') });
      return false;
    }
  };

  const register = async (e: FormEvent) => {
    e.preventDefault();
    if (await run(() => client.registerOfflineKey(tenant.tenantId, sourceId, name.trim(), pem.trim()), t('offline.registered'))) {
      setName('');
      setPem('');
    }
  };

  const commands = [
    'aftory-measure keygen --out-private site.key --out-public site.pub',
    'aftory-measure --installation <id> --node <id> --pid <process-id> --sign-key site.key --key-id <key-id> --out report.json',
  ];
  return (
    <section className="panel" aria-labelledby="source-offline">
      <div>
        <h2 id="source-offline">{t('offline.keys')}</h2>
        <p className="hint">{t('offline.keysLead')}</p>
      </div>
      <pre className="command" aria-label={t('offline.commands')}>
        {commands.join('\n\n')}
      </pre>
      <ul className="change-list">
        <li>{t('offline.privateStays')}</li>
        <li>{t('offline.policyHint')}</li>
      </ul>
      {notice && (
        <p className={notice.error ? 'notice' : 'hint'} role={notice.error ? 'alert' : 'status'}>
          {notice.text}
        </p>
      )}
      {keys === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {keys === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {Array.isArray(keys) && keys.length === 0 && <p className="hint">{t('offline.none')}</p>}
      {Array.isArray(keys) && keys.length > 0 && (
        <ul className="change-list">
          {keys.map((k) => (
            <li key={k.id} className={k.verifiesNow ? 'identity-row' : 'identity-row row--muted'}>
              <span>{k.name}</span>
              <span className={offlineKeyClass[k.status]}>{t(`offline.status.${k.status}` as MessageKey)}</span>
              <span className="hint">
                <span className="mono">{t('offline.keyId').replace('{id}', k.id)}</span>
                {' · '}
                <span className="mono" title={k.fingerprint}>
                  SHA-256 {k.fingerprint.slice(0, 16)}…
                </span>
                {' · '}
                {k.status === 'retired' && k.acceptUntil
                  ? t(k.verifiesNow ? 'offline.acceptUntil' : 'offline.graceOver').replace('{time}', formatDateTime(new Date(k.acceptUntil)))
                  : k.status === 'revoked'
                    ? t('offline.revokedBecause').replace('{reason}', k.revokeReason ?? '')
                    : k.lastUsedAt
                      ? t('sources.used').replace('{time}', formatDateTime(new Date(k.lastUsedAt)))
                      : t('sources.unused')}
              </span>
              {editable && k.status === 'active' && (
                <span className="form-inline">
                  <label className="field field--narrow">
                    <span>{t('offline.graceDays')}</span>
                    <input type="number" min={0} max={90} value={grace[k.id] ?? '30'} onChange={(e) => setGrace({ ...grace, [k.id]: e.target.value })} />
                  </label>
                  <button
                    type="button"
                    className="button-quiet"
                    onClick={() => void run(() => client.retireOfflineKey(tenant.tenantId, k.id, Number(grace[k.id] ?? '30')), t('offline.retired'))}
                  >
                    {t('offline.retire')}
                  </button>
                </span>
              )}
              {editable && k.status !== 'revoked' && revoking !== k.id && (
                <button type="button" className="button-quiet" onClick={() => setRevoking(k.id)}>
                  {t('offline.revoke')}
                </button>
              )}
              {editable && revoking === k.id && (
                <form
                  className="form-inline"
                  onSubmit={(e) => {
                    e.preventDefault();
                    void run(() => client.revokeOfflineKey(tenant.tenantId, k.id, (reason[k.id] ?? '').trim()), t('offline.revoked')).then((ok) => {
                      if (ok) {
                        setRevoking(null);
                        onRevoked();
                      }
                    });
                  }}
                >
                  <label className="field">
                    <span>{t('offline.revokeReason')}</span>
                    <input required maxLength={500} value={reason[k.id] ?? ''} onChange={(e) => setReason({ ...reason, [k.id]: e.target.value })} />
                  </label>
                  <button type="submit" className="button-danger">
                    {t('offline.revokeConfirm')}
                  </button>
                  <button type="button" className="button-quiet" onClick={() => setRevoking(null)}>
                    {t('offline.cancel')}
                  </button>
                  <p className="hint form-inline__full">{t('offline.revokeHint')}</p>
                </form>
              )}
            </li>
          ))}
        </ul>
      )}
      {editable && (
        <AddForm label={t('offline.add')}>
          <form className="form" onSubmit={(e) => void register(e)}>
            <label className="field">
              <span>{t('offline.name')}</span>
              <input required maxLength={100} value={name} onChange={(e) => setName(e.target.value)} />
            </label>
            <label className="field">
              <span>{t('offline.publicKey')}</span>
              <textarea
                className="mono"
                required
                rows={4}
                maxLength={4096}
                placeholder="-----BEGIN PUBLIC KEY-----"
                value={pem}
                onChange={(e) => setPem(e.target.value)}
              />
            </label>
            <div>
              <button type="submit" className="button-secondary">
                {t('offline.register')}
              </button>
            </div>
          </form>
        </AddForm>
      )}
    </section>
  );
}

const reasonsOf = (o: Observation) => explained(o).filter((r) => r !== saidAbove);

type ObservationFilter = Extract<ObservationValidation, 'accepted' | 'quarantined'> | null;
const observationFilters: ObservationFilter[] = [null, 'accepted', 'quarantined'];

/** How many events are listed before someone asks for the rest. */
const firstEvents = 10;
/** Said once above the list: it is true of every event of such a kind and explains no single one. */
const saidAbove = 'kind_cannot_confirm_runtime';

/** What the source sent and what the ingest decided (PSCP-021). Read-only: events are never edited, only resent. */
function Observations({
  tenant,
  sourceId,
  client,
  canRecheck,
}: {
  tenant: Membership;
  sourceId: string;
  client: Pick<SourceDetailClient, 'listObservations' | 'recheckObservation'>;
  canRecheck: boolean;
}) {
  const { t, formatDateTime } = useI18n();
  const [filter, setFilter] = useState<ObservationFilter>(null);
  const [reload, setReload] = useState(0);
  const [busy, setBusy] = useState<string | null>(null);
  const [outcome, setOutcome] = useState<{ error: boolean; text: string } | null>(null);

  /** Judges a quarantined event again under today's configuration; an accepted copy is stored next to the original. */
  const recheck = async (o: Observation) => {
    setBusy(o.id);
    setOutcome(null);
    try {
      const result = await client.recheckObservation(tenant.tenantId, o.id);
      setOutcome({ error: false, text: t(`recheck.${result.outcome}` as MessageKey) });
      setReload((n) => n + 1);
    } catch (err) {
      setOutcome({ error: true, text: (err instanceof ApiError && err.detail) || t('products.actionFailed') });
    } finally {
      setBusy(null);
    }
  };
  const [loaded, setLoaded] = useState<{ filter: ObservationFilter; items: Observation[] | 'failed' } | null>(null);
  // A result for another filter is stale: show loading until this one arrives.
  const items = loaded?.filter === filter ? loaded.items : null;
  const [all, setAll] = useState(false);
  const events = Array.isArray(items) ? (all ? items : items.slice(0, firstEvents)) : [];

  useEffect(() => {
    const controller = new AbortController();
    client.listObservations(tenant.tenantId, sourceId, filter, controller.signal).then(
      (list) => setLoaded({ filter, items: list }),
      () => !controller.signal.aborted && setLoaded({ filter, items: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, sourceId, filter, reload]);

  return (
    <section className="panel" aria-labelledby="source-observations">
      <div>
        <h2 id="source-observations">{t('observations.title')}</h2>
        <p className="hint">{t('observations.lead')}</p>
      </div>
      <div className="segmented" role="group" aria-label={t('observations.filter')}>
        {observationFilters.map((f) => (
          <button key={f ?? 'all'} type="button" className="segmented__option" aria-pressed={filter === f} onClick={() => setFilter(f)}>
            {t(`observations.${f ?? 'all'}` as MessageKey)}
          </button>
        ))}
      </div>
      {outcome && (
        <p className={outcome.error ? 'notice' : 'hint'} role={outcome.error ? 'alert' : 'status'}>
          {outcome.text}
        </p>
      )}
      {items === null && <p className="hint">{t('products.loading')}</p>}
      {items === 'failed' && (
        <p className="notice" role="alert">
          {t('observations.failed')}
        </p>
      )}
      {Array.isArray(items) && items.length === 0 && <p className="hint">{t(filter ? 'observations.noneFiltered' : 'observations.none')}</p>}
      {events.some((o) => explained(o).includes(saidAbove)) && <p className="hint">{t(`recognition.reason.${saidAbove}`)}</p>}
      {events.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('observations.received')}</th>
                <th scope="col">{t('observations.event')}</th>
                <th scope="col">{t('observations.node')}</th>
                <th scope="col">{t('observations.result')}</th>
              </tr>
            </thead>
            <tbody>
              {events.map((o) => (
                <tr key={o.id}>
                  <td data-label={t('observations.received')}>
                    <time dateTime={o.receivedAt}>{formatDateTime(new Date(o.receivedAt))}</time>
                    <span className="hint observation__sub">{t('observations.observed').replace('{time}', formatDateTime(new Date(o.observedAt)))}</span>
                  </td>
                  <td data-label={t('observations.event')}>
                    <span className="mono break">{o.eventId}</span>
                    <span className="hint observation__sub">{t(`kind.${o.kind}` as MessageKey)}</span>
                  </td>
                  <td data-label={t('observations.node')}>
                    <span className="mono break">
                      {o.installationExternalId} / {o.nodeExternalId}
                    </span>
                    {!o.nodeId && <span className="hint observation__sub">{t('observations.unresolved')}</span>}
                  </td>
                  <td data-label={t('observations.result')}>
                    <span className="tag-row">
                      <span className={o.validation === 'accepted' ? 'tag tag--flush' : 'tag tag--review tag--flush'}>
                        {t(`observations.state.${o.validation}` as MessageKey)}
                      </span>
                      {o.recognition && <span className={qualityClass[o.recognition.quality]}>{t(`quality.${o.recognition.quality}` as MessageKey)}</span>}
                    </span>
                    {o.recognition?.releaseExternalId && (
                      <span className="hint observation__sub">
                        {t('recognition.release')
                          .replace('{release}', o.recognition.releaseExternalId)
                          .replace('{label}', o.recognition.releaseVersionLabel ?? '')}
                      </span>
                    )}
                    {(o.validationReasons.length > 0 || reasonsOf(o).length > 0) && (
                      <ul className="observation__reasons">
                        {o.validationReasons.map((r) => (
                          <li key={r}>{t(`observations.reason.${r}` as MessageKey)}</li>
                        ))}
                        {reasonsOf(o).map((r) => (
                          <li key={r}>
                            {t(`recognition.reason.${r}` as MessageKey)}
                            {flaggedBy.has(r) && o.recognition && o.recognition.flaggedArtifacts.length > 0 && (
                              <>
                                {' '}
                                <span className="mono">{o.recognition.flaggedArtifacts.join(', ')}</span>
                              </>
                            )}
                          </li>
                        ))}
                      </ul>
                    )}
                    {o.recheckOf && <span className="hint observation__sub">{t('recheck.copy')}</span>}
                    {canRecheck && o.recheckable && (
                      <button type="button" className="button-secondary observation__recheck" disabled={busy !== null} onClick={() => void recheck(o)}>
                        {busy === o.id ? t('recheck.busy') : t('recheck.action')}
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {Array.isArray(items) && items.length > events.length && (
        <div>
          <button type="button" className="button-secondary" onClick={() => setAll(true)}>
            {t('observations.showAll').replace('{n}', String(items.length))}
          </button>
        </div>
      )}
    </section>
  );
}

/**
 * What the source last did and what it still needs (FR-074, docs/40): the state, when it last called and last delivered
 * something that counts, its last quarantine and refusal, and the onboarding steps. Computed on the server.
 */
function Health({
  tenant,
  source,
  client,
  children,
}: {
  tenant: Membership;
  source: Detail['source'];
  client: Pick<SourceDetailClient, 'getSourceHealth'>;
  children: ReactNode;
}) {
  const sourceId = source.id;
  const { t, formatDateTime } = useI18n();
  const [health, setHealth] = useState<SourceHealth | 'failed' | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.getSourceHealth(tenant.tenantId, sourceId, controller.signal).then(setHealth, () => !controller.signal.aborted && setHealth('failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId, sourceId]);

  const when = (at: string | null) => (at ? <time dateTime={at}>{formatDateTime(new Date(at))}</time> : t('sources.never'));
  return (
    <section className="panel" aria-labelledby="source-health" aria-busy={health === null}>
      <h2 id="source-health">{t('health.title')}</h2>
      {health === null && <p className="hint">{t('products.loading')}</p>}
      {health === 'failed' && (
        <p className="notice" role="alert">
          {t('health.failed')}
        </p>
      )}
      {health && health !== 'failed' && (
        <>
          <p>
            <span className={healthClass[health.state]}>{t(`health.state.${health.state}` as MessageKey)}</span>{' '}
            <span className="hint">{t(`health.stateLead.${health.state}` as MessageKey)}</span>
          </p>
          <dl className="facts">
            <div>
              <dt>{t('sources.kinds')}</dt>
              <dd>{source.allowedKinds.length ? <Kinds kinds={source.allowedKinds} /> : t('sources.noKinds')}</dd>
            </div>
            <div>
              <dt>{t('health.lastContact')}</dt>
              <dd>{when(health.lastContactAt)}</dd>
            </div>
            <div>
              <dt>{t('health.lastAccepted')}</dt>
              <dd>{when(health.lastAcceptedAt)}</dd>
            </div>
            <div>
              <dt>{t('health.window')}</dt>
              <dd>{t('health.counts').replace('{accepted}', String(health.accepted)).replace('{quarantined}', String(health.quarantined))}</dd>
            </div>
            {health.lastQuarantinedAt && (
              <div className="facts__wide">
                <dt>{t('health.lastQuarantine')}</dt>
                <dd>
                  {when(health.lastQuarantinedAt)}
                  {health.lastQuarantineReasons.length > 0 && (
                    <span className="hint block">{health.lastQuarantineReasons.map((r) => t(`observations.reason.${r}` as MessageKey)).join('; ')}</span>
                  )}
                </dd>
              </div>
            )}
            {health.lastDenial && (
              <div className="facts__wide">
                <dt>{t('health.lastDenial')}</dt>
                <dd>
                  {when(health.lastDenial.at)} <span className="mono">{health.lastDenial.reason}</span>
                </dd>
              </div>
            )}
          </dl>
          {health.onboarding.some((step) => !step.done) && (
            <div>
              <h3>{t('health.onboarding')}</h3>
              <ul className="onboarding" aria-label={t('health.onboarding')}>
                {health.onboarding.map((step) => (
                  <li key={step.step} className={step.done ? 'onboarding__step onboarding__step--done' : 'onboarding__step'}>
                    <span className="visually-hidden">{t(step.done ? 'health.done' : 'health.open')}: </span>
                    {t(`health.step.${step.step}` as MessageKey)}
                  </li>
                ))}
              </ul>
              <p className="hint">{t('health.tryFirst')}</p>
              <pre className="command">aftory-emit event --file event.json --dry-run</pre>
            </div>
          )}
        </>
      )}
      {source.statusReason && (
        <p>
          <span className="hint">{t('sources.reason')}:</span> {source.statusReason}
        </p>
      )}
      {children}
      <TechnicalDetails items={[{ label: t('sources.trustRevision'), value: source.trustRevision }]} />
    </section>
  );
}

/** How a CRM, ITSM or CMDB sends the installed base (PSCP-064, docs/62). */
export function InstalledBaseUse({ apply }: { apply: boolean }) {
  const { t } = useI18n();
  const command = [
    'curl -sS -X POST "$AFTORY_URL/api/v1/integration/installed-base" \\',
    '  -H "Authorization: Bearer $AFTORY_TOKEN" \\',
    '  -F customers=@customers.csv -F installations=@installations.csv -F nodes=@nodes.csv',
  ];
  return (
    <section className="panel" aria-labelledby="source-installed-base">
      <div>
        <h2 id="source-installed-base">{t('installedBaseSync.title')}</h2>
        <p className="hint">{t('installedBaseSync.lead')}</p>
      </div>
      <pre className="command" aria-label={t('installedBaseSync.command')}>
        {command.join('\n')}
      </pre>
      <ul className="change-list">
        <li>{t('installedBaseSync.match')}</li>
        <li>{t(apply ? 'installedBaseSync.applied' : 'installedBaseSync.review')}</li>
        <li>{t('installedBaseSync.same')}</li>
        <li>{t('pipeline.token')}</li>
      </ul>
    </section>
  );
}

/** How a monitoring system or an inventory sends what runs around the product (FR-113, docs/115 §4). */
export function EnvironmentUse() {
  const { t } = useI18n();
  const command = [
    'curl -sS -X POST "$AFTORY_URL/api/v1/ingest/environment" \\',
    '  -H "Authorization: Bearer $AFTORY_TOKEN" -H "Content-Type: application/json" \\',
    `  -d '{"schemaVersion":1,"items":[{"installationExternalId":"<id>","componentKey":"postgresql","value":"15.4","observedAt":"2027-01-15T08:00:00Z"}]}'`,
  ];
  return (
    <section className="panel" aria-labelledby="source-environment">
      <div>
        <h2 id="source-environment">{t('env.send')}</h2>
        <p className="hint">{t('env.sendLead')}</p>
      </div>
      <pre className="command" aria-label={t('env.sendCommand')}>
        {command.join('\n')}
      </pre>
      <ul className="change-list">
        <li>{t('env.sendTime')}</li>
        <li>{t('env.sendServer')}</li>
        <li>{t('env.sendAbsent')}</li>
        <li>
          {t('env.sendComponents')} <Link href="/settings/environment">{t('env.title')}</Link>
        </li>
        <li>{t('pipeline.token')}</li>
      </ul>
    </section>
  );
}

/** How a build pipeline uses this source (FR-072, docs/38): three separate inputs, none of them runtime evidence. */
export function PipelineUse() {
  const { t } = useI18n();
  const commands = [
    'aftory-emit manifest --release <release-id> --version <label> --publish-dir <dir> --out manifest.json',
    'aftory-emit release --product <product-external-id> --manifest manifest.json',
    'aftory-emit sbom --product <product-external-id> --release <release-id> --file sbom.cdx.json',
    'aftory-emit deployment --installation <id> --node <id> --release <release-id> --run <run-id>',
  ];
  return (
    <section className="panel" aria-labelledby="source-pipeline">
      <div>
        <h2 id="source-pipeline">{t('pipeline.title')}</h2>
        <p className="hint">{t('pipeline.lead')}</p>
      </div>
      <pre className="command" aria-label={t('pipeline.commands')}>
        {commands.join('\n\n')}
      </pre>
      <ul className="change-list">
        <li>{t('pipeline.token')}</li>
        <li>{t('pipeline.notRuntime')}</li>
        <li>
          {t('pipeline.templates')} <span className="mono">contracts/azure-devops/</span>
        </li>
      </ul>
    </section>
  );
}

export function MeasurementUse() {
  const { t } = useI18n();
  const commands = ['aftory-measure --installation <id> --node <id> --pid <process-id> --out measurement.json', 'aftory-emit event --file measurement.json'];
  return (
    <section className="panel" aria-labelledby="source-measure">
      <div>
        <h2 id="source-measure">{t('measure.title')}</h2>
        <p className="hint">{t('measure.lead')}</p>
      </div>
      <pre className="command" aria-label={t('measure.commands')}>
        {commands.join('\n\n')}
      </pre>
      <ul className="change-list">
        <li>{t('measure.iis')}</li>
        <li>{t('measure.noAccess')}</li>
        <li>{t('measure.swap')}</li>
        <li>{t('measure.policy')}</li>
      </ul>
    </section>
  );
}

/** The languages with a Collector SDK (docs/15 §2.2). .NET is the only method every evidence policy allows from the start. */
const collectorLanguages = [
  { key: 'dotnet', name: '.NET', method: null },
  { key: 'jvm', name: 'Java, Kotlin, Scala (JVM)', method: 'collector-sdk-jvm-v1' },
  { key: 'python', name: 'Python', method: 'collector-sdk-python-v1' },
  { key: 'node', name: 'JavaScript, TypeScript (Node.js)', method: 'collector-sdk-node-v1' },
  { key: 'native', name: 'C, C++', method: 'collector-sdk-native-v1' },
  { key: 'go', name: 'Go', method: 'collector-sdk-native-v1' },
  { key: 'rust', name: 'Rust', method: 'collector-sdk-native-v1' },
  { key: 'php', name: 'PHP', method: 'collector-sdk-php-v1' },
] as const;
type CollectorLanguage = (typeof collectorLanguages)[number]['key'];

/** How a vendor's application reports itself with the Collector SDK of its language (FR-076–079, docs/41, 58, 86, 87). */
export function CollectorUse() {
  const { t } = useI18n();
  const [language, setLanguage] = useState<CollectorLanguage>('dotnet');
  const address = window.location.origin;
  const program = 'builder.Services.AddAftoryCollector(builder.Configuration.GetSection("Aftory:Collector"));';
  const settings = [
    '"Aftory": {',
    '  "Collector": {',
    '    "Enabled": true,',
    `    "Endpoint": "${address}",`,
    '    "InstallationExternalId": "<installation-id>",',
    '    "NodeExternalId": "<node-id>",',
    '    "HeartbeatInterval": "00:15:00"',
    '  }',
    '}',
  ];
  const jvm = [
    'java -javaagent:aftory-collector.jar=aftory-collector.properties -jar <your-app>.jar',
    '# aftory-collector.properties',
    'enabled=true',
    `endpoint=${address}`,
    'installationExternalId=<installation-id>',
    'nodeExternalId=<node-id>',
    'heartbeatInterval=PT15M',
  ];
  const python = [
    'import aftory_collector',
    '',
    'aftory_collector.start(',
    '    enabled=True,',
    `    endpoint="${address}",`,
    '    installation_external_id="<installation-id>",',
    '    node_external_id="<node-id>",',
    '    application_directory="<directory-of-your-code>",',
    '    heartbeat_interval=900,',
    ')',
  ];
  const node = [
    "import { start } from 'aftory-collector';",
    '',
    'start({',
    '  enabled: true,',
    `  endpoint: '${address}',`,
    "  installationExternalId: '<installation-id>',",
    "  nodeExternalId: '<node-id>',",
    "  applicationDirectory: '<directory-of-your-code>',",
    '  heartbeatInterval: 900,',
    '});',
  ];
  const native = [
    '#include <aftory_collector.h>',
    '',
    'aftory_collector_options options = AFTORY_COLLECTOR_OPTIONS_INIT;',
    'options.enabled = 1;',
    `options.endpoint = "${address}";`,
    'options.installation_external_id = "<installation-id>";',
    'options.node_external_id = "<node-id>";',
    'options.application_directory = "<directory-of-your-program>";',
    'options.heartbeat_interval = 900;',
    'aftory_collector_start(&options);',
  ];
  const go = [
    'import collector "github.com/patrykj369/aftory/src/CollectorGo"',
    '',
    'collector.Start(collector.Options{',
    '\tEnabled:                true,',
    `\tEndpoint:               "${address}",`,
    '\tInstallationExternalID: "<installation-id>",',
    '\tNodeExternalID:         "<node-id>",',
    '\tHeartbeatInterval:      15 * time.Minute,',
    '})',
  ];
  const rust = [
    'aftory_collector::start(aftory_collector::Options {',
    '    enabled: true,',
    `    endpoint: "${address}".into(),`,
    '    installation_external_id: "<installation-id>".into(),',
    '    node_external_id: "<node-id>".into(),',
    '    heartbeat_interval: Some(Duration::from_secs(900)),',
    '    ..Default::default()',
    '});',
  ];
  const php = [
    'use Aftory\\Collector\\Collector;',
    '',
    'Collector::start([',
    "    'enabled' => true,",
    `    'endpoint' => '${address}',`,
    "    'installationExternalId' => '<installation-id>',",
    "    'nodeExternalId' => '<node-id>',",
    "    'applicationDirectory' => '<directory-of-your-code>',",
    "    'exclude' => ['<directory-your-application-writes-code-to>'],",
    "    'heartbeatInterval' => 900,",
    ']);',
  ];
  const code: Record<CollectorLanguage, string[]> = {
    dotnet: ['dotnet add package Aftory.Collector', '', program, '', ...settings],
    jvm,
    python,
    node,
    native,
    go,
    rust,
    php,
  };
  const method = collectorLanguages.find((l) => l.key === language)?.method;
  return (
    <section className="panel" aria-labelledby="source-collector">
      <div>
        <h2 id="source-collector">{t('collector.title')}</h2>
        <p className="hint">{t('collector.lead')}</p>
      </div>
      <label className="field field--narrow">
        <span>{t('collector.language')}</span>
        <select value={language} onChange={(e) => setLanguage(e.target.value as CollectorLanguage)}>
          {collectorLanguages.map((l) => (
            <option key={l.key} value={l.key}>
              {l.name}
            </option>
          ))}
        </select>
      </label>
      <p className="hint">{t(`collector.code.${language}` as MessageKey)}</p>
      <pre className="command" aria-label={t(`collector.code.${language}` as MessageKey)}>
        {code[language].join('\n')}
      </pre>
      <ul className="change-list">
        <li>
          {t('collector.token')} <span className="mono">AFTORY_COLLECTOR_TOKEN</span>
        </li>
        <li>
          {t('collector.optOut')} <span className="mono">AFTORY_COLLECTOR_DISABLED=true</span>
        </li>
        <li>{t('collector.never')}</li>
        <li>{t('collector.unmapped')}</li>
        {method && (
          <li>
            {t('collector.newMethods')} <span className="mono">{method}</span>
          </li>
        )}
      </ul>
    </section>
  );
}
