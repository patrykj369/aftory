// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useMemo, useState } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as plannerApi from '../api/planner';
import type { CompanyCheck, CompanyPlanner, CompanyPoint } from '../api/planner';
import { PlanBoard, duration, ROWS } from '../components/PlanBoard';
import { useI18n } from '../i18n/I18nProvider';
import { Link, useFilters } from '../router';
import { canEditOrganisation } from './Products';

export type CompanyClient = Pick<typeof plannerApi, 'getCompanyPlanner' | 'approveCompanyPlan'>;

/**
 * The gap planner of the whole organisation (FR-051–055, PSCP-143, docs/99): how much time the team has decides which
 * checks close most gaps in all running campaigns. Every selection comes from the server; moving the time only picks one.
 */
export function GapPlanner({ tenant, client = plannerApi }: { tenant: Membership; client?: CompanyClient }) {
  const { t } = useI18n();
  return (
    <>
      <header className="page-header">
        <h1>{t('nav.planner')}</h1>
        <p className="lead">{t('gaps.lead')}</p>
      </header>
      <PlannerView tenant={tenant} client={client} canApprove={canEditOrganisation(tenant)} />
    </>
  );
}

/** The planner itself, for every running campaign or for one: the same settings, words and numbers in both places. */
export function PlannerView({
  tenant,
  client = plannerApi,
  campaignId,
  canApprove,
  onApproved,
}: {
  tenant: Membership;
  client?: CompanyClient;
  campaignId?: string;
  canApprove: boolean;
  /** Approval made tasks in the campaign, so the page around has to read them. */
  onApproved?: () => void;
}) {
  const { t } = useI18n();
  const [filters, setFilters] = useFilters(['minutes', 'contact', 'offline']);
  const contact = filters.contact !== 'no';
  const offline = filters.offline !== 'no';
  const [view, setView] = useState<CompanyPlanner | 'failed' | null>(null);
  const [version, setVersion] = useState(0);
  const [message, setMessage] = useState<{ text: string; alert: boolean; campaigns?: string[] } | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client
      .getCompanyPlanner(tenant.tenantId, { campaignId, allowCustomerContact: contact, allowOfflineReports: offline }, controller.signal)
      .then(setView, () => !controller.signal.aborted && setView('failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId, campaignId, contact, offline, version]);

  const none = view !== null && view !== 'failed' && view.gaps.length === 0;
  return (
    <>
      {view === null && <p className="hint">{t('products.loading')}</p>}
      {view === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {none && campaignId && (
        <section className="panel" aria-labelledby="gaps-none">
          <h2 id="gaps-none">{t(view.campaigns.length === 0 ? 'gaps.notRunning' : 'gaps.noGapsHere')}</h2>
          <p className="hint">{t(view.campaigns.length === 0 ? 'gaps.notRunningHint' : 'gaps.noGapsHint')}</p>
        </section>
      )}
      {none && !campaignId && (
        <section className="panel" aria-labelledby="gaps-none">
          <h2 id="gaps-none">{t(view.campaigns.length === 0 ? 'gaps.noCampaigns' : 'gaps.noGaps')}</h2>
          <p className="hint">{t(view.campaigns.length === 0 ? 'gaps.noCampaignsHint' : 'gaps.noGapsHint')}</p>
          <p>
            <Link href="/campaigns">{t('gaps.toCampaigns')}</Link>
          </p>
        </section>
      )}
      {view !== null && view !== 'failed' && view.gaps.length > 0 && (
        <Board
          view={view}
          minutes={Number(filters.minutes) || 0}
          contact={contact}
          offline={offline}
          canEdit={canApprove}
          single={campaignId !== undefined}
          message={message}
          onMinutes={(n) => setFilters({ minutes: String(n) })}
          onContact={(on) => setFilters({ contact: on ? undefined : 'no' })}
          onOffline={(on) => setFilters({ offline: on ? undefined : 'no' })}
          onApprove={(minutesBudget) =>
            client
              .approveCompanyPlan(tenant.tenantId, {
                campaignId,
                minutesBudget,
                allowCustomerContact: contact,
                allowOfflineReports: offline,
                inputDigest: view.inputDigest,
              })
              .then(
                (a) => {
                  setMessage({
                    text: t('plan.approved').replace('{created}', String(a.created)).replace('{reused}', String(a.reused)),
                    alert: false,
                    campaigns: [...new Set(a.tasks.map((x) => x.campaignId))],
                  });
                  onApproved?.();
                },
                (err: unknown) => {
                  setMessage({ text: t(err instanceof ApiError && err.status === 409 ? 'gaps.changed' : 'plan.approveFailed'), alert: true });
                  setVersion((v) => v + 1);
                },
              )
          }
        />
      )}
    </>
  );
}

function Board({
  view,
  minutes,
  contact,
  offline,
  canEdit,
  single,
  message,
  onMinutes,
  onContact,
  onOffline,
  onApprove,
}: {
  view: CompanyPlanner;
  minutes: number;
  contact: boolean;
  offline: boolean;
  canEdit: boolean;
  /** One campaign: what each campaign gets would only repeat the board. */
  single: boolean;
  message: { text: string; alert: boolean; campaigns?: string[] } | null;
  onMinutes: (n: number) => void;
  onContact: (on: boolean) => void;
  onOffline: (on: boolean) => void;
  onApprove: (minutes: number) => Promise<void>;
}) {
  const { t, formatDate } = useI18n();
  const [busy, setBusy] = useState(false);
  return (
    <PlanBoard
      view={view}
      minutes={minutes}
      contact={contact}
      offline={offline}
      onMinutes={onMinutes}
      onContact={onContact}
      onOffline={onOffline}
      footer={(point, steps) => (
        <>
          <div className="gapplan__approve">
            {canEdit && (
              <button
                type="button"
                className="button-primary"
                disabled={busy || steps.length === 0}
                onClick={() => {
                  setBusy(true);
                  void onApprove(point.budgetMinutes).finally(() => setBusy(false));
                }}
              >
                {t('plan.approve').replace('{count}', String(steps.length))}
              </button>
            )}
            <p className="hint">{t('gaps.notProof')}</p>
          </div>
          {message && (
            <p className={message.alert ? 'notice' : 'gapplan__done'} role={message.alert ? 'alert' : 'status'}>
              {message.text}{' '}
              {message.campaigns?.map((c, i) => (
                <span key={c}>
                  {i > 0 && ', '}
                  <Link href={`/campaigns/${c}?tab=tasks`}>
                    {single ? t('plan.toTasks') : (view.campaigns.find((x) => x.id === c)?.title ?? t('nav.campaigns'))}
                  </Link>
                </span>
              ))}
            </p>
          )}
        </>
      )}
    >
      {(point, steps, planned) => (
        <>
          {steps.length > 0 && (
            <section className="panel" aria-labelledby="gaps-steps">
              <h2 id="gaps-steps">{t('gaps.steps')}</h2>
              <p className="hint">{t(point.mode === 'optimal' ? 'plan.mode.optimalHint' : 'plan.heuristic.time_limit')}</p>
              <StepTable view={view} point={point} steps={steps} />
            </section>
          )}

          {!single && (
            <section className="panel" aria-labelledby="gaps-campaigns">
              <h2 id="gaps-campaigns">{t('gaps.byCampaign')}</h2>
              <ul className="gapplan__campaigns">
                {view.campaigns.map((c) => {
                  const mine = view.gaps.filter((g) => g.campaignId === c.id && planned.has(g.id)).length;
                  return (
                    <li key={c.id}>
                      <span>
                        <Link href={`/campaigns/${c.id}?tab=plan`}>{c.title}</Link>
                        {c.dueAt && <span className="hint"> · {t('gaps.due').replace('{date}', formatDate(new Date(c.dueAt)))}</span>}
                      </span>
                      <span className="gapplan__bar" aria-hidden="true">
                        <span style={{ width: `${c.gaps === 0 ? 0 : (mine / c.gaps) * 100}%` }} />
                      </span>
                      <span className="gapplan__meta">
                        {c.gaps === 0 ? t('gaps.none') : t('gaps.planned').replace('{n}', String(mine)).replace('{all}', String(c.gaps))}
                      </span>
                    </li>
                  );
                })}
              </ul>
              {view.moreCampaigns > 0 && <p className="hint">{t('gaps.moreCampaigns').replace('{n}', String(view.moreCampaigns))}</p>}
            </section>
          )}
        </>
      )}
    </PlanBoard>
  );
}

function StepTable({ view, point, steps }: { view: CompanyPlanner; point: CompanyPoint; steps: CompanyCheck[] }) {
  const { t } = useI18n();
  const [all, setAll] = useState(false);
  const gaps = useMemo(() => new Map(view.gaps.map((g) => [g.id, g])), [view]);
  const names = useMemo(() => new Map(view.campaigns.map((c) => [c.id, c.vulnerabilityIdentifier])), [view]);
  const seen = new Set<string>();
  const rows = steps.map((c) => {
    const fresh = c.gapIds.filter((g) => !seen.has(g));
    fresh.forEach((g) => seen.add(g));
    return { c, fresh, answers: [...new Set(c.gapIds.map((g) => names.get(gaps.get(g)?.campaignId ?? '')))] };
  });
  return (
    <>
      <div className="table-wrap">
        <table className="table table--stack" key={point.budgetMinutes}>
          <thead>
            <tr>
              <th scope="col">{t('planner.action')}</th>
              <th scope="col">{t('planner.for')}</th>
              <th scope="col">{t('gaps.work')}</th>
              <th scope="col">{t('gaps.closed')}</th>
              <th scope="col">{t('gaps.answers')}</th>
              <th scope="col">{t('planner.owner')}</th>
            </tr>
          </thead>
          <tbody>
            {rows.slice(0, all ? undefined : ROWS).map(({ c, fresh, answers }) => (
              <tr key={c.id}>
                <td data-label={t('planner.action')}>{c.actionName}</td>
                <td data-label={t('planner.for')}>
                  {c.installationId ? <Link href={`/installations/${c.installationId}`}>{c.installationExternalId}</Link> : t('planner.allMatching')}
                </td>
                <td data-label={t('gaps.work')}>
                  {duration(c.minutes)}
                  {c.waitHours !== null && <span className="hint observation__sub">{t('plan.wait').replace('{hours}', String(c.waitHours))}</span>}
                </td>
                <td data-label={t('gaps.closed')}>{fresh.length}</td>
                <td data-label={t('gaps.answers')}>{answers.join(', ')}</td>
                <td data-label={t('planner.owner')}>{c.ownerRef}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {rows.length > ROWS && (
        <button type="button" className="button-secondary" onClick={() => setAll(!all)}>
          {all ? t('gaps.fewer') : t('gaps.more').replace('{n}', String(rows.length - ROWS))}
        </button>
      )}
    </>
  );
}
