// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import { listAudit as listAuditApi, type AuditEvent, type Member, type Membership } from '../api/identity';
import { listMembers as listMembersApi } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

type State = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; items: AuditEvent[]; next: string | null; loadingMore: boolean };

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
  const { t, formatDateTime } = useI18n();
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
    e.actorType === 'user' && e.actorId ? (names.get(e.actorId) ?? e.actorId) : t(`audit.actor.${e.actorType}` as MessageKey) || e.actorType;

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
            <table className="table">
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
                    <td>
                      <time dateTime={e.occurredAt}>{formatDateTime(new Date(e.occurredAt))}</time>
                    </td>
                    <td>{actor(e)}</td>
                    <td className="mono">{e.action}</td>
                    <td className="mono">{e.objectType ? `${e.objectType} ${e.objectId ?? ''}` : '—'}</td>
                    <td>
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
