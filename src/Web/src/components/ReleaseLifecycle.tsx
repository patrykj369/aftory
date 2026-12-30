// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { everyPage, largestPage } from '../api/everyPage';
import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { Installation } from '../api/installedBase';
import * as lifecycleApi from '../api/lifecycle';
import type {
  InstallationLifecycle,
  LifecycleReason,
  PolicyChannel,
  PolicyException,
  PolicyView,
  ProductLifecycle,
  ReleaseRef,
  SupportState,
  UpdateState,
  Verdict,
} from '../api/lifecycle';
import { AddForm } from './AddForm';
import { TechnicalDetails } from './TechnicalDetails';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type LifecycleClient = Pick<
  typeof lifecycleApi,
  'getLifecyclePolicy' | 'reviseLifecyclePolicy' | 'getProductLifecycle' | 'getInstallationLifecycle' | 'setInstallationChannel'
> &
  Pick<typeof baseApi, 'listInstallations'>;

const defaultClient: LifecycleClient = { ...lifecycleApi, listInstallations: baseApi.listInstallations };

/** Saving a revision approves it, so only the roles that approve policies may edit (docs/42). */
export const canApprovePolicy = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager');

export const supportTag: Record<SupportState, string> = {
  supported: 'tag tag--flush tag--verified',
  eol: 'tag tag--flush tag--affected',
  unknown: 'tag tag--flush tag--unknown',
};

export const updateTag: Record<UpdateState, string> = {
  current: 'tag tag--flush tag--verified',
  allowed: 'tag tag--flush tag--verified',
  excepted: 'tag tag--flush tag--review',
  update_due: 'tag tag--flush tag--review',
  overdue: 'tag tag--flush tag--affected',
  unknown: 'tag tag--flush tag--unknown',
};

// Reasons that only repeat the state in other words are left out of the cell.
const quiet: LifecycleReason[] = ['recommended_release', 'allowed_release', 'no_support_end_announced'];

/** Value for a datetime-local input, in the browser's time zone. */
const localInput = (iso: string | null) => {
  if (!iso) return '';
  const d = new Date(iso);
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
};
const fromLocal = (value: string) => (value ? new Date(value).toISOString() : null);

/** Support and update state of one release on one channel, with the reasons in words and the dates that decide them. */
export function VerdictCell({ verdict }: { verdict: Verdict }) {
  const { t, formatDateTime } = useI18n();
  const reasons = verdict.reasons.filter((r) => !quiet.includes(r));
  return (
    <div className="verdict">
      <div className="tag-row">
        <span className={supportTag[verdict.supportState]}>{t(`support.state.${verdict.supportState}` as MessageKey)}</span>
        <span className={updateTag[verdict.updateState]}>{t(`support.update.${verdict.updateState}` as MessageKey)}</span>
      </div>
      {verdict.supportUntil && <span className="observation__sub">{t('support.until').replace('{time}', formatDateTime(new Date(verdict.supportUntil)))}</span>}
      {verdict.exceptionUntil && (
        <span className="observation__sub">{t('support.exceptionUntil').replace('{time}', formatDateTime(new Date(verdict.exceptionUntil)))}</span>
      )}
      {reasons.length > 0 && (
        <ul className="observation__reasons">
          {reasons.map((r) => (
            <li key={r}>{t(`support.reason.${r}` as MessageKey)}</li>
          ))}
        </ul>
      )}
    </div>
  );
}

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

/**
 * Product page panel (FR-025/027): the policy in effect, every release on every channel, the revision history and,
 * for an Administrator or Security Manager, the editor that saves (and so approves) a new revision.
 */
export function ProductLifecyclePanel({ tenant, productId, client = defaultClient }: { tenant: Membership; productId: string; client?: LifecycleClient }) {
  const { t, formatDateTime } = useI18n();
  const [policy, setPolicy] = useState<Load<PolicyView>>({ kind: 'loading' });
  const [matrix, setMatrix] = useState<Load<ProductLifecycle>>({ kind: 'loading' });
  const [editing, setEditing] = useState(false);
  const [saved, setSaved] = useState<number | null>(null);
  const [version, setVersion] = useState(0);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    client.getLifecyclePolicy(tenant.tenantId, productId, signal).then(
      (value) => setPolicy({ kind: 'ready', value }),
      () => !signal.aborted && setPolicy({ kind: 'failed' }),
    );
    client.getProductLifecycle(tenant.tenantId, productId, signal).then(
      (value) => setMatrix({ kind: 'ready', value }),
      () => !signal.aborted && setMatrix({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, productId, version]);

  const view = policy.kind === 'ready' ? policy.value : null;
  const inEffect = view?.inEffect ?? null;
  const pending = view?.revisions.filter((r) => !r.inEffect && (inEffect === null || r.revision > inEffect.revision)) ?? [];
  const releases = matrix.kind === 'ready' ? matrix.value.releases.map((r) => r.release) : [];

  return (
    <section className="panel" aria-labelledby="support-title" aria-busy={policy.kind === 'loading' || matrix.kind === 'loading'}>
      <div>
        <h2 id="support-title">{t('support.title')}</h2>
        <p className="hint">{t('support.lead')}</p>
      </div>
      {(policy.kind === 'failed' || matrix.kind === 'failed') && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {view && inEffect === null && <p className="notice">{t('support.noPolicy')}</p>}
      {saved !== null && (
        <p className="notice" role="status">
          {t('support.saved').replace('{revision}', String(saved))}
        </p>
      )}
      {inEffect && (
        <dl className="facts">
          <div>
            <dt>{t('support.revision')}</dt>
            <dd>{inEffect.revision}</dd>
          </div>
          <div>
            <dt>{t('support.effectiveFrom')}</dt>
            <dd>
              <time dateTime={inEffect.effectiveFrom}>{formatDateTime(new Date(inEffect.effectiveFrom))}</time>
            </dd>
          </div>
          <div>
            <dt>{t('support.channels')}</dt>
            <dd>{inEffect.channels.map((c) => (c.isDefault ? `${c.name} (${t('support.default')})` : c.name)).join(', ')}</dd>
          </div>
          <div>
            <dt>{t('support.exceptions')}</dt>
            <dd>{inEffect.exceptions.length}</dd>
          </div>
        </dl>
      )}
      {pending.map((p) => (
        <p key={p.id} className="notice">
          {t('support.pending')
            .replace('{revision}', String(p.revision))
            .replace('{time}', formatDateTime(new Date(p.effectiveFrom)))}
        </p>
      ))}

      {matrix.kind === 'ready' && matrix.value.releases.length === 0 && <p className="hint">{t('product.noReleases')}</p>}
      {matrix.kind === 'ready' && matrix.value.releases.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('release.id')}</th>
                {matrix.value.channels.length === 0 ? (
                  <th scope="col">{t('support.state')}</th>
                ) : (
                  matrix.value.channels.map((c) => (
                    <th scope="col" key={c}>
                      <span className="mono">{c}</span>
                    </th>
                  ))
                )}
              </tr>
            </thead>
            <tbody>
              {matrix.value.releases.map((row) => (
                <tr key={row.release.id}>
                  <th scope="row">
                    <Link href={`/releases/${row.release.id}`} className="mono">
                      {row.release.releaseExternalId}
                    </Link>
                    <span className="observation__sub">{row.release.versionLabel}</span>
                  </th>
                  {row.channels.map((v, n) => (
                    <td key={v.channel ?? n} data-label={v.channel ?? undefined}>
                      <VerdictCell verdict={v} />
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <p className="hint">{t('support.notVulnerability')}</p>

      {canApprovePolicy(tenant) && view && !editing && (
        <div>
          <button type="button" className="button-secondary" onClick={() => setEditing(true)}>
            {t(view.latestRevision === 0 ? 'support.create' : 'support.edit')}
          </button>
        </div>
      )}
      {canApprovePolicy(tenant) && view && editing && (
        <PolicyEditor
          tenant={tenant}
          productId={productId}
          view={view}
          releases={releases}
          client={client}
          onCancel={() => setEditing(false)}
          onSaved={(revision) => {
            setEditing(false);
            setSaved(revision);
            reload();
          }}
        />
      )}

      {view && view.revisions.length > 0 && (
        <details className="revisions">
          <summary>{t('support.history').replace('{count}', String(view.revisions.length))}</summary>
          <ol className="revision-list">
            {view.revisions.map((r) => (
              <li key={r.id}>
                <span className="mono">{t('support.revisionShort').replace('{revision}', String(r.revision))}</span>{' '}
                {r.inEffect ? (
                  <span className="tag tag--verified">{t('support.inEffect')}</span>
                ) : inEffect !== null && r.revision < inEffect.revision ? (
                  <span className="tag">{t('support.superseded')}</span>
                ) : (
                  <span className="tag tag--info">{t('support.scheduled')}</span>
                )}
                <span className="observation__sub">
                  {t('support.revisionFacts')
                    .replace('{from}', formatDateTime(new Date(r.effectiveFrom)))
                    .replace('{saved}', formatDateTime(new Date(r.createdAt)))
                    .replace('{channels}', r.channels.map((c) => c.name).join(', '))}
                </span>
                {r.note && <span className="observation__sub">{r.note}</span>}
              </li>
            ))}
          </ol>
        </details>
      )}
    </section>
  );
}

interface Draft {
  effectiveFrom: string;
  note: string;
  channels: PolicyChannel[];
  exceptions: PolicyException[];
}

const blankChannel = (isDefault: boolean): PolicyChannel => ({
  name: isDefault ? 'stable' : '',
  isDefault,
  releases: [],
  recommendedReleaseId: null,
  allowedReleaseIds: [],
  updateDeadline: null,
});

function PolicyEditor({
  tenant,
  productId,
  view,
  releases,
  client,
  onCancel,
  onSaved,
}: {
  tenant: Membership;
  productId: string;
  view: PolicyView;
  releases: ReleaseRef[];
  client: LifecycleClient;
  onCancel: () => void;
  onSaved: (revision: number) => void;
}) {
  const { t } = useI18n();
  // Start from the newest revision, scheduled or not, so a save never silently drops a planned change.
  const base = view.revisions[0] ?? null;
  const [draft, setDraft] = useState<Draft>(() => ({
    effectiveFrom: '',
    note: '',
    channels: base ? base.channels.map((c) => ({ ...c, releases: [...c.releases], allowedReleaseIds: [...c.allowedReleaseIds] })) : [blankChannel(true)],
    exceptions: base ? base.exceptions.map((e) => ({ ...e })) : [],
  }));
  const [installations, setInstallations] = useState<Installation[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<{ message: string; fields: [string, string[]][] } | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    everyPage((c) => client.listInstallations(tenant.tenantId, { productId, limit: largestPage }, c, controller.signal)).then(
      setInstallations,
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, productId]);

  const label = (id: string) => {
    const r = releases.find((x) => x.id === id);
    return r ? `${r.releaseExternalId} · ${r.versionLabel}` : id;
  };
  const setChannel = (index: number, change: (c: PolicyChannel) => PolicyChannel) =>
    setDraft((d) => ({ ...d, channels: d.channels.map((c, n) => (n === index ? change(c) : c)) }));
  const makeDefault = (index: number) => setDraft((d) => ({ ...d, channels: d.channels.map((c, n) => ({ ...c, isDefault: n === index })) }));
  const toggleRelease = (index: number, id: string, on: boolean) =>
    setChannel(index, (c) => ({
      ...c,
      releases: on ? [...c.releases, { releaseId: id, supportUntil: null }] : c.releases.filter((r) => r.releaseId !== id),
      recommendedReleaseId: !on && c.recommendedReleaseId === id ? null : c.recommendedReleaseId,
      allowedReleaseIds: on ? c.allowedReleaseIds : c.allowedReleaseIds.filter((a) => a !== id),
    }));

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const saved = await client.reviseLifecyclePolicy(tenant.tenantId, productId, view.latestRevision, {
        effectiveFrom: fromLocal(draft.effectiveFrom) ?? undefined,
        channels: draft.channels,
        exceptions: draft.exceptions,
        note: draft.note.trim() || undefined,
      });
      onSaved(saved.revision);
    } catch (err) {
      if (err instanceof ApiError && err.status === 400) setError({ message: t('support.invalid'), fields: Object.entries(err.errors ?? {}) });
      else if (err instanceof ApiError && err.status === 412) setError({ message: t('support.conflict'), fields: [] });
      else setError({ message: t('products.actionFailed'), fields: [] });
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className="form policy-editor" onSubmit={(e) => void submit(e)}>
      <p className="hint">{t('support.editorLead')}</p>
      {draft.channels.map((c, index) => {
        const included = new Set(c.releases.map((r) => r.releaseId));
        return (
          <fieldset key={index} className="policy-channel">
            <legend>{t('support.channelLegend').replace('{n}', String(index + 1))}</legend>
            <div className="form-inline">
              <label className="field">
                <span>{t('support.channelName')}</span>
                <input
                  className="mono"
                  value={c.name}
                  onChange={(e) => setChannel(index, (x) => ({ ...x, name: e.target.value.trim().toLowerCase() }))}
                  maxLength={32}
                  pattern="[a-z][a-z0-9\-]*"
                  required
                />
              </label>
              <label className="check">
                <input type="radio" name="default-channel" checked={c.isDefault} onChange={() => makeDefault(index)} />
                <span>{t('support.defaultChannel')}</span>
              </label>
              {draft.channels.length > 1 && (
                <button type="button" className="button-quiet" onClick={() => setDraft((d) => ({ ...d, channels: d.channels.filter((_, n) => n !== index) }))}>
                  {t('support.removeChannel')}
                </button>
              )}
            </div>
            {releases.length === 0 ? (
              <p className="hint">{t('product.noReleases')}</p>
            ) : (
              <ul className="policy-releases">
                {releases.map((r) => {
                  const entry = c.releases.find((x) => x.releaseId === r.id);
                  return (
                    <li key={r.id} className={entry ? 'policy-release policy-release--on' : 'policy-release'}>
                      <label className="check">
                        <input type="checkbox" checked={!!entry} onChange={(e) => toggleRelease(index, r.id, e.target.checked)} />
                        <span className="mono">{r.releaseExternalId}</span>
                        <span className="hint">{r.versionLabel}</span>
                      </label>
                      {entry && (
                        <div className="form-inline">
                          <label className="field">
                            <span>{t('support.supportUntil')}</span>
                            <input
                              type="datetime-local"
                              value={localInput(entry.supportUntil)}
                              onChange={(e) =>
                                setChannel(index, (x) => ({
                                  ...x,
                                  releases: x.releases.map((y) => (y.releaseId === r.id ? { ...y, supportUntil: fromLocal(e.target.value) } : y)),
                                }))
                              }
                            />
                          </label>
                          <label className="check">
                            <input
                              type="checkbox"
                              checked={c.allowedReleaseIds.includes(r.id)}
                              onChange={(e) =>
                                setChannel(index, (x) => ({
                                  ...x,
                                  allowedReleaseIds: e.target.checked ? [...x.allowedReleaseIds, r.id] : x.allowedReleaseIds.filter((a) => a !== r.id),
                                }))
                              }
                            />
                            <span>{t('support.allowed')}</span>
                          </label>
                        </div>
                      )}
                    </li>
                  );
                })}
              </ul>
            )}
            <div className="form-inline">
              <label className="field">
                <span>{t('support.recommended')}</span>
                <select
                  value={c.recommendedReleaseId ?? ''}
                  onChange={(e) => setChannel(index, (x) => ({ ...x, recommendedReleaseId: e.target.value || null }))}
                >
                  <option value="">{t('support.noRecommended')}</option>
                  {c.releases.map((r) => (
                    <option key={r.releaseId} value={r.releaseId}>
                      {label(r.releaseId)}
                    </option>
                  ))}
                </select>
              </label>
              <label className="field">
                <span>{t('support.deadline')}</span>
                <input
                  type="datetime-local"
                  value={localInput(c.updateDeadline)}
                  disabled={!c.recommendedReleaseId}
                  onChange={(e) => setChannel(index, (x) => ({ ...x, updateDeadline: fromLocal(e.target.value) }))}
                />
              </label>
            </div>
            {included.size === 0 && <p className="hint">{t('support.emptyChannel')}</p>}
          </fieldset>
        );
      })}
      <div>
        <button
          type="button"
          className="button-quiet"
          onClick={() => setDraft((d) => ({ ...d, channels: [...d.channels, blankChannel(d.channels.length === 0)] }))}
        >
          {t('support.addChannel')}
        </button>
      </div>

      <ExceptionsEditor
        exceptions={draft.exceptions}
        installations={installations}
        releases={releases}
        label={label}
        onChange={(exceptions) => setDraft((d) => ({ ...d, exceptions }))}
      />

      <div className="form-inline">
        <label className="field">
          <span>{t('support.effectiveFromField')}</span>
          <input type="datetime-local" value={draft.effectiveFrom} onChange={(e) => setDraft((d) => ({ ...d, effectiveFrom: e.target.value }))} />
        </label>
      </div>
      <label className="field">
        <span>{t('support.note')}</span>
        <textarea rows={2} maxLength={1000} value={draft.note} onChange={(e) => setDraft((d) => ({ ...d, note: e.target.value }))} />
      </label>
      {error && (
        <div className="notice" role="alert">
          <p>{error.message}</p>
          {error.fields.length > 0 && (
            <ul className="field-errors">
              {error.fields.map(([field, messages]) => (
                <li key={field}>
                  <span className="mono">{field}</span>: {messages.join(' ')}
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
      <p className="hint">{t('support.approvalNote')}</p>
      <div className="cell-actions">
        <button type="submit" className="button-primary" disabled={busy}>
          {t('support.save')}
        </button>
        <button type="button" className="button-quiet" onClick={onCancel}>
          {t('members.cancel')}
        </button>
      </div>
    </form>
  );
}

function ExceptionsEditor({
  exceptions,
  installations,
  releases,
  label,
  onChange,
}: {
  exceptions: PolicyException[];
  installations: Installation[];
  releases: ReleaseRef[];
  label: (releaseId: string) => string;
  onChange: (next: PolicyException[]) => void;
}) {
  const { t, formatDateTime } = useI18n();
  const [installationId, setInstallationId] = useState('');
  const [releaseId, setReleaseId] = useState('');
  const [until, setUntil] = useState('');
  const [reason, setReason] = useState('');
  const name = (id: string) => installations.find((i) => i.id === id)?.externalId ?? id;

  const add = () => {
    const at = fromLocal(until);
    if (!installationId || !releaseId || !at || !reason.trim()) return;
    onChange([...exceptions, { installationId, releaseId, until: at, reason: reason.trim() }]);
    setInstallationId('');
    setReleaseId('');
    setUntil('');
    setReason('');
  };

  return (
    <fieldset className="policy-channel">
      <legend>{t('support.exceptions')}</legend>
      <p className="hint">{t('support.exceptionsLead')}</p>
      {exceptions.length > 0 && (
        <ul className="policy-exceptions">
          {exceptions.map((e, n) => (
            <li key={`${e.installationId}-${e.releaseId}`}>
              <span className="mono">{name(e.installationId)}</span> · <span className="mono">{label(e.releaseId)}</span>
              <span className="observation__sub">
                {t('support.exceptionUntil').replace('{time}', formatDateTime(new Date(e.until)))} · {e.reason}
              </span>
              <button type="button" className="button-quiet" onClick={() => onChange(exceptions.filter((_, k) => k !== n))}>
                {t('support.removeException')}
              </button>
            </li>
          ))}
        </ul>
      )}
      <div className="form-inline">
        <label className="field">
          <span>{t('base.installation')}</span>
          <select value={installationId} onChange={(e) => setInstallationId(e.target.value)}>
            <option value="">—</option>
            {installations.map((i) => (
              <option key={i.id} value={i.id}>
                {i.externalId}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('release.id')}</span>
          <select value={releaseId} onChange={(e) => setReleaseId(e.target.value)}>
            <option value="">—</option>
            {releases.map((r) => (
              <option key={r.id} value={r.id}>
                {r.releaseExternalId} · {r.versionLabel}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('support.exceptionUntilField')}</span>
          <input type="datetime-local" value={until} onChange={(e) => setUntil(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('support.exceptionReason')}</span>
          <input value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
        </label>
        <button type="button" className="button-secondary" onClick={add} disabled={!installationId || !releaseId || !until || !reason.trim()}>
          {t('support.addException')}
        </button>
      </div>
    </fieldset>
  );
}

/**
 * Installation page panel (FR-027): the release each node in scope verifiably runs, judged on the installation's channel.
 * A node without a verified observation stays unknown; the summary never hides a known problem behind it.
 */
export function InstallationLifecyclePanel({
  tenant,
  installationId,
  editable,
  client = defaultClient,
}: {
  tenant: Membership;
  installationId: string;
  editable: boolean;
  client?: LifecycleClient;
}) {
  const { t } = useI18n();
  const [state, setState] = useState<Load<InstallationLifecycle>>({ kind: 'loading' });
  const [channel, setChannel] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [version, setVersion] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    client.getInstallationLifecycle(tenant.tenantId, installationId, controller.signal).then(
      (value) => {
        setState({ kind: 'ready', value });
        setChannel(value.channel ?? '');
      },
      () => !controller.signal.aborted && setState({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, installationId, version]);

  const save = async (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await client.setInstallationChannel(tenant.tenantId, installationId, channel.trim());
      setVersion((v) => v + 1);
    } catch (err) {
      setError(err instanceof ApiError && err.status === 400 ? t('support.channelInvalid') : t('products.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="panel" aria-labelledby="installation-support-title" aria-busy={state.kind === 'loading'}>
      <div className="panel-head">
        <h2 id="installation-support-title">{t('support.title')}</h2>
        {state.kind === 'ready' && (
          <span className="tag-row">
            <span className={supportTag[state.value.supportState]}>{t(`support.state.${state.value.supportState}` as MessageKey)}</span>
            <span className={updateTag[state.value.updateState]}>{t(`support.update.${state.value.updateState}` as MessageKey)}</span>
          </span>
        )}
      </div>
      {state.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {state.kind === 'ready' && (
        <>
          <dl className="facts">
            <div>
              <dt>{t('support.channel')}</dt>
              <dd className={state.value.channel ? 'mono' : undefined}>{state.value.channel ?? t('support.defaultChannelValue')}</dd>
            </div>
          </dl>
          {state.value.nodes.length === 0 ? (
            <p className="hint">{t('support.noNodes')}</p>
          ) : (
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('base.node')}</th>
                    <th scope="col">{t('support.runs')}</th>
                    <th scope="col">{t('support.state')}</th>
                  </tr>
                </thead>
                <tbody>
                  {state.value.nodes.map((n) => (
                    <tr key={n.nodeId}>
                      <td className="mono">{n.nodeExternalId}</td>
                      <td data-label={t('support.runs')}>
                        {n.release ? (
                          <span className="mono">
                            {n.release.releaseExternalId} · {n.release.versionLabel}
                          </span>
                        ) : (
                          <span className="hint">{t(`nodeEvidence.state.${n.evidenceState}` as MessageKey)}</span>
                        )}
                      </td>
                      <td>
                        <VerdictCell verdict={n.verdict} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {editable && (
            <AddForm label={t('support.changeChannel')}>
              <form className="form-inline" onSubmit={(e) => void save(e)}>
                <label className="field">
                  <span>{t('support.channel')}</span>
                  <input
                    className="mono"
                    value={channel}
                    onChange={(e) => setChannel(e.target.value)}
                    maxLength={32}
                    placeholder={t('support.defaultChannelValue')}
                  />
                </label>
                <button type="submit" className="button-secondary" disabled={busy || channel.trim() === (state.value.channel ?? '')}>
                  {t('support.setChannel')}
                </button>
              </form>
            </AddForm>
          )}
          <TechnicalDetails items={[{ label: t('support.revision'), value: state.value.policyRevision ?? t('support.noRevision') }]} />
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
        </>
      )}
    </section>
  );
}
