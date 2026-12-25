// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import type * as plannerApi from '../api/planner';
import type { Plan } from '../api/planner';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

export type PlanClient = Pick<typeof plannerApi, 'computePlan' | 'listPlans' | 'getPlan' | 'approvePlan'>;

/** How often a plan that is still computing is read again; the page stays usable meanwhile (T-PL-03). */
export const pollMs = 1000;

/**
 * Verification plan of a campaign (FR-052–055, WF-04 steps 3–5): settings, the computed plan with its explanation,
 * earlier plans, and approval into campaign tasks. A stale plan has to be computed again before approval.
 */
export function PlanPanel({
  tenant,
  client,
  campaignId,
  canEdit,
  onApproved,
}: {
  tenant: Membership;
  client: PlanClient;
  campaignId: string;
  canEdit: boolean;
  /** Approval made tasks in the campaign, so the page around has to read them. */
  onApproved?: () => void;
}) {
  const { t, formatDateTime } = useI18n();
  const [plans, setPlans] = useState<Plan[] | null>(null);
  const [listVersion, setListVersion] = useState(0);
  const [selected, setSelected] = useState<string | null>(null);
  const [plan, setPlan] = useState<Plan | 'failed' | null>(null);
  const [tick, setTick] = useState(0);
  const [budget, setBudget] = useState('');
  const [contact, setContact] = useState(false);
  const [offline, setOffline] = useState(false);
  const [shown, setShown] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ text: string; alert: boolean } | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listPlans(tenant.tenantId, campaignId, controller.signal).then(
      (page) => {
        setPlans(page.items);
        setSelected((current) => current ?? page.items[0]?.id ?? null);
      },
      () => !controller.signal.aborted && setPlans([]),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, campaignId, listVersion]);

  useEffect(() => {
    if (!selected) return;
    const controller = new AbortController();
    let timer: ReturnType<typeof setTimeout> | undefined;
    client.getPlan(tenant.tenantId, selected, controller.signal).then(
      (p) => {
        setPlan(p);
        if (p.status === 'computing') timer = setTimeout(() => setTick((n) => n + 1), pollMs);
        else setPlans((list) => list?.map((x) => (x.id === p.id ? { ...p, snapshot: null, result: null } : x)) ?? list);
      },
      () => !controller.signal.aborted && setPlan('failed'),
    );
    return () => {
      controller.abort();
      if (timer) clearTimeout(timer);
    };
  }, [client, tenant.tenantId, selected, tick]);

  const compute = (settings: plannerApi.PlanSettings) => {
    setBusy(true);
    client.computePlan(tenant.tenantId, campaignId, settings).then(
      (accepted) => {
        setBusy(false);
        setMessage(null);
        setSelected(accepted.plan.id);
        setPlan(accepted.plan);
        setListVersion((v) => v + 1);
      },
      () => {
        setBusy(false);
        setMessage({ text: t('plan.computeFailed'), alert: true });
      },
    );
  };

  const submit = (e: FormEvent) => {
    e.preventDefault();
    const minutes = budget.trim() === '' ? undefined : Number(budget);
    if (minutes !== undefined && (!Number.isInteger(minutes) || minutes < 0)) {
      setMessage({ text: t('plan.budgetInvalid'), alert: true });
      return;
    }
    compute({ minutesBudget: minutes, allowCustomerContact: contact, allowOfflineReports: offline });
  };

  const approve = (id: string) => {
    setBusy(true);
    client.approvePlan(tenant.tenantId, id).then(
      (a) => {
        setBusy(false);
        setMessage({ text: t('plan.approved').replace('{created}', String(a.created)).replace('{reused}', String(a.reused)), alert: false });
        setTick((n) => n + 1);
        onApproved?.();
      },
      (err: unknown) => {
        setBusy(false);
        setMessage({ text: err instanceof ApiError && err.status === 409 ? t('plan.approveStale') : t('plan.approveFailed'), alert: true });
        setTick((n) => n + 1);
      },
    );
  };

  const current = plan && plan !== 'failed' && plan.id === selected ? plan : null;
  // The form starts from the settings of the plan below it, so the two never say different things.
  if (current && current.id !== shown) {
    setShown(current.id);
    setBudget(current.minutesBudget === null ? '' : String(current.minutesBudget));
    setContact(current.allowCustomerContact);
    setOffline(current.allowOfflineReports);
  }

  return (
    <>
      <p className="hint">{t('plan.lead')}</p>
      {canEdit && (
        <form className="form-inline plan-settings" onSubmit={submit}>
          <label className="field field--narrow">
            <span>{t('plan.budget')}</span>
            <input inputMode="numeric" value={budget} placeholder={t('plan.noBudget')} onChange={(e) => setBudget(e.target.value)} />
          </label>
          <div className="check-row">
            <label className="check">
              <input type="checkbox" checked={contact} onChange={(e) => setContact(e.target.checked)} />
              {t('plan.allowContact')}
            </label>
            <label className="check">
              <input type="checkbox" checked={offline} onChange={(e) => setOffline(e.target.checked)} />
              {t('plan.allowOffline')}
            </label>
          </div>
          <button type="submit" className="button-primary" disabled={busy}>
            {t('plan.compute')}
          </button>
        </form>
      )}

      {message && (
        <p className={message.alert ? 'notice' : 'hint plan-message'} role={message.alert ? 'alert' : 'status'}>
          {message.text}
        </p>
      )}

      {plans !== null && plans.length === 0 && <p className="hint">{t('plan.none')}</p>}
      {plans !== null && plans.length > 1 && (
        <label className="field field--narrow plan-history">
          <span>{t('plan.history')}</span>
          <select value={selected ?? ''} onChange={(e) => setSelected(e.target.value)}>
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
      {current && (
        <PlanView
          plan={current}
          canEdit={canEdit}
          busy={busy}
          campaignId={campaignId}
          onApprove={() => approve(current.id)}
          onRecompute={() =>
            compute({
              minutesBudget: current.minutesBudget ?? undefined,
              allowCustomerContact: current.allowCustomerContact,
              allowOfflineReports: current.allowOfflineReports,
            })
          }
        />
      )}
    </>
  );
}

function summary(p: Plan, t: (key: MessageKey) => string) {
  if (p.status === 'computing') return t('plan.computing');
  if (p.status === 'failed') return t('plan.failed');
  return `${t('plan.coveredOf').replace('{covered}', String(p.coveredGaps)).replace('{total}', String(p.totalGaps))} · ${t('planner.minutes').replace('{minutes}', String(p.expectedMinutes))}${p.approvedAt ? ` · ${t('plan.approvedTag')}` : ''}`;
}

function PlanView({
  plan,
  canEdit,
  busy,
  campaignId,
  onApprove,
  onRecompute,
}: {
  plan: Plan;
  canEdit: boolean;
  busy: boolean;
  campaignId: string;
  onApprove: () => void;
  onRecompute: () => void;
}) {
  const { t, formatDateTime } = useI18n();

  if (plan.status === 'computing')
    return (
      <p className="hint plan-computing" role="status">
        {t('plan.computingLong')}
      </p>
    );
  if (plan.status === 'failed' || !plan.result || !plan.snapshot)
    return (
      <p className="notice" role="alert">
        {t('plan.failed')} {plan.failure}
      </p>
    );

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
      {plan.stale && (
        <div className="notice plan-stale" role="alert">
          <p>{t('plan.stale')}</p>
          {canEdit && (
            <button type="button" className="button-secondary" disabled={busy} onClick={onRecompute}>
              {t('plan.recompute')}
            </button>
          )}
        </div>
      )}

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

      <div className="plan-approve">
        {plan.approvedAt ? (
          <p>
            <span className="status status-ok">{t('plan.approvedTag')}</span>{' '}
            {t('plan.approvedAt').replace('{time}', formatDateTime(new Date(plan.approvedAt)))}{' '}
            <Link href={`/campaigns/${campaignId}?tab=tasks`}>{t('plan.toTasks')}</Link>
          </p>
        ) : (
          canEdit &&
          !plan.stale &&
          plan.result.steps.length > 0 && (
            <button type="button" className="button-primary" disabled={busy} onClick={onApprove}>
              {t('plan.approve').replace('{count}', String(plan.result.steps.length))}
            </button>
          )
        )}
        <p className="hint">{t(plan.result.steps.length > 0 ? 'plan.approveHint' : 'plan.noSteps')}</p>
      </div>
    </div>
  );
}
