// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useShown } from '../components/ShowMore';
import { useEffect, useState, type FormEvent } from 'react';
import * as alertApi from '../api/alerts';
import { nobodyLeft } from '../api/alerts';
import type { AlertDetail, AlertFacts, AlertPriority, AlertState, DeliveryStatus, SecurityAlert } from '../api/alerts';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as impactApi from '../api/impact';
import * as teamsApi from '../api/teams';
import type { Team } from '../api/teams';
import { assessmentTag } from '../components/AssessmentsPanel';
import { DeadlineNote, DeadlineTrack, nextDeadline } from '../components/AlertDeadlines';
import { AiAssist, AnswerList, type AiAssistClient } from '../components/AiAssist';
import { CustomerNoticeLink } from '../components/CustomerNoticeLink';
import { LinkedIdentifiers } from '../components/LinkedIdentifiers';
import { AlertLibraryUse } from '../components/LibraryUse';
import { FilterNote, FilterSelect, ListTools, SearchField, SortSelect } from '../components/ListTools';
import { holds, sorted } from '../components/listOrder';
import { MetricStrip } from '../components/Metric';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, useFilters } from '../router';
import { hasAnyRole, isLimited } from '../session/SessionProvider';
import { canEditRegistry } from './Products';

export type AlertsClient = Pick<typeof alertApi, 'listAlerts' | 'getAlert' | 'acknowledgeAlert' | 'resolveAlert' | 'getAlertingStatus'>;

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

const priorityTag: Record<AlertPriority, string> = { immediate: 'tag--affected', high: 'tag--review', normal: 'tag--info' };
const stateTag: Record<AlertState, string> = { new: 'tag--info', acknowledged: 'tag--review', resolved: 'tag--verified' };
const deliveryTag: Record<DeliveryStatus, string> = {
  outside_products: '',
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

/** How many customers it is about: the first thing that decides whether to hurry. */
function Customers({ alert }: { alert: Pick<SecurityAlert, 'customers'> }) {
  const { t, tn } = useI18n();
  const c = alert.customers;
  if (!c) return <>—</>;
  if (c.total === 0) return <span className="hint">{t('alerts.customers.nobody')}</span>;
  return (
    <>
      {c.affected > 0 && <strong className="block">{tn('alerts.customers.affected', c.affected)}</strong>}
      {c.undecided > 0 && <span className="block">{tn('alerts.customers.undecided', c.undecided)}</span>}
      {nobodyLeft(alert) && <span className="block">{t('alerts.customers.none')}</span>}
      <span className="hint block">{tn('alerts.customers.of', c.total)}</span>
    </>
  );
}

/** What was matched, without the parts that are zero. */
function scopeText(
  a: Pick<SecurityAlert, 'releases' | 'matched' | 'candidates'>,
  t: (key: MessageKey) => string,
  tn: (key: 'alerts.releasesOf', n: number) => string,
) {
  return [
    tn('alerts.releasesOf', a.releases),
    ...(a.matched > 0 ? [t('alerts.matchedN').replace('{n}', String(a.matched))] : []),
    ...(a.candidates > 0 ? [t('alerts.candidatesN').replace('{n}', String(a.candidates))] : []),
  ].join(' · ');
}

/**
 * The organisation's security alerts (PSCP-091, docs/69): one per vulnerability and product, from advisory matches.
 * An alert is a call to look, not an assessment; the matches and their releases are in the detail.
 */
export function SecurityAlerts({ tenant, client = alertApi }: { tenant: Membership; client?: AlertsClient }) {
  const { t, tn, formatDateTime } = useI18n();
  const [filters, setFilters] = useFilters(['view', 'priority', 'productId', 'team', 'owner', 'due', 'q', 'sort', 'desc'] as const);
  const view = filters.view === 'resolved' ? 'resolved' : 'open';
  const { priority, productId, team, owner, due, q = '' } = filters;
  const desc = filters.desc === 'true';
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

  const all = load.kind === 'ready' ? load.value.items : [];
  const measured = all.some((a) => a.deadlines.length > 0);
  const late = all.filter((a) => nextDeadline(a)?.state === 'missed').length;
  const items = sorted(
    all.filter(
      (a) =>
        holds(q, a.vulnerabilityId, ...a.advisory.aliases, a.advisory.summary, a.productName, a.ownerName, a.teamName) &&
        (!priority || a.priority === priority) &&
        (!productId || a.productId === productId) &&
        (!team || a.teamId === team) &&
        (!due || nextDeadline(a)?.state === due) &&
        (!owner || (owner === 'none' ? !a.ownerId : a.ownerId === owner)),
    ),
    {
      due: (a: SecurityAlert) => nextDeadline(a)?.dueAt ?? '9999',
      changed: (a: SecurityAlert) => -new Date(a.revisedAt).getTime(),
      vulnerability: (a: SecurityAlert) => a.vulnerabilityId,
      product: (a: SecurityAlert) => a.productName,
    }[filters.sort ?? ''],
    desc,
  );
  const { shown, more } = useShown(items, JSON.stringify(filters));

  return (
    <>
      <header className="page-header">
        <h1>{t('alerts.title')}</h1>
        <p className="lead">{t('alerts.lead')}</p>
      </header>

      {status && (
        <div className="panel">
          <MetricStrip
            label={t('alerts.open')}
            items={[
              {
                key: 'immediate',
                label: t('alerts.metric.immediate'),
                value: status.open.immediate,
                attention: 'affected',
                href: '/security-alerts?priority=immediate',
              },
              { key: 'high', label: t('alerts.metric.high'), value: status.open.high, attention: 'review', href: '/security-alerts?priority=high' },
              { key: 'normal', label: t('alerts.metric.normal'), value: status.open.normal, href: '/security-alerts?priority=normal' },
              ...(measured && view === 'open'
                ? [{ key: 'late', label: t('alerts.metric.late'), value: late, attention: 'affected' as const, href: '/security-alerts?due=missed' }]
                : []),
            ]}
          />
          {status.enabledRules === 0 && (
            <p className="hint">
              {t('alerts.noRules')}{' '}
              {hasAnyRole(tenant, 'administrator', 'security-manager') && !isLimited(tenant) && (
                <Link href="/administration/alert-rules">{t('alerts.rulesLink')}</Link>
              )}
            </p>
          )}
        </div>
      )}

      <section className="panel" aria-labelledby="alerts-list" aria-busy={load.kind === 'loading'}>
        <h2 id="alerts-list">{t(view === 'open' ? 'alerts.open' : 'alerts.resolved')}</h2>
        <div className="segmented" role="group" aria-label={t('alerts.show')}>
          <button type="button" className="segmented__option" aria-pressed={view === 'open'} onClick={() => setFilters({ view: '' })}>
            {t('alerts.open')}
          </button>
          <button type="button" className="segmented__option" aria-pressed={view === 'resolved'} onClick={() => setFilters({ view: 'resolved' })}>
            {t('alerts.resolved')}
          </button>
        </div>
        {load.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {all.length > 0 && (
          <ListTools>
            <SearchField label={t('alerts.search')} value={q} onChange={(value) => setFilters({ q: value })} />
            <FilterSelect
              label={t('alerts.priority')}
              all={t('alerts.allPriorities')}
              value={priority ?? ''}
              options={(['immediate', 'high', 'normal'] as const).map((p) => ({ value: p, label: t(`alerts.priority.${p}` as MessageKey) }))}
              onChange={(value) => setFilters({ priority: value })}
            />
            <FilterSelect
              label={t('alerts.product')}
              all={t('dash.allProducts')}
              value={productId ?? ''}
              options={[...new Map(all.map((a) => [a.productId, a.productName]))].map(([value, label]) => ({ value, label }))}
              onChange={(value) => setFilters({ productId: value })}
            />
            {all.some((a) => a.teamId) && (
              <FilterSelect
                label={t('alerts.team')}
                all={t('alerts.allTeams')}
                value={team ?? ''}
                options={[...new Map(all.flatMap((a) => (a.teamId ? [[a.teamId, a.teamName ?? '—'] as const] : [])))].map(([value, label]) => ({
                  value,
                  label,
                }))}
                onChange={(value) => setFilters({ team: value })}
              />
            )}
            <FilterSelect
              label={t('alerts.owner')}
              all={t('alerts.allOwners')}
              value={owner ?? ''}
              options={[
                { value: 'none', label: t('alerts.withoutOwner') },
                ...[...new Map(all.flatMap((a) => (a.ownerId && a.ownerName ? [[a.ownerId, a.ownerName] as const] : [])))].map(([value, label]) => ({
                  value,
                  label,
                })),
              ]}
              onChange={(value) => setFilters({ owner: value })}
            />
            {measured && (
              <FilterSelect
                label={t('deadlines.filter')}
                all={t('deadlines.all')}
                value={due ?? ''}
                options={(['missed', 'near', 'on_time'] as const).map((s) => ({ value: s, label: t(`deadlines.state.${s}`) }))}
                onChange={(value) => setFilters({ due: value })}
              />
            )}
            <SortSelect
              value={filters.sort ?? 'priority'}
              desc={desc}
              options={(['priority', ...(measured ? (['due'] as const) : []), 'changed', 'vulnerability', 'product'] as const).map((s) => ({
                value: s,
                label: t(`alerts.sort.${s}` as MessageKey),
              }))}
              onChange={(sort, reverse) => setFilters({ sort: sort === 'priority' ? '' : sort, desc: reverse ? 'true' : '' })}
            />
          </ListTools>
        )}
        <FilterNote
          shown={items.length}
          all={all.length}
          active={Boolean(q || priority || productId || team || owner || due)}
          onClear={() => setFilters({ q: '', priority: '', productId: '', team: '', owner: '', due: '' })}
        />
        {load.kind === 'ready' && load.value.total > all.length && <p className="notice">{t('alerts.cut').replace('{count}', String(all.length))}</p>}
        {load.kind === 'ready' && items.length === 0 && (
          <p className="hint">{t(all.length > 0 ? 'list.none' : view === 'open' ? 'alerts.noneOpen' : 'alerts.noneResolved')}</p>
        )}
        {items.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('alerts.priority')}</th>
                  <th scope="col">{t('alerts.vulnerability')}</th>
                  <th scope="col">{t('alerts.customers')}</th>
                  <th scope="col">{t('alerts.product')}</th>
                  <th scope="col">{t('alerts.state')}</th>
                  {measured && <th scope="col">{t('deadlines.filter')}</th>}
                </tr>
              </thead>
              <tbody>
                {shown.map((a) => (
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
                    <td className="cell-count" data-label={t('alerts.customers')}>
                      <Customers alert={a} />
                    </td>
                    <td data-label={t('alerts.product')}>
                      <Link href={`/products/${a.productId}`}>{a.productName}</Link>
                      <span className="hint block">{scopeText(a, t, tn)}</span>
                    </td>
                    <td data-label={t('alerts.state')}>
                      <span className={`tag tag--flush ${stateTag[a.state]}`}>{t(`alerts.state.${a.state}` as MessageKey)}</span>
                      {a.teamName && <span className="hint block">{a.teamName}</span>}
                      {a.ownerName && <span className="hint block">{t('alerts.ownerIs').replace('{name}', a.ownerName)}</span>}
                      <span className="hint block">
                        {t('alerts.changed')} <time dateTime={a.revisedAt}>{formatDateTime(new Date(a.revisedAt))}</time>
                      </span>
                    </td>
                    {measured && (
                      <td className="cell-line" data-label={t('deadlines.filter')}>
                        <DeadlineNote alert={a} />
                      </td>
                    )}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {more}
      </section>
    </>
  );
}

/** One alert: why it is this urgent, which releases and components, what people did and who was told on which channel. */
export function SecurityAlertDetail({
  tenant,
  alertId,
  client = alertApi,
  impact = impactApi,
  handOverClient,
  aiClient,
  aiPollMs,
}: {
  tenant: Membership;
  alertId: string;
  client?: AlertsClient;
  impact?: Pick<typeof impactApi, 'listExposures'>;
  handOverClient?: HandOverClient;
  aiClient?: AiAssistClient;
  aiPollMs?: number;
}) {
  const { t, tn, formatDateTime, locale } = useI18n();
  const [load, setLoad] = useState<Load<AlertDetail>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState('');
  const [resolving, setResolving] = useState(false);
  const [handing, setHanding] = useState(false);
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

  const { alert: a, events, deliveries, scope, facts, linked, upcoming = [] } = load.value;
  const when = (v: string | null) => (v ? formatDateTime(new Date(v)) : '—');
  const trouble = deliveries.filter((d) => d.status === 'failed' || d.status === 'unavailable').length;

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
          {a.customers && (
            <div>
              <dt>{t('alerts.customers')}</dt>
              <dd>
                <Customers alert={a} />
                {!nobodyLeft(a) && (
                  <span className="hint block">
                    <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(a.vulnerabilityId)}`}>{t('alerts.customers.show')}</Link>
                  </span>
                )}
              </dd>
            </div>
          )}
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
            <dt>{t('alerts.team')}</dt>
            <dd>
              {a.teamName ?? t('alerts.noTeam')}
              {!a.teamName && (
                <span className="hint block">
                  <Link href="/teams">{t('nav.teams')}</Link>
                </span>
              )}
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
        {a.deadlines.length > 0 && <DeadlineTrack deadlines={a.deadlines} />}
        <AlertLibraryUse key={a.revision} tenant={tenant} vulnerabilityId={a.vulnerabilityId} productId={a.productId} client={impact} />
        <p>
          <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(a.vulnerabilityId)}`}>{t('alerts.impact')}</Link>
        </p>
        {a.state !== 'resolved' && nobodyLeft(a) && (
          <div className="notice notice--calm notice--action">
            <p>{t(a.customers?.total === 0 ? 'alerts.nobodyUses' : 'alerts.nobodyLeft')}</p>
            {canResolve && !resolving && (
              <button
                type="button"
                className="button-secondary"
                disabled={busy}
                onClick={() => {
                  setNote(t(a.customers?.total === 0 ? 'alerts.nobodyUsesNote' : 'alerts.nobodyLeftNote'));
                  setResolving(true);
                }}
              >
                {t('alerts.nobodyLeftClose')}
              </button>
            )}
          </div>
        )}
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
            {!handing && (
              <button type="button" className="button-quiet" disabled={busy} onClick={() => setHanding(true)}>
                {t('alerts.handOver')}
              </button>
            )}
            {canResolve && !resolving && (
              <button type="button" className="button-quiet" disabled={busy} onClick={() => setResolving(true)}>
                {t('alerts.resolve')}
              </button>
            )}
          </div>
        )}
        {handing && (
          <HandOver
            tenant={tenant}
            alert={a}
            client={handOverClient}
            onCancel={() => setHanding(false)}
            onDone={() => {
              setHanding(false);
              setVersion((v) => v + 1);
            }}
          />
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

      {upcoming.length > 0 && (
        <section className="panel" aria-labelledby="alert-upcoming">
          <h2 id="alert-upcoming">{t('alerts.upcoming')}</h2>
          <ol className="ladder">
            {upcoming.map((u) => (
              <li key={`${u.rule}-${u.step}`}>
                <time dateTime={u.at}>{when(u.at)}</time>
                <strong>{u.people.join(', ') || t('alerts.upcomingNobody')}</strong>
                <span className="hint">
                  {u.rule} · {t('alerts.step').replace('{n}', String(u.step))}
                </span>
              </li>
            ))}
          </ol>
        </section>
      )}

      <ReleasesPanel alert={a} scope={scope} canAssess={canEditRegistry(tenant)} />

      <SourcesPanel facts={facts} linked={linked} />

      <AiAssist
        tenant={tenant}
        feature="alert_explain"
        refs={{ alertId: a.id }}
        language={locale}
        title={t('alerts.explain')}
        lead={t('alerts.explain.lead')}
        runLabel={t('alerts.explain.run')}
        client={aiClient}
        pollMs={aiPollMs}
      >
        {(detail) => <Explanation result={detail.result ?? {}} />}
      </AiAssist>

      <CustomerNoticeLink
        tenant={tenant}
        productId={a.productId}
        subject={{ kind: 'vulnerability', id: a.vulnerabilityId, identifier: a.vulnerabilityId, title: null }}
      />

      <section className="panel" aria-labelledby="alert-deliveries">
        <h2 id="alert-deliveries">{t('alerts.deliveries')}</h2>
        <p className="hint">{t('alerts.deliveriesHint')}</p>
        {deliveries.length === 0 ? (
          <p className="hint">{t('alerts.noDeliveries')}</p>
        ) : (
          <details className="details">
            <summary>
              {tn('alerts.deliveriesN', deliveries.length)}
              {trouble > 0 && <span className="late"> · {t('alerts.deliveriesFailed').replace('{n}', String(trouble))}</span>}
            </summary>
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
                          {stageText(d.stage, t)}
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
          </details>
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
                {e.kind === 'handed_over' && e.teamName ? ` · ${e.teamName}` : ''}
                {e.deadline ? ` · ${t(`deadlines.${e.deadline}`)}` : ''}
                {e.step ? ` · ${t('alerts.step').replace('{n}', String(e.step))}` : ''}
              </p>
              {e.note && <p>{e.kind === 'handed_over' && !e.actor ? t('alerts.byFlow').replace('{name}', e.note) : e.note}</p>}
            </li>
          ))}
        </ol>
      </section>
    </>
  );
}

/** Why somebody was told again: a step of the escalation, or a deadline. */
function stageText(stage: string, t: (key: MessageKey) => string): string {
  const [kind, detail] = stage.split('_');
  if (kind === 'escalation') return ` · ${t('alerts.escalation')}, ${t('alerts.step').replace('{n}', detail ?? '1')}`;
  if (kind === 'flow') return ` · ${t('alerts.flow')}`;
  if (kind === 'near' || kind === 'missed') return ` · ${t(`alerts.event.deadline_${kind}`)}, ${t(`deadlines.${detail}` as MessageKey)}`;
  return '';
}

export type HandOverClient = Pick<typeof teamsApi, 'listTeams'> & Pick<typeof alertApi, 'handOverAlert'>;
const defaultHandOver: HandOverClient = { listTeams: teamsApi.listTeams, handOverAlert: alertApi.handOverAlert };

/** Gives the alert to another team with the reason; their person on call hears about it (PSCP-147, docs/101 §4). */
function HandOver({
  tenant,
  alert,
  client = defaultHandOver,
  onDone,
  onCancel,
}: {
  tenant: Membership;
  alert: SecurityAlert;
  client?: HandOverClient;
  onDone: () => void;
  onCancel: () => void;
}) {
  const { t } = useI18n();
  const [teams, setTeams] = useState<Team[] | null>(null);
  const [teamId, setTeamId] = useState('');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState<MessageKey | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listTeams(tenant.tenantId, controller.signal).then(
      (list) => setTeams(list.items.filter((x) => x.id !== alert.teamId)),
      () => !controller.signal.aborted && setFailed('product.failed'),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, alert.teamId]);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setFailed(null);
    client.handOverAlert(tenant.tenantId, alert.id, teamId, note.trim()).then(onDone, (err: unknown) => {
      setBusy(false);
      setFailed(err instanceof ApiError && err.status === 409 ? 'alerts.conflict' : 'alerts.actionFailed');
    });
  };
  const next = teams?.find((x) => x.id === teamId);

  if (teams?.length === 0)
    return (
      <p className="hint">
        {t('alerts.noOtherTeam')} <Link href="/teams">{t('nav.teams')}</Link>
      </p>
    );
  return (
    <form className="form" onSubmit={submit}>
      <label className="field field--narrow">
        <span>{t('alerts.handOverTo')}</span>
        <select value={teamId} onChange={(e) => setTeamId(e.target.value)} required>
          <option value="">{t('teams.choose')}</option>
          {(teams ?? []).map((x) => (
            <option key={x.id} value={x.id}>
              {x.name}
            </option>
          ))}
        </select>
      </label>
      {next && (
        <p className="hint">
          {next.shifts[0] ? t('alerts.handOverReaches').replace('{name}', next.shifts[0].person.name ?? '—') : t('alerts.handOverReachesTeam')}
        </p>
      )}
      <label className="field">
        <span>{t('alerts.handOverNote')}</span>
        <textarea rows={3} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} required />
      </label>
      <div className="actions-row">
        <button type="submit" className="button-primary" disabled={busy || !teamId || note.trim() === ''}>
          {t('alerts.handOver')}
        </button>
        <button type="button" className="button-quiet" onClick={onCancel}>
          {t('monitoring.cancel')}
        </button>
      </div>
      {failed && (
        <p className="notice" role="alert">
          {t(failed)}
        </p>
      )}
    </form>
  );
}

/** The matched releases with what a person decided about each: this is where the alert's work is done, one release at a time. */
function ReleasesPanel({ alert, scope, canAssess }: { alert: AlertDetail['alert']; scope: AlertDetail['scope']; canAssess: boolean }) {
  const { t } = useI18n();
  const releases = [...new Map(scope.map((s) => [s.releaseId, s])).values()];
  const left = releases.filter((r) => r.outcome === 'unknown').length;
  const affected = releases.some((r) => r.outcome === 'affected');
  return (
    <section className="panel" aria-labelledby="alert-scope">
      <div>
        <h2 id="alert-scope">
          {t('alerts.scopeTitle')}
          {left > 0 && <span className="count">{left}</span>}
        </h2>
        <p className="hint">
          {releases.length === 0 ? t('alerts.noScope') : left > 0 ? t('alerts.notAssessment') : t(affected ? 'alerts.assessedAffected' : 'alerts.assessedAll')}{' '}
          {releases.length > 0 && left === 0 && affected && (
            <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(alert.vulnerabilityId)}`}>{t('alerts.seeInstallations')}</Link>
          )}
        </p>
      </div>
      {releases.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('monitoring.release')}</th>
                <th scope="col">{t('monitoring.component')}</th>
                <th scope="col">{t('assessments.decision')}</th>
                <th scope="col">
                  <span className="visually-hidden">{t('assessments.actions')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {releases.map((r) => (
                <tr key={r.releaseId}>
                  <td data-label={t('monitoring.release')}>
                    <Link href={`/releases/${r.releaseId}`} className="mono">
                      {r.releaseExternalId}
                    </Link>
                  </td>
                  <td data-label={t('monitoring.component')}>
                    {scope
                      .filter((s) => s.releaseId === r.releaseId)
                      .map((s) => (
                        <span key={s.matchId} className="block">
                          <span className="mono">
                            {s.componentName}
                            {s.componentVersion ? `@${s.componentVersion}` : ''}
                          </span>
                          {s.state === 'candidate' && <span className="hint block">{t('alerts.candidate')}</span>}
                        </span>
                      ))}
                  </td>
                  <td data-label={t('assessments.decision')}>
                    {r.outcome === 'unknown' ? (
                      <span className={`${assessmentTag[r.assessment]} tag--flush`}>{t(`assessments.state.${r.assessment}` as MessageKey)}</span>
                    ) : (
                      <span className={`outcome outcome--${r.outcome}`}>{t(`assessments.outcome.${r.outcome}` as MessageKey)}</span>
                    )}
                    {r.outcome !== 'unknown' && r.assessment !== 'approved' && (
                      <span className="hint block">{t(`assessments.state.${r.assessment}` as MessageKey)}</span>
                    )}
                  </td>
                  <td className="cell-actions">
                    <Link href={`/releases/${r.releaseId}?assess=${encodeURIComponent(alert.vulnerabilityId)}&alert=${alert.id}`} className="button-link">
                      {t(canAssess && r.outcome === 'unknown' ? 'assessments.decide' : 'assessments.open')}
                    </Link>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

/** What the sources say, worked out by the server's rules (PSCP-096): fixes, other advisories, disagreements and gaps. */
function SourcesPanel({ facts, linked }: { facts: AlertFacts; linked: AlertDetail['linked'] }) {
  const { t } = useI18n();
  const versions = (list: string[]) => list.join(', ');
  return (
    <section className="panel" aria-labelledby="alert-sources">
      <div>
        <h2 id="alert-sources">{t('alerts.sources')}</h2>
        <p className="hint">{t('alerts.sources.lead')}</p>
      </div>
      {facts.packages.length > 0 && (
        <ul className="plain-list">
          {facts.packages.map((p) => (
            <li key={`${p.ecosystem}:${p.package}`}>
              {`${p.package} (${p.ecosystem}): `}
              {[
                ...(p.introduced.some((v) => v !== '0')
                  ? [t('alerts.sources.from').replace('{versions}', versions(p.introduced.filter((v) => v !== '0')))]
                  : []),
                ...(p.lastAffected.length > 0 ? [t('alerts.sources.last').replace('{versions}', versions(p.lastAffected))] : []),
                p.fixed.length > 0 ? t('alerts.sources.fixed').replace('{versions}', versions(p.fixed)) : t('alerts.sources.noFix'),
              ].join('; ')}
            </li>
          ))}
        </ul>
      )}
      {facts.related.length > 0 && (
        <>
          <h3>{t('alerts.sources.related')}</h3>
          <ul className="plain-list">
            {facts.related.map((r) => {
              const fixed = r.packages.flatMap((p) => p.fixed);
              return (
                <li key={r.identifier}>
                  <span className="mono">{r.identifier}</span> · {t(`monitoring.severity.${r.severity}` as MessageKey)}
                  {r.cvssScore !== null && ` · CVSS ${r.cvssScore.toFixed(1)}`} ·{' '}
                  {fixed.length > 0 ? t('alerts.sources.relatedFixed').replace('{versions}', versions(fixed)) : t('alerts.sources.relatedNoFix')}
                </li>
              );
            })}
          </ul>
        </>
      )}
      {facts.conflicts.length > 0 && (
        <>
          <h3>{t('alerts.sources.conflicts')}</h3>
          <ul className="plain-list">
            {facts.conflicts.map((c, i) => (
              <li key={`${c.code}-${i}`}>
                <span className="tag tag--flush tag--review">
                  {t(`alerts.conflict.${c.code}` as MessageKey)
                    .replace('{advisory}', c.advisory ?? '')
                    .replace('{package}', c.package ?? '')}
                </span>
              </li>
            ))}
          </ul>
        </>
      )}
      {facts.gaps.length > 0 && (
        <>
          <h3>{t('alerts.sources.gaps')}</h3>
          <ul className="plain-list">
            {facts.gaps.map((g) => (
              <li key={g}>{t(`alerts.gap.${g}` as MessageKey)}</li>
            ))}
          </ul>
        </>
      )}
      <LinkedIdentifiers linked={linked} />
    </section>
  );
}

/** The validated answer of alert_explain, as plain text; each point names the data it rests on. */
function Explanation({ result }: { result: Record<string, unknown> }) {
  const { t } = useI18n();
  const points = Array.isArray(result.points)
    ? result.points.filter(
        (p): p is { text: string; sources: string[] } => typeof p === 'object' && p !== null && typeof (p as { text?: unknown }).text === 'string',
      )
    : [];
  return (
    <>
      {typeof result.summary === 'string' && <p>{result.summary}</p>}
      {points.length > 0 && (
        <>
          <h3>{t('alerts.explain.points')}</h3>
          <ul className="ai-assist__list">
            {points.map((p, i) => (
              <li key={i}>
                {p.text}{' '}
                {(Array.isArray(p.sources) ? p.sources : []).map((s) => (
                  <span key={s} className="ai-assist__source mono">
                    {s}
                  </span>
                ))}
              </li>
            ))}
          </ul>
        </>
      )}
      <AnswerList title={t('alerts.explain.unknowns')} items={result.unknowns} />
      <AnswerList title={t('alerts.explain.missing')} items={result.missing} />
      <AnswerList title={t('alerts.explain.limitations')} items={result.limitations} />
    </>
  );
}
