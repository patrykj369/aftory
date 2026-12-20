// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import * as alertApi from '../api/alerts';
import type { AlertDetail, AlertPriority, AlertState, DeliveryStatus, SecurityAlert } from '../api/alerts';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import { CustomerNoticeLink } from '../components/CustomerNoticeLink';
import { MetricStrip } from '../components/Metric';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type AlertsClient = Pick<typeof alertApi, 'listAlerts' | 'getAlert' | 'acknowledgeAlert' | 'resolveAlert' | 'getAlertingStatus'>;

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

const priorityTag: Record<AlertPriority, string> = { immediate: 'tag--affected', high: 'tag--review', normal: 'tag--info' };
const stateTag: Record<AlertState, string> = { new: 'tag--affected', acknowledged: 'tag--review', resolved: 'tag--verified' };
const deliveryTag: Record<DeliveryStatus, string> = {
  queued: 'tag--info',
  sent: 'tag--verified',
  retrying: 'tag--review',
  failed: 'tag--affected',
  unavailable: 'tag--unknown',
  deferred: 'tag--info',
  cancelled: 'tag--unknown',
};

/** Delivery errors the server words in English; known ones are shown in the reader's language, codes from gateways as they are. */
const knownErrors: [string, MessageKey][] = [
  ['No confirmed address', 'alerts.error.noAddress'],
  ['not set up on this installation', 'alerts.error.notSetUp'],
  ['no longer a member', 'alerts.error.notMember'],
  ['No longer needed', 'alerts.error.notNeeded'],
];

function deliveryError(text: string, t: (key: MessageKey) => string) {
  const known = knownErrors.find(([part]) => text.includes(part));
  return known ? t(known[1]) : text;
}

function PriorityTag({ alert }: { alert: Pick<SecurityAlert, 'priority' | 'priorityReasons'> }) {
  const { t } = useI18n();
  return (
    <>
      <span className={`tag tag--flush ${priorityTag[alert.priority]}`}>{t(`alerts.priority.${alert.priority}` as MessageKey)}</span>
      {alert.priorityReasons.length > 0 && (
        <span className="hint block">{alert.priorityReasons.map((r) => t(`alerts.reason.${r}` as MessageKey)).join(', ')}</span>
      )}
    </>
  );
}

/**
 * The organisation's security alerts (PSCP-091, docs/69): one per vulnerability and product, from advisory matches.
 * An alert is a call to look, not an assessment; the matches and their releases are in the detail.
 */
export function SecurityAlerts({ tenant, client = alertApi }: { tenant: Membership; client?: AlertsClient }) {
  const { t, formatDateTime } = useI18n();
  const [view, setView] = useState<'open' | 'resolved'>('open');
  const [load, setLoad] = useState<Load<{ items: SecurityAlert[]; total: number }>>({ kind: 'loading' });
  const [status, setStatus] = useState<alertApi.AlertingStatus | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listAlerts(tenant.tenantId, view === 'open' ? ['new', 'acknowledged'] : ['resolved'], controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, view]);

  useEffect(() => {
    const controller = new AbortController();
    client.getAlertingStatus(tenant.tenantId, controller.signal).then(setStatus, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  return (
    <>
      <header className="page-header">
        <h1>{t('alerts.title')}</h1>
        <p className="lead">{t('alerts.lead')}</p>
      </header>

      {status && (
        <section className="panel" aria-labelledby="alerts-open">
          <h2 id="alerts-open" className="visually-hidden">
            {t('alerts.open')}
          </h2>
          <MetricStrip
            label={t('alerts.open')}
            items={[
              { key: 'immediate', label: t('alerts.metric.immediate'), value: status.open.immediate, attention: 'affected' },
              { key: 'high', label: t('alerts.metric.high'), value: status.open.high, attention: 'review' },
              { key: 'normal', label: t('alerts.metric.normal'), value: status.open.normal },
            ]}
          />
          {status.enabledRules === 0 && (
            <p className="hint">
              {t('alerts.noRules')}{' '}
              {hasAnyRole(tenant, 'administrator', 'security-manager') && <Link href="/administration/alert-rules">{t('alerts.rulesLink')}</Link>}
            </p>
          )}
        </section>
      )}

      <section className="panel" aria-labelledby="alerts-list" aria-busy={load.kind === 'loading'}>
        <h2 id="alerts-list">{t(view === 'open' ? 'alerts.open' : 'alerts.resolved')}</h2>
        <div className="actions-row" role="group" aria-label={t('alerts.show')}>
          <button type="button" className="button-quiet" aria-pressed={view === 'open'} onClick={() => setView('open')}>
            {t('alerts.open')}
          </button>
          <button type="button" className="button-quiet" aria-pressed={view === 'resolved'} onClick={() => setView('resolved')}>
            {t('alerts.resolved')}
          </button>
        </div>
        {load.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {load.kind === 'ready' && load.value.items.length === 0 && <p className="hint">{t(view === 'open' ? 'alerts.noneOpen' : 'alerts.noneResolved')}</p>}
        {load.kind === 'ready' && load.value.items.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('alerts.priority')}</th>
                  <th scope="col">{t('alerts.vulnerability')}</th>
                  <th scope="col">{t('alerts.product')}</th>
                  <th scope="col">{t('alerts.scope')}</th>
                  <th scope="col">{t('alerts.state')}</th>
                  <th scope="col">{t('alerts.changed')}</th>
                </tr>
              </thead>
              <tbody>
                {load.value.items.map((a) => (
                  <tr key={a.id}>
                    <td data-label={t('alerts.priority')}>
                      <PriorityTag alert={a} />
                    </td>
                    <td data-label={t('alerts.vulnerability')}>
                      <Link href={`/security-alerts/${a.id}`} className="mono">
                        {a.vulnerabilityId}
                      </Link>
                      {a.advisory.summary && <span className="hint block">{a.advisory.summary}</span>}
                    </td>
                    <td data-label={t('alerts.product')}>
                      <Link href={`/products/${a.productId}`}>{a.productName}</Link>
                    </td>
                    <td data-label={t('alerts.scope')}>
                      {t('alerts.scopeSummary')
                        .replace('{releases}', String(a.releases))
                        .replace('{matched}', String(a.matched))
                        .replace('{candidates}', String(a.candidates))}
                    </td>
                    <td data-label={t('alerts.state')}>
                      <span className={`tag tag--flush ${stateTag[a.state]}`}>{t(`alerts.state.${a.state}` as MessageKey)}</span>
                      {a.ownerName && <span className="hint block">{t('alerts.ownerIs').replace('{name}', a.ownerName)}</span>}
                    </td>
                    <td data-label={t('alerts.changed')}>
                      <time dateTime={a.revisedAt}>{formatDateTime(new Date(a.revisedAt))}</time>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </>
  );
}

/** One alert: why it is this urgent, which releases and components, what people did and who was told on which channel. */
export function SecurityAlertDetail({ tenant, alertId, client = alertApi }: { tenant: Membership; alertId: string; client?: AlertsClient }) {
  const { t, formatDateTime } = useI18n();
  const [load, setLoad] = useState<Load<AlertDetail>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState('');
  const [resolving, setResolving] = useState(false);
  const canRespond = hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');
  const canResolve = hasAnyRole(tenant, 'administrator', 'security-manager');

  useEffect(() => {
    const controller = new AbortController();
    client.getAlert(tenant.tenantId, alertId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, alertId, version]);

  const act = (call: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    call().then(
      () => {
        setBusy(false);
        setResolving(false);
        setNote('');
        setVersion((v) => v + 1);
      },
      (err: unknown) => {
        setBusy(false);
        setError(err instanceof ApiError && err.status === 409 ? t('alerts.conflict') : t('alerts.actionFailed'));
        setVersion((v) => v + 1);
      },
    );
  };

  const resolve = (e: FormEvent) => {
    e.preventDefault();
    if (note.trim() === '') return;
    act(() => client.resolveAlert(tenant.tenantId, alertId, note.trim()));
  };

  if (load.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (load.kind === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );

  const { alert: a, events, deliveries, scope } = load.value;
  const when = (v: string | null) => (v ? formatDateTime(new Date(v)) : '—');

  return (
    <>
      <header className="page-header">
        <p className="hint">
          <Link href="/security-alerts">{t('alerts.title')}</Link>
        </p>
        <h1 className="mono-title">{a.vulnerabilityId}</h1>
        {a.advisory.summary && <p className="lead">{a.advisory.summary}</p>}
      </header>

      <section className="panel" aria-labelledby="alert-facts">
        <h2 id="alert-facts">{t('alerts.facts')}</h2>
        <dl className="facts">
          <div>
            <dt>{t('alerts.priority')}</dt>
            <dd>
              <PriorityTag alert={a} />
            </dd>
          </div>
          <div>
            <dt>{t('alerts.state')}</dt>
            <dd>
              <span className={`tag tag--flush ${stateTag[a.state]}`}>{t(`alerts.state.${a.state}` as MessageKey)}</span>
              {a.ownerName && <span className="hint block">{t('alerts.ownerIs').replace('{name}', a.ownerName)}</span>}
              {a.resolvedReason && <span className="hint block">{t(`alerts.resolvedReason.${a.resolvedReason}` as MessageKey)}</span>}
            </dd>
          </div>
          <div>
            <dt>{t('alerts.product')}</dt>
            <dd>
              <Link href={`/products/${a.productId}`}>{a.productName}</Link>
            </dd>
          </div>
          <div>
            <dt>{t('alerts.advisory')}</dt>
            <dd>
              {a.advisory.url ? (
                <a href={a.advisory.url} target="_blank" rel="noreferrer noopener" className="mono">
                  {a.advisory.identifier}
                </a>
              ) : (
                <span className="mono">{a.advisory.identifier}</span>
              )}
              <span className="hint block">
                {t(`monitoring.severity.${a.advisory.severity}` as MessageKey)}
                {a.advisory.cvssScore !== null && ` · CVSS ${a.advisory.cvssScore.toFixed(1)}`}
                {a.kev && ` · ${t('alerts.inKev')}`}
              </span>
            </dd>
          </div>
          <div>
            <dt>{t('alerts.raised')}</dt>
            <dd>{when(a.raisedAt)}</dd>
          </div>
          <div>
            <dt>{t('alerts.changed')}</dt>
            <dd>
              {when(a.revisedAt)} · {t('alerts.revision').replace('{n}', String(a.revision))}
            </dd>
          </div>
        </dl>
        <p>
          <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(a.vulnerabilityId)}`}>{t('alerts.impact')}</Link>
        </p>
        <p className="hint">{t('alerts.notAssessment')}</p>
        {a.state !== 'resolved' && canRespond && (
          <div className="actions-row">
            {a.state === 'new' && (
              <button type="button" className="button-primary" disabled={busy} onClick={() => act(() => client.acknowledgeAlert(tenant.tenantId, a.id, false))}>
                {t('alerts.acknowledge')}
              </button>
            )}
            <button
              type="button"
              className={a.state === 'new' ? 'button-secondary' : 'button-primary'}
              disabled={busy}
              onClick={() => act(() => client.acknowledgeAlert(tenant.tenantId, a.id, true))}
            >
              {t('alerts.take')}
            </button>
            {canResolve && !resolving && (
              <button type="button" className="button-quiet" disabled={busy} onClick={() => setResolving(true)}>
                {t('alerts.resolve')}
              </button>
            )}
          </div>
        )}
        {resolving && (
          <form className="form" onSubmit={resolve}>
            <label className="field">
              <span>{t('alerts.resolveNote')}</span>
              <textarea rows={3} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} required />
            </label>
            <p className="hint">{t('alerts.resolveHint')}</p>
            <div className="actions-row">
              <button type="submit" className="button-primary" disabled={busy || note.trim() === ''}>
                {t('alerts.resolveConfirm')}
              </button>
              <button type="button" className="button-quiet" onClick={() => setResolving(false)}>
                {t('monitoring.cancel')}
              </button>
            </div>
          </form>
        )}
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
      </section>

      <CustomerNoticeLink tenant={tenant} productId={a.productId} vulnerabilityId={a.vulnerabilityId} />

      <section className="panel" aria-labelledby="alert-scope">
        <h2 id="alert-scope">{t('alerts.scopeTitle')}</h2>
        {scope.length === 0 ? (
          <p className="hint">{t('alerts.noScope')}</p>
        ) : (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('monitoring.release')}</th>
                  <th scope="col">{t('monitoring.component')}</th>
                  <th scope="col">{t('monitoring.state')}</th>
                </tr>
              </thead>
              <tbody>
                {scope.map((s) => (
                  <tr key={s.matchId}>
                    <td data-label={t('monitoring.release')}>
                      <Link href={`/releases/${s.releaseId}`} className="mono">
                        {s.releaseExternalId}
                      </Link>
                    </td>
                    <td data-label={t('monitoring.component')}>
                      <span className="mono">
                        {s.componentName}
                        {s.componentVersion ? `@${s.componentVersion}` : ''}
                      </span>
                    </td>
                    <td data-label={t('monitoring.state')}>{t(`monitoring.state.${s.state}` as MessageKey)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section className="panel" aria-labelledby="alert-deliveries">
        <h2 id="alert-deliveries">{t('alerts.deliveries')}</h2>
        <p className="hint">{t('alerts.deliveriesHint')}</p>
        {deliveries.length === 0 ? (
          <p className="hint">{t('alerts.noDeliveries')}</p>
        ) : (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('alerts.recipient')}</th>
                  <th scope="col">{t('alerts.channel')}</th>
                  <th scope="col">{t('alerts.deliveryStatus')}</th>
                  <th scope="col">{t('alerts.when')}</th>
                </tr>
              </thead>
              <tbody>
                {deliveries.map((d) => (
                  <tr key={d.id}>
                    <td data-label={t('alerts.recipient')}>
                      {d.webhookName ?? d.recipient ?? '—'}
                      <span className="hint block">
                        {t('alerts.revision').replace('{n}', String(d.revision))}
                        {d.stage === 'escalation' && ` · ${t('alerts.escalation')}`}
                        {d.fallbackFor &&
                          ` · ${t('alerts.fallback').replace(
                            '{c}',
                            t(`alerts.channel.${deliveries.find((x) => x.id === d.fallbackFor)?.channel ?? 'email'}` as MessageKey),
                          )}`}
                      </span>
                    </td>
                    <td data-label={t('alerts.channel')}>{t(`alerts.channel.${d.channel}` as MessageKey)}</td>
                    <td data-label={t('alerts.deliveryStatus')}>
                      <span className={`tag tag--flush ${deliveryTag[d.status]}`}>{t(`alerts.delivery.${d.status}` as MessageKey)}</span>
                      {d.lastError && <span className="hint block">{deliveryError(d.lastError, t)}</span>}
                      {d.status === 'deferred' && d.notBefore && <span className="hint block">{t('alerts.until').replace('{time}', when(d.notBefore))}</span>}
                    </td>
                    <td data-label={t('alerts.when')}>{when(d.sentAt ?? d.createdAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <section className="panel" aria-labelledby="alert-history">
        <h2 id="alert-history">{t('alerts.history')}</h2>
        <ol className="history">
          {events.map((e, i) => (
            <li key={`${e.at}-${i}`} className="history__item">
              <div className="history__head">
                <strong>{t(`alerts.event.${e.kind}` as MessageKey)}</strong>
                <time dateTime={e.at} className="hint">
                  {when(e.at)}
                </time>
              </div>
              <p className="hint">
                {t(`alerts.priority.${e.priority}` as MessageKey)} · {t('alerts.releasesN').replace('{n}', String(e.releases))} ·{' '}
                {t('alerts.revision').replace('{n}', String(e.revision))}
              </p>
              {e.note && <p>{e.note}</p>}
            </li>
          ))}
        </ol>
      </section>
    </>
  );
}
