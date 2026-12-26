// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { listAlerts, type AlertPriority, type SecurityAlert } from '../api/alerts';
import { listMembers, type Membership } from '../api/identity';
import { undecidedStates } from '../api/impact';
import { getFleet, type Fleet as FleetData } from '../api/fleet';
import { listProducts } from '../api/products';
import { getOverview, type Overview as OverviewData } from '../api/reports';
import { listSources } from '../api/sources';
import { fetchSystemInfo, type SystemInfo } from '../api/system';
import { AfiFigure } from '../components/Brand';
import { FirstSteps, firstStepsOpen, useFirstSteps, type FirstStepsClient } from '../components/FirstSteps';
import { MetricStrip } from '../components/Metric';
import { GuideWelcome } from '../guide/GuidePanel';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole, isLimited } from '../session/SessionProvider';
import { campaignStatusTag } from './Campaigns';

type ApiState = { kind: 'checking' } | { kind: 'connected'; info: SystemInfo; checkedAt: Date } | { kind: 'unavailable'; checkedAt: Date };

type OverviewState = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: OverviewData };

type NewAlerts = { items: SecurityAlert[]; total: number } | 'failed' | null;

/** The answer lists at most this many expiring results (Overview.cs), so that many means at least that many. */
const EXPIRING_LIMIT = 20;
/** The list stays readable: the rest opens with a button. */
const SHOWN = 8;
const urgency: Record<AlertPriority, number> = { immediate: 0, high: 1, normal: 2 };

const firstStepsApi: FirstStepsClient = { listMembers, listProducts, listSources };

/**
 * The start page (docs/04): a list of what waits for somebody, most urgent first, each with one place to go; then the
 * campaigns and the versions customers run. Every number is computed by the server on request.
 */
export function Overview({
  tenant = null,
  loadInfo = fetchSystemInfo,
  loadOverview = getOverview,
  loadFleet = getFleet,
  loadAlerts = listAlerts,
  firstSteps = firstStepsApi,
}: {
  tenant?: Membership | null;
  loadInfo?: typeof fetchSystemInfo;
  loadOverview?: typeof getOverview;
  loadFleet?: typeof getFleet;
  loadAlerts?: typeof listAlerts;
  firstSteps?: FirstStepsClient;
}) {
  const { t, formatDateTime, formatDate } = useI18n();
  const [state, setState] = useState<ApiState>({ kind: 'checking' });
  const [attempt, setAttempt] = useState(0);
  const [overview, setOverview] = useState<OverviewState>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    loadInfo(controller.signal)
      .then((info) => setState({ kind: 'connected', info, checkedAt: new Date() }))
      .catch(() => {
        if (!controller.signal.aborted) setState({ kind: 'unavailable', checkedAt: new Date() });
      });
    return () => controller.abort();
  }, [loadInfo, attempt]);

  useEffect(() => {
    if (!tenant) return;
    const controller = new AbortController();
    loadOverview(tenant.tenantId, controller.signal).then(
      (value) => setOverview({ kind: 'ready', value }),
      () => !controller.signal.aborted && setOverview({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [loadOverview, tenant, attempt]);

  const [fleet, setFleet] = useState<FleetData | null>(null);
  useEffect(() => {
    if (!tenant) return;
    const controller = new AbortController();
    loadFleet(tenant.tenantId, { limit: 1 }, controller.signal).then(setFleet, () => undefined);
    return () => controller.abort();
  }, [loadFleet, tenant, attempt]);

  const [alerts, setAlerts] = useState<NewAlerts>(null);
  useEffect(() => {
    if (!tenant) return;
    const controller = new AbortController();
    loadAlerts(tenant.tenantId, ['new'], controller.signal).then(setAlerts, () => !controller.signal.aborted && setAlerts('failed'));
    return () => controller.abort();
  }, [loadAlerts, tenant, attempt]);

  const steps = useFirstSteps(tenant, fleet, firstSteps);

  const retry = useCallback(() => {
    setState({ kind: 'checking' });
    setAttempt((n) => n + 1);
  }, []);

  const data = overview.kind === 'ready' ? overview.value : null;
  const undecided = (totals: Record<string, number>) => undecidedStates.reduce((n, x) => n + (totals[x] ?? 0), 0);
  const empty = data !== null && data.campaigns.length === 0 && !data.sources?.length && !failedJobs(data);
  // Somebody who already ran a campaign knows the way around.
  const showSteps = data !== null && data.campaigns.length + data.closedCampaigns === 0 && firstStepsOpen(steps);

  return (
    <>
      <header className="page-header panel-head">
        <h1>{t('overview.title')}</h1>
        {data && (
          <p className="hint">
            <time dateTime={data.evaluatedAt}>{t('overview.evaluatedAt').replace('{time}', formatDateTime(new Date(data.evaluatedAt)))}</time>
          </p>
        )}
      </header>

      <GuideWelcome />

      {state.kind === 'unavailable' && (
        <div className="notice notice--action" role="alert">
          <p>
            {t('status.unavailable')} {t('status.unavailableHint')}
          </p>
          <button type="button" className="button-secondary" onClick={retry}>
            {t('status.retry')}
          </button>
        </div>
      )}
      {tenant && overview.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {overview.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('overview.failed')}
        </p>
      )}

      {showSteps && steps && <FirstSteps done={steps} />}

      {tenant && data && !showSteps && <ToDo tenant={tenant} data={data} alerts={alerts} />}

      {data && data.campaigns.length > 0 && (
        <section className="panel" aria-labelledby="overview-campaigns">
          <h2 id="overview-campaigns">{t('overview.campaigns')}</h2>
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('campaigns.campaign')}</th>
                  <th scope="col">{t('campaign.group.affected')}</th>
                  <th scope="col">{t('campaign.group.undecided')}</th>
                  <th scope="col">{t('campaign.group.resolvedOrNot')}</th>
                  <th scope="col">{t('campaigns.due')}</th>
                </tr>
              </thead>
              <tbody>
                {data.campaigns.map((c) => {
                  const affected = c.totals.affected ?? 0;
                  const open = undecided(c.totals);
                  const of = (n: number) => t('overview.ofAll').replace('{n}', String(n)).replace('{all}', String(c.installations));
                  return (
                    <tr key={c.id}>
                      <td data-label={t('campaigns.campaign')}>
                        <Link href={`/campaigns/${c.id}`}>{c.title}</Link>
                        {c.status !== 'open' && (
                          <span className={`${campaignStatusTag(c.status)} tag--flush`}>{t(`campaign.status.${c.status}` as MessageKey)}</span>
                        )}
                      </td>
                      <td data-label={t('campaign.group.affected')}>{of(affected)}</td>
                      <td data-label={t('campaign.group.undecided')}>{of(open)}</td>
                      <td data-label={t('campaign.group.resolvedOrNot')}>{of((c.totals.fixed ?? 0) + (c.totals.not_affected ?? 0))}</td>
                      <td data-label={t('campaigns.due')}>{c.dueAt ? <time dateTime={c.dueAt}>{formatDate(new Date(c.dueAt))}</time> : '—'}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          {(data.closedCampaigns > 0 || data.truncated) && (
            <p className="hint">
              {data.closedCampaigns > 0 && t('overview.closedHidden').replace('{count}', String(data.closedCampaigns))}
              {data.truncated && ` ${t('overview.truncated')}`}
            </p>
          )}
        </section>
      )}

      {fleet && fleet.installations > 0 && (
        <section className="panel" aria-labelledby="overview-fleet">
          <h2 id="overview-fleet">{t('overview.fleet')}</h2>
          <MetricStrip
            label={t('overview.fleet')}
            items={[
              { key: 'installations', label: t('overview.fleetInstallations'), value: fleet.installations, href: '/installations' },
              { key: 'current', label: t('overview.fleetCurrent'), value: fleet.updateState.current, href: '/installations?update=current' },
              {
                key: 'overdue',
                label: t('overview.fleetOverdue'),
                value: fleet.updateState.overdue,
                href: '/installations?update=overdue',
                attention: 'affected',
              },
              { key: 'eol', label: t('overview.fleetEol'), value: fleet.supportState.eol, href: '/installations?support=eol', attention: 'affected' },
              {
                key: 'unknown',
                label: t('overview.fleetUnknown'),
                value: fleet.updateState.unknown,
                href: '/installations?update=unknown',
                attention: 'review',
              },
            ]}
          />
        </section>
      )}

      {(!tenant || (empty && !showSteps && fleet?.installations === 0)) && (
        <section className="empty" aria-labelledby="empty-title">
          <span className="empty__afi">
            <AfiFigure />
          </span>
          <div>
            <h2 id="empty-title">{t('empty.title')}</h2>
            <p>{t('empty.body')}</p>
          </div>
        </section>
      )}
    </>
  );
}

const failedJobs = ({ jobs }: OverviewData) => !!jobs && jobs.failing + jobs.deadLettered > 0;

interface Task {
  key: string;
  title: string;
  why: ReactNode;
  href?: string;
  action?: string;
  more?: ReactNode;
  /** Red for what is dangerous or late, amber for what somebody has to check. */
  tone?: 'critical' | 'review';
}

function ToDo({ tenant, data, alerts }: { tenant: Membership; data: OverviewData; alerts: NewAlerts }) {
  const { t, tn, formatDate, formatDateTime } = useI18n();
  const [all, setAll] = useState(false);
  const canSeeSources = hasAnyRole(tenant, 'administrator', 'security-manager');
  const at = (value: string, format = formatDateTime) => <time dateTime={value}>{format(new Date(value))}</time>;
  const tasks: Task[] = [];

  if (alerts !== null && alerts !== 'failed' && alerts.items.length > 0) {
    const [first] = [...alerts.items].sort(
      (a, b) => urgency[a.priority] - urgency[b.priority] || Number(b.kev) - Number(a.kev) || a.revisedAt.localeCompare(b.revisedAt),
    );
    const late = alerts.items.filter((a) => a.deadlines.some((d) => d.state === 'missed')).length;
    if (first)
      tasks.push({
        key: 'alerts',
        tone: first.priority === 'immediate' ? 'critical' : 'review',
        title: tn('todo.alerts', alerts.total),
        why: (
          <>
            {t('todo.alertsWhy').replace('{vulnerability}', first.vulnerabilityId).replace('{product}', first.productName)}
            {first.kev && ` ${t('todo.alertsKev')}`}
            {late > 0 && ` ${t('todo.alertsLate').replace('{n}', String(late))}`} {t('todo.since')} {at(first.revisedAt, formatDate)}
          </>
        ),
        href: '/security-alerts',
        action: t('todo.alertsOpen'),
      });
  }

  for (const c of data.campaigns.filter((x) => x.reviewRequired))
    tasks.push({
      key: `review:${c.id}`,
      tone: 'review',
      title: `${c.title}: ${t('todo.review')}`,
      why: t('todo.reviewWhy'),
      href: `/campaigns/${c.id}`,
      action: t('todo.campaignOpen'),
    });

  for (const c of data.campaigns.filter((x) => (x.totals.affected ?? 0) > 0))
    tasks.push({
      key: `affected:${c.id}`,
      tone: 'critical',
      title: tn('todo.affected', c.totals.affected ?? 0),
      why: (
        <>
          {c.title}. {c.dueAt && t(c.dueAt < data.evaluatedAt ? 'todo.overdue' : 'todo.due')} {c.dueAt && at(c.dueAt, formatDate)}
        </>
      ),
      href: `/campaigns/${c.id}`,
      action: t('todo.campaignOpen'),
    });

  for (const c of data.campaigns) {
    const open = undecidedStates.reduce((n, x) => n + (c.totals[x] ?? 0), 0);
    if (open > 0)
      tasks.push({
        key: `undecided:${c.id}`,
        tone: 'review',
        title: tn('todo.undecided', open),
        why: `${c.title}. ${t('todo.undecidedWhy')}`,
        href: `/campaigns/${c.id}?tab=plan`,
        action: t('todo.undecidedOpen'),
      });
  }

  for (const c of data.campaigns.filter((x) => x.newInstallations > 0))
    tasks.push({
      key: `new:${c.id}`,
      title: tn('todo.new', c.newInstallations),
      why: `${c.title}. ${t('todo.newWhy')}`,
      href: `/campaigns/${c.id}`,
      action: t('todo.campaignOpen'),
    });

  for (const c of data.campaigns.filter((x) => !x.reviewRequired && x.installations > 0 && x.blocking === 0 && x.newInstallations === 0))
    tasks.push({
      key: `close:${c.id}`,
      title: `${c.title}: ${t('todo.close')}`,
      why: t('todo.closeWhy'),
      href: `/campaigns/${c.id}`,
      action: t('todo.campaignOpen'),
    });

  const [soonest] = data.expiring;
  if (soonest)
    tasks.push({
      key: 'expiring',
      title: data.expiring.length >= EXPIRING_LIMIT ? t('todo.expiringMany').replace('{n}', String(EXPIRING_LIMIT)) : tn('todo.expiring', data.expiring.length),
      why: (
        <>
          {t('todo.expiringFirst').replace('{installation}', soonest.installationExternalId)} {at(soonest.validUntil)}. {t('todo.expiringWhy')}
        </>
      ),
      more: (
        <ul className="todo__list">
          {data.expiring.map((e) => (
            <li key={`${e.campaignId}:${e.installationId}`}>
              <Link href={`/installations/${e.installationId}`} className="mono">
                {e.installationExternalId}
              </Link>{' '}
              <span className="hint">
                {e.customerName}, {e.vulnerabilityId}, {t('overview.validUntil')} {at(e.validUntil)}
              </span>
            </li>
          ))}
        </ul>
      ),
    });

  for (const s of data.sources ?? [])
    tasks.push({
      key: `source:${s.id}`,
      tone: 'review',
      title: `${s.name}: ${t(`overview.source.${s.issue}` as MessageKey)}`,
      why: s.lastSeenAt ? (
        <>
          {t('todo.lastSeen')} {at(s.lastSeenAt)}
        </>
      ) : (
        t('overview.neverSeen')
      ),
      ...(canSeeSources ? { href: `/integrations/sources/${s.id}`, action: t('todo.sourceOpen') } : {}),
    });

  if (data.jobs && failedJobs(data))
    tasks.push({
      key: 'jobs',
      tone: 'review',
      title: t('overview.jobs'),
      why: t('overview.jobsLine').replace('{failing}', String(data.jobs.failing)).replace('{dead}', String(data.jobs.deadLettered)),
    });

  return (
    <section className="panel" aria-labelledby="overview-todo" aria-busy={alerts === null}>
      <h2 id="overview-todo">{t('todo.title')}</h2>
      {alerts === 'failed' && (
        <p className="notice" role="alert">
          {t('todo.alertsFailed')}
        </p>
      )}
      {tasks.length === 0 && alerts !== null && alerts !== 'failed' && <p className="hint">{t(isLimited(tenant) ? 'todo.noneInYours' : 'todo.none')}</p>}
      <ul className="todo">
        {(all ? tasks : tasks.slice(0, SHOWN)).map((x) => (
          <li key={x.key} className={x.tone ? `todo__item todo__item--${x.tone}` : 'todo__item'}>
            <div>
              <p className="todo__title">{x.title}</p>
              <p className="hint">{x.why}</p>
              {x.more && (
                <details className="details">
                  <summary>{t('todo.showList')}</summary>
                  {x.more}
                </details>
              )}
            </div>
            {x.href && (
              <Link className="button-secondary" href={x.href}>
                {x.action}
              </Link>
            )}
          </li>
        ))}
      </ul>
      {!all && tasks.length > SHOWN && (
        <button type="button" className="button-quiet" onClick={() => setAll(true)}>
          {t('todo.more').replace('{n}', String(tasks.length - SHOWN))}
        </button>
      )}
    </section>
  );
}
