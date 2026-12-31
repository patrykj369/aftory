// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { Fragment, useEffect, useState } from 'react';
import { listAudit as listAuditApi, type AuditEvent, type Member, type Membership } from '../api/identity';
import { listMembers as listMembersApi } from '../api/identity';
import { auditActions, auditObjects } from '../i18n/auditWords';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

type State = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; items: AuditEvent[]; next: string | null; loadingMore: boolean };

const pages: Record<string, string> = {
  product: '/products',
  release: '/releases',
  customer: '/customers',
  installation: '/installations',
  source: '/integrations/sources',
  campaign: '/campaigns',
  customer_notice: '/customer-notices',
  customer_scan: '/customer-scans',
  public_advisory: '/public-advisories',
  cra_case: '/cra',
  security_alert: '/security-alerts',
  vulnerability_report: '/vulnerability-reports',
  known_issue: '/known-issues',
  upgrade_plan: '/upgrade-plans',
};

/** The stored details as they are: identifiers and plain values, never translated or interpreted. */
const plain = (value: unknown): string => (typeof value === 'string' ? value : JSON.stringify(value));

/** Read-only audit trail of the organisation (FR-004). Nothing here can change history. */
export function Audit({
  tenant,
  listAudit = listAuditApi,
  listMembers = listMembersApi,
}: {
  tenant: Membership;
  listAudit?: typeof listAuditApi;
  listMembers?: typeof listMembersApi;
}) {
  const { t, locale, formatExact } = useI18n();
  const [state, setState] = useState<State>({ kind: 'loading' });
  const [names, setNames] = useState<Map<string, string>>(new Map());

  useEffect(() => {
    const controller = new AbortController();
    listAudit(tenant.tenantId, null, controller.signal).then(
      (page) => setState({ kind: 'ready', items: page.items, next: page.page.nextCursor, loadingMore: false }),
      () => !controller.signal.aborted && setState({ kind: 'failed' }),
    );
    // Names make the trail readable; without them the trail still shows ids.
    listMembers(tenant.tenantId, controller.signal).then(
      (members: Member[]) => setNames(new Map(members.map((m) => [m.userId, m.displayName ?? m.email ?? m.userId]))),
      () => undefined,
    );
    return () => controller.abort();
  }, [tenant.tenantId, listAudit, listMembers]);

  const more = () => {
    if (state.kind !== 'ready' || !state.next) return;
    setState({ ...state, loadingMore: true });
    listAudit(tenant.tenantId, state.next).then(
      (page) => setState({ kind: 'ready', items: [...state.items, ...page.items], next: page.page.nextCursor, loadingMore: false }),
      () => setState({ ...state, loadingMore: false }),
    );
  };

  const actor = (e: AuditEvent) =>
    e.actorType === 'user' && e.actorId
      ? (names.get(e.actorId) ?? e.actorId)
      : `${t(`audit.actor.${e.actorType}` as MessageKey)}${e.actorName ? `: ${e.actorName}` : ''}`;

  const object = (e: AuditEvent) => {
    if (!e.objectType) return '—';
    const kind = auditObjects[e.objectType]?.[locale] ?? e.objectType;
    const person = (e.objectType === 'membership' || e.objectType === 'user') && e.objectId ? names.get(e.objectId) : undefined;
    // A refused request has no object of its own: its address says what was tried.
    const name = e.objectName ?? person ?? (e.objectType === 'endpoint' ? e.objectId : null);
    if (!name) return kind;
    const page = e.objectPage && pages[e.objectPage.type];
    return (
      <>
        {page ? <Link href={`${page}/${e.objectPage?.id}`}>{name}</Link> : <span className={e.objectType === 'endpoint' ? 'mono' : undefined}>{name}</span>}
        <span className="observation__sub hint">{kind}</span>
      </>
    );
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('audit.title')}</h1>
        <p className="lead">{t('audit.lead')}</p>
      </header>
      <section className="panel" aria-labelledby="audit-title" aria-busy={state.kind === 'loading'}>
        <h2 id="audit-title">
          {tenant.name} · {t('audit.title')}
        </h2>
        {state.kind === 'loading' && <p className="hint">{t('audit.loading')}</p>}
        {state.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('audit.failed')}
          </p>
        )}
        {state.kind === 'ready' && state.items.length === 0 && <p className="hint">{t('audit.empty')}</p>}
        {state.kind === 'ready' && state.items.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('audit.when')}</th>
                  <th scope="col">{t('audit.who')}</th>
                  <th scope="col">{t('audit.action')}</th>
                  <th scope="col">{t('audit.object')}</th>
                  <th scope="col">{t('audit.outcome')}</th>
                </tr>
              </thead>
              <tbody>
                {state.items.map((e) => (
                  <tr key={e.id}>
                    <td data-label={t('audit.when')}>
                      <time dateTime={e.occurredAt}>{formatExact(new Date(e.occurredAt))}</time>
                    </td>
                    <td data-label={t('audit.who')}>{actor(e)}</td>
                    <td data-label={t('audit.action')}>
                      {auditActions[e.action]?.[locale] ?? <span className="mono">{e.action}</span>}
                      <details className="audit-details">
                        <summary>{t('audit.details')}</summary>
                        <dl className="mono">
                          <dt>{t('audit.code')}</dt>
                          <dd>{e.action}</dd>
                          {e.objectType && (
                            <>
                              <dt>{t('audit.object')}</dt>
                              <dd>
                                {e.objectType} {e.objectId}
                              </dd>
                            </>
                          )}
                          {Object.entries(e.details ?? {}).map(([key, value]) => (
                            <Fragment key={key}>
                              <dt>{key}</dt>
                              <dd>{plain(value)}</dd>
                            </Fragment>
                          ))}
                          {e.correlationId && (
                            <>
                              <dt>{t('audit.correlation')}</dt>
                              <dd>{e.correlationId}</dd>
                            </>
                          )}
                        </dl>
                      </details>
                    </td>
                    <td data-label={t('audit.object')}>{object(e)}</td>
                    <td data-label={t('audit.outcome')}>
                      <span className={`status ${e.outcome === 'succeeded' ? 'status-ok' : 'status-review'}`}>
                        {t(`audit.outcome.${e.outcome}` as MessageKey)}
                      </span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {state.kind === 'ready' && state.next && (
          <div>
            <button type="button" className="button-secondary" onClick={more} disabled={state.loadingMore}>
              {t('audit.more')}
            </button>
          </div>
        )}
      </section>
    </>
  );
}
