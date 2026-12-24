// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useState } from 'react';
import { listMembers, type Membership } from '../api/identity';
import { decidedStates, undecidedStates } from '../api/impact';
import type { InstallationState } from '../api/installedBase';
import { getFleet, type Fleet as FleetData } from '../api/fleet';
import { listProducts } from '../api/products';
import { getOverview, type Overview as OverviewData } from '../api/reports';
import { listSources } from '../api/sources';
import { fetchSystemInfo, type SystemInfo } from '../api/system';
import { AfiFigure } from '../components/Brand';
import { stateTag } from '../components/Exposure';
import { FirstSteps, firstStepsOpen, useFirstSteps, type FirstStepsClient } from '../components/FirstSteps';
import { MetricStrip } from '../components/Metric';
import { GuideWelcome } from '../guide/GuidePanel';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { campaignStatusTag } from './Campaigns';

type ApiState =
  | { kind: 'checking' }
  | { kind: 'connected'; info: SystemInfo; checkedAt: Date }
  | { kind: 'unavailable'; checkedAt: Date };

type OverviewState = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: OverviewData };

const firstStepsApi: FirstStepsClient = { listMembers, listProducts, listSources };

/**
 * The start page (docs/04): campaigns that need someone, ordered by urgency, with their live state counts; results
 * about to expire; sources that are silent or stopped; failing jobs. Every number is computed on request.
 */
export function Overview({
  tenant = null,
  loadInfo = fetchSystemInfo,
  loadOverview = getOverview,
  loadFleet = getFleet,
  firstSteps = firstStepsApi,
}: {
  tenant?: Membership | null;
  loadInfo?: typeof fetchSystemInfo;
  loadOverview?: typeof getOverview;
  loadFleet?: typeof getFleet;
  firstSteps?: FirstStepsClient;
}) {
  const { t, formatDateTime } = useI18n();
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

  const steps = useFirstSteps(tenant, fleet, firstSteps);

  const retry = useCallback(() => {
    setState({ kind: 'checking' });
    setAttempt((n) => n + 1);
  }, []);

  const data = overview.kind === 'ready' ? overview.value : null;
  const sum = (totals: Record<string, number>, states: string[]) => states.reduce((n, s) => n + (totals[s] ?? 0), 0);
  const allReleases = data ? sum(data.totals, Object.keys(data.totals)) : 0;
  const canSeeSources = tenant ? hasAnyRole(tenant, 'administrator', 'security-manager') : false;
  const empty = data !== null && data.campaigns.length === 0 && data.sources.length === 0 && data.jobs.failing + data.jobs.deadLettered === 0;
  // Somebody who already ran a campaign knows the way around.
  const showSteps = data !== null && data.campaigns.length + data.closedCampaigns === 0 && firstStepsOpen(steps);

  return (
    <>
      <header className="page-header">
        <h1>{t('overview.title')}</h1>
        <p className="lead">{t('overview.lead')}</p>
      </header>

      <GuideWelcome />

      {tenant && overview.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
      {overview.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('overview.failed')}
        </p>
      )}

      {showSteps && steps && <FirstSteps done={steps} />}

      {data && !empty && (
        <section className="panel" aria-labelledby="overview-attention">
          <h2 id="overview-attention">{t('overview.attention')}</h2>
          <MetricStrip
            label={t('overview.attention')}
            asOf={data.evaluatedAt}
            items={[
              { key: 'campaigns', label: t('overview.activeCampaigns'), value: data.campaigns.length, href: '/campaigns' },
              {
                key: 'review',
                label: t('overview.reviewRequired'),
                value: data.campaigns.filter((c) => c.reviewRequired).length,
                of: data.campaigns.length,
                attention: 'review',
              },
              { key: 'affected', label: t('overview.affected'), value: data.totals.affected ?? 0, of: allReleases, attention: 'affected' },
              { key: 'undecided', label: t('overview.undecided'), value: sum(data.totals, undecidedStates), of: allReleases, attention: 'review' },
              { key: 'expiring', label: t('overview.expiring'), value: data.expiring.length, attention: 'review' },
              { key: 'sources', label: t('overview.sourceIssues'), value: data.sources.length, attention: 'review' },
              { key: 'jobs', label: t('overview.jobs'), value: data.jobs.failing + data.jobs.deadLettered, attention: 'affected' },
            ]}
          />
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
          <div className="panel-head">
            <h2 id="overview-fleet">{t('overview.fleet')}</h2>
            <Link href="/fleet">{t('overview.fleetOpen')}</Link>
          </div>
          <p className="hint">{t('overview.fleetLead')}</p>
          <MetricStrip
            label={t('overview.fleet')}
            asOf={fleet.evaluatedAt}
            items={[
              { key: 'installations', label: t('overview.fleetInstallations'), value: fleet.installations, href: '/fleet' },
              {
                key: 'overdue',
                label: t('overview.fleetOverdue'),
                value: fleet.updateState.overdue,
                of: fleet.installations,
                href: '/fleet?update=overdue',
                attention: 'affected',
              },
              { key: 'eol', label: t('overview.fleetEol'), value: fleet.supportState.eol, of: fleet.installations, href: '/fleet?support=eol', attention: 'affected' },
              {
                key: 'unknown',
                label: t('overview.fleetUnknown'),
                value: fleet.updateState.unknown,
                of: fleet.installations,
                href: '/fleet?update=unknown',
                attention: 'review',
              },
              {
                key: 'divergent',
                label: t('overview.fleetDivergent'),
                value: fleet.consistency.divergent,
                of: fleet.installations,
                href: '/fleet?consistency=divergent',
                attention: 'review',
              },
              {
                key: 'notFresh',
                label: t('overview.fleetNotFresh'),
                value: fleet.installations - fleet.freshness.fresh,
                of: fleet.installations,
                href: '/fleet',
                attention: 'review',
              },
            ]}
          />
        </section>
      )}

      {data && data.campaigns.length > 0 && (
        <section className="panel" aria-labelledby="overview-campaigns">
          <h2 id="overview-campaigns">{t('overview.campaigns')}</h2>
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('campaigns.campaign')}</th>
                  <th scope="col">{t('campaigns.status')}</th>
                  <th scope="col">{t('impact.decided')}</th>
                  <th scope="col">{t('impact.undecided')}</th>
                  <th scope="col">{t('overview.blocking')}</th>
                  <th scope="col">{t('overview.nextExpiry')}</th>
                </tr>
              </thead>
              <tbody>
                {data.campaigns.map((c) => (
                  <tr key={c.id}>
                    <td data-label={t('campaigns.campaign')}>
                      <Link href={`/campaigns/${c.id}`}>{c.title}</Link>
                      <span className="hint observation__sub">
                        <span className="mono">{c.vulnerabilityId}</span> · {c.productName}
                      </span>
                    </td>
                    <td data-label={t('campaigns.status')}>
                      <span className="catalog__head">
                        <span className={campaignStatusTag(c.status)}>{t(`campaign.status.${c.status}` as MessageKey)}</span>
                        {c.reviewRequired && <span className="status status-review">{t('overview.needsReview')}</span>}
                      </span>
                    </td>
                    <td data-label={t('impact.decided')}>
                      <StateCounts totals={c.totals} states={decidedStates} />
                    </td>
                    <td data-label={t('impact.undecided')}>
                      <StateCounts totals={c.totals} states={undecidedStates} />
                    </td>
                    <td data-label={t('overview.blocking')}>
                      {c.blocking}
                      {c.newInstallations > 0 && (
                        <span className="hint observation__sub">{t('overview.newWaiting').replace('{count}', String(c.newInstallations))}</span>
                      )}
                    </td>
                    <td data-label={t('overview.nextExpiry')}>
                      {c.nextExpiry ? <time dateTime={c.nextExpiry}>{formatDateTime(new Date(c.nextExpiry))}</time> : '—'}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {data && data.expiring.length > 0 && (
        <section className="panel" aria-labelledby="overview-expiring">
          <h2 id="overview-expiring">{t('overview.expiringTitle')}</h2>
          <p className="hint">{t('overview.expiringLead')}</p>
          <ul className="catalog">
            {data.expiring.map((e) => (
              <li key={`${e.campaignId}:${e.installationId}`} className="catalog__item">
                <span className="catalog__head">
                  <Link href={`/installations/${e.installationId}`} className="mono">
                    {e.installationExternalId}
                  </Link>
                  <span className={stateTag(e.state)}>{t(`exposure.state.${e.state}` as MessageKey)}</span>
                  <span className="mono hint">{e.vulnerabilityId}</span>
                </span>
                <span className="observation__sub">
                  {e.customerName} · {t('overview.validUntil')} <time dateTime={e.validUntil}>{formatDateTime(new Date(e.validUntil))}</time>
                </span>
              </li>
            ))}
          </ul>
        </section>
      )}

      {data && (data.sources.length > 0 || data.jobs.failing + data.jobs.deadLettered > 0) && (
        <section className="panel" aria-labelledby="overview-sources">
          <h2 id="overview-sources">{t('overview.integrations')}</h2>
          {data.jobs.failing + data.jobs.deadLettered > 0 && (
            <p className="notice">
              {t('overview.jobsLine').replace('{failing}', String(data.jobs.failing)).replace('{dead}', String(data.jobs.deadLettered))}
            </p>
          )}
          {data.sources.length > 0 && (
            <ul className="catalog">
              {data.sources.map((s) => (
                <li key={s.id} className="catalog__item">
                  <span className="catalog__head">
                    {canSeeSources ? <Link href={`/integrations/sources/${s.id}`}>{s.name}</Link> : <span>{s.name}</span>}
                    <span className="status status-review">{t(`overview.source.${s.issue}` as MessageKey)}</span>
                  </span>
                  <span className="observation__sub">
                    {s.lastSeenAt ? (
                      <>
                        {t('overview.lastSeen')} <time dateTime={s.lastSeenAt}>{formatDateTime(new Date(s.lastSeenAt))}</time>
                      </>
                    ) : (
                      t('overview.neverSeen')
                    )}
                  </span>
                </li>
              ))}
            </ul>
          )}
        </section>
      )}

      <section className="panel" aria-labelledby="status-title" aria-busy={state.kind === 'checking'}>
        <h2 id="status-title">{t('status.title')}</h2>
        <dl className="facts">
          <div>
            <dt>{t('status.api')}</dt>
            <dd>
              {state.kind === 'checking' && <span className="status status-unknown">{t('status.checking')}</span>}
              {state.kind === 'connected' && <span className="status status-ok">{t('status.connected')}</span>}
              {state.kind === 'unavailable' && <span className="status status-review">{t('status.unavailable')}</span>}
            </dd>
          </div>
          {state.kind === 'connected' && (
            <div>
              <dt>{t('status.version')}</dt>
              <dd className="mono">
                {state.info.version} · {state.info.apiVersion}
              </dd>
            </div>
          )}
          {state.kind !== 'checking' && (
            <div>
              <dt>{t('status.checkedAt')}</dt>
              <dd>
                <time dateTime={state.checkedAt.toISOString()}>{formatDateTime(state.checkedAt)}</time>
              </dd>
            </div>
          )}
        </dl>
        {state.kind === 'unavailable' && (
          <div className="panel-footer">
            <p className="hint">{t('status.unavailableHint')}</p>
            <button type="button" className="button-secondary" onClick={retry}>
              {t('status.retry')}
            </button>
          </div>
        )}
      </section>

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

function StateCounts({ totals, states }: { totals: Record<string, number>; states: InstallationState[] }) {
  const { t } = useI18n();
  const shown = states.filter((s) => (totals[s] ?? 0) > 0);
  if (shown.length === 0) return <>0</>;
  return (
    <span className="catalog__head">
      {shown.map((s) => (
        <span key={s} className={stateTag(s)}>
          {totals[s]} {t(`exposure.state.${s}` as MessageKey)}
        </span>
      ))}
    </span>
  );
}
