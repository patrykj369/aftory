// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import type * as plannerApi from '../api/planner';
import type { Plan } from '../api/planner';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

export type PlanClient = Pick<typeof plannerApi, 'listPlans' | 'getPlan'>;

/**
 * Plans saved for a campaign before its planner became the common one (PSCP-172): what was computed and approved, to read
 * only. Nothing is shown when there are none.
 */
export function PlanHistory({ tenant, client, campaignId }: { tenant: Membership; client: PlanClient; campaignId: string }) {
  const { t, formatDateTime } = useI18n();
  const [plans, setPlans] = useState<Plan[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [plan, setPlan] = useState<Plan | 'failed' | null>(null);
  const shown = selected ?? plans[0]?.id ?? null;

  useEffect(() => {
    const controller = new AbortController();
    client.listPlans(tenant.tenantId, campaignId, controller.signal).then(
      (page) => setPlans(page.items.filter((p) => p.status === 'ready')),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, campaignId]);

  useEffect(() => {
    if (!shown) return;
    const controller = new AbortController();
    client.getPlan(tenant.tenantId, shown, controller.signal).then(setPlan, () => !controller.signal.aborted && setPlan('failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId, shown]);

  if (plans.length === 0) return null;
  const current = plan && plan !== 'failed' && plan.id === shown ? plan : null;
  return (
    <section className="panel" aria-labelledby="plan-history">
      <h2 id="plan-history">{t('plan.earlier')}</h2>
      <details className="details">
        <summary>{t('plan.earlierShow').replace('{n}', String(plans.length))}</summary>
        {plans.length > 1 && (
          <label className="field field--narrow plan-history">
            <span>{t('plan.history')}</span>
            <select value={shown ?? ''} onChange={(e) => setSelected(e.target.value)}>
              {plans.map((p) => (
                <option key={p.id} value={p.id}>
                  {formatDateTime(new Date(p.createdAt))} · {summary(p, t)}
                </option>
              ))}
            </select>
          </label>
        )}
        {plan === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {current && <PlanView plan={current} campaignId={campaignId} />}
      </details>
    </section>
  );
}

function summary(p: Plan, t: (key: MessageKey) => string) {
  return `${t('plan.coveredOf').replace('{covered}', String(p.coveredGaps)).replace('{total}', String(p.totalGaps))} · ${t('planner.minutes').replace('{minutes}', String(p.expectedMinutes))}${p.approvedAt ? ` · ${t('plan.approvedTag')}` : ''}`;
}

function PlanView({ plan, campaignId }: { plan: Plan; campaignId: string }) {
  const { t, formatDateTime } = useI18n();

  if (!plan.result || !plan.snapshot) return null;

  const gaps = new Map(plan.snapshot.gaps.map((g) => [g.id, g]));
  const installations = new Map(plan.snapshot.gaps.map((g) => [g.installationId, g.installationExternalId]));
  const where = (installationId: string | null) => (installationId ? (installations.get(installationId) ?? '—') : null);
  const settings = [
    plan.minutesBudget === null ? t('plan.noBudget') : t('plan.budgetOf').replace('{minutes}', String(plan.minutesBudget)),
    plan.allowCustomerContact ? t('plan.contactYes') : t('plan.contactNo'),
    plan.allowOfflineReports ? t('plan.offlineYes') : t('plan.offlineNo'),
  ].join(' · ');

  return (
    <div className="plan">
      <dl className="tiles plan-tiles">
        <div className="tile">
          <dt>{t('plan.coverage')}</dt>
          <dd>
            {plan.coveredGaps} / {plan.totalGaps}
          </dd>
        </div>
        <div className="tile">
          <dt>{t('plan.cost')}</dt>
          <dd>{t('planner.minutes').replace('{minutes}', String(plan.expectedMinutes))}</dd>
        </div>
        <div className="tile">
          <dt>{t('plan.steps')}</dt>
          <dd>{plan.result.steps.length}</dd>
        </div>
        <div className={plan.result.uncovered.length > 0 ? 'tile tile--alert' : 'tile'}>
          <dt>{t('plan.open')}</dt>
          <dd>{plan.result.uncovered.length}</dd>
        </div>
      </dl>

      <p className="plan-mode">
        {plan.mode === 'optimal' ? (
          <span className="status status-ok">{t('plan.mode.optimal')}</span>
        ) : (
          <span className="status status-review">{t('plan.mode.heuristic')}</span>
        )}{' '}
        <span className="hint">
          {plan.mode === 'optimal' ? t('plan.mode.optimalHint') : t(`plan.heuristic.${plan.heuristicReason ?? 'time_limit'}` as MessageKey)}
        </span>
      </p>
      <p className="hint">
        {settings} ·{' '}
        {t('plan.computedAt')
          .replace('{time}', formatDateTime(new Date(plan.computedAt ?? plan.createdAt)))
          .replace('{ms}', String(plan.elapsedMs ?? 0))}
      </p>

      {plan.result.steps.length > 0 && (
        <div className="subsection">
          <h3>{t('plan.stepsTitle')}</h3>
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('planner.action')}</th>
                  <th scope="col">{t('planner.for')}</th>
                  <th scope="col">{t('planner.cost')}</th>
                  <th scope="col">{t('plan.why')}</th>
                </tr>
              </thead>
              <tbody>
                {plan.result.steps.map((s) => {
                  const installation = where(s.installationId);
                  const kinds = [...new Set(s.newGapIds.map((id) => gaps.get(id)?.resolution).filter((r) => r !== undefined))];
                  return (
                    <tr key={s.candidateId}>
                      <td data-label={t('planner.action')}>{s.actionName}</td>
                      <td data-label={t('planner.for')}>{installation ? <span className="mono">{installation}</span> : t('planner.allMatching')}</td>
                      <td data-label={t('planner.cost')}>
                        {t('planner.minutes').replace('{minutes}', String(s.minutes))}
                        {s.waitHours !== null && <span className="hint observation__sub">{t('plan.wait').replace('{hours}', String(s.waitHours))}</span>}
                      </td>
                      <td data-label={t('plan.why')}>
                        {t('plan.covers')
                          .replace('{count}', String(s.newGapIds.length))
                          .replace('{kinds}', kinds.map((k) => t(`planner.resolution.${k}` as MessageKey).toLowerCase()).join(', '))}
                        <span className="hint observation__sub">
                          {s.alternativeCandidateIds.length > 0
                            ? t('plan.alternatives').replace('{count}', String(s.alternativeCandidateIds.length))
                            : t('plan.onlyChoice')}
                        </span>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      )}

      {plan.result.uncovered.length > 0 && (
        <div className="subsection">
          <h3>{t('plan.uncoveredTitle')}</h3>
          <ul className="catalog">
            {plan.result.uncovered.map((u) => {
              const g = gaps.get(u.gapId);
              return (
                <li key={u.gapId} className="catalog__item">
                  <span>
                    {g ? (
                      <Link href={`/installations/${g.installationId}`} className="mono">
                        {g.installationExternalId}
                      </Link>
                    ) : (
                      <span className="mono">{u.gapId}</span>
                    )}
                    {g?.nodeExternalId && <span className="mono"> · {g.nodeExternalId}</span>}
                    {g && <span> · {t(`gap.reason.${g.reason}` as MessageKey)}</span>}
                  </span>
                  <span className="observation__sub">
                    {t(`plan.uncovered.${u.reason}` as MessageKey)}
                    {u.exclusionReasons.length > 0 && ` ${u.exclusionReasons.map((r) => t(`planner.exclusion.${r}` as MessageKey)).join(' ')}`}
                  </span>
                </li>
              );
            })}
          </ul>
        </div>
      )}

      {plan.approvedAt && (
        <p>
          <span className="status status-ok">{t('plan.approvedTag')}</span> {t('plan.approvedAt').replace('{time}', formatDateTime(new Date(plan.approvedAt)))}{' '}
          <Link href={`/campaigns/${campaignId}?tab=tasks`}>{t('plan.toTasks')}</Link>
        </p>
      )}
    </div>
  );
}
