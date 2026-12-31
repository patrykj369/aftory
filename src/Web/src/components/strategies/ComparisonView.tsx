// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState, type ReactNode } from 'react';
import type { PatchBranchPlan, PatchComparisonDocument, PatchEffort, PatchEffortKey, PatchStrategy } from '../../api/patchStrategies';
import { useI18n } from '../../i18n/I18nProvider';
import type { MessageKey } from '../../i18n/messages';
import { Link } from '../../router';
import { useShown } from '../ShowMore';
import { TechnicalDetails } from '../TechnicalDetails';

const groupTag = {
  covered_in_branch: 'verified',
  covered_by_move: 'verified',
  needs_environment: 'review',
  undecided: 'unknown',
  not_covered: 'review',
} as const;

export function useStrategyName() {
  const { t } = useI18n();
  return (s: Pick<PatchStrategy, 'key' | 'name' | 'template'>) => s.name ?? (s.template ? t(`strategy.template.${s.template}`) : s.key);
}

const deadlineTag = { none: 'info', meets: 'verified', misses: 'review', uncertain: 'unknown' } as const;

/** Strategies side by side, the installations each one leaves, and what the numbers stand on (docs/116 §9). */
export function ComparisonView({ document: d }: { document: PatchComparisonDocument }) {
  const { t, tn, formatDate } = useI18n();
  const nameOf = useStrategyName();
  const [chosen, setChosen] = useState<string | null>(null);
  const strategies = d.strategies;
  const open = strategies.find((s) => s.key === chosen) ?? strategies.find((s) => s.key === d.recommended) ?? strategies[0];
  const best = strategies.find((s) => s.key === d.recommended);

  // What a person can do about the installations left out: each cause has its own place.
  const waits = new Set(open?.open.map((o) => o.reason));

  const amount = (n: number) => n.toLocaleString(undefined, { maximumFractionDigits: 1 });
  const span = (from: number, to: number) => (from === to ? amount(from) : `${amount(from)}–${amount(to)}`);
  const missing = (k: PatchEffortKey) => (k.branch ? `${t(`strategy.item.${k.item}`)} (${k.branch})` : t(`strategy.item.${k.item}`));
  const effort = (e: PatchEffort) =>
    e.missing.length === 0 ? (
      t('strategy.hours').replace('{n}', span(e.from, e.to))
    ) : (
      <>
        {e.from === 0 && e.to === 0 ? t('strategy.unknown') : t('strategy.atLeast').replace('{n}', amount(e.from))}
        <span className="observation__sub">{t('strategy.missingList').replace('{list}', e.missing.map(missing).join(', '))}</span>
      </>
    );
  const plan = (p: PatchBranchPlan) => (
    <>
      {p.action === 'move_to' ? t('strategy.action.moveTo').replace('{channel}', p.moveTo ?? '') : t(`strategy.action.${p.action}`)}
      {p.reason && <span className="observation__sub">{p.reason}</span>}
    </>
  );

  const rows: { label: ReactNode; cell: (s: PatchStrategy) => ReactNode }[] = [
    ...d.branches.map((b) => ({
      label: <span className="mono">{b.name}</span>,
      cell: (s: PatchStrategy) => {
        const p = s.branches.find((x) => x.branch === b.name);
        return p ? plan(p) : '—';
      },
    })),
    {
      label: t('strategy.reached'),
      cell: (s) => (
        <>
          <strong>{t('strategy.ofAll').replace('{n}', String(s.covered)).replace('{all}', String(d.scope.installations))}</strong>
          <span className="observation__sub">{tn('strategy.customers', s.coveredCustomers)}</span>
          {s.coveredDeclared > 0 && <span className="observation__sub">{tn('strategy.declared', s.coveredDeclared)}</span>}
        </>
      ),
    },
    {
      label: t('strategy.production'),
      cell: (s) => t('strategy.ofAll').replace('{n}', String(s.coveredProduction)).replace('{all}', String(d.scope.production)),
    },
    { label: t('strategy.group.needs_environment'), cell: (s) => s.groups.needs_environment ?? 0 },
    { label: t('strategy.group.undecided'), cell: (s) => s.groups.undecided ?? 0 },
    { label: t('strategy.group.not_covered'), cell: (s) => s.groups.not_covered ?? 0 },
    { label: t('strategy.effort'), cell: (s) => <strong>{effort(s.total)}</strong> },
    { label: t('strategy.effort.engineering'), cell: (s) => effort(s.engineering) },
    { label: t('strategy.effort.maintenance'), cell: (s) => effort(s.maintenance) },
    { label: t('strategy.effort.rollout'), cell: (s) => effort(s.rollout) },
    { label: t('strategy.effort.service'), cell: (s) => effort(s.service) },
    {
      label: t('strategy.time'),
      cell: ({ time }) => (
        <>
          {time.weeksFrom === null || time.weeksTo === null ? t('strategy.unknown') : t('strategy.weeks').replace('{n}', span(time.weeksFrom, time.weeksTo))}
          {time.missingCapacity.length > 0 && (
            <span className="observation__sub">
              {t('strategy.missingCapacity').replace('{list}', time.missingCapacity.map((x) => t(`strategy.team.${x}`)).join(', '))}
            </span>
          )}
          {time.deadline !== 'none' && <span className={`tag tag--flush tag--${deadlineTag[time.deadline]}`}>{t(`strategy.deadline.${time.deadline}`)}</span>}
        </>
      ),
    },
    { label: t('strategy.fixedBranches'), cell: (s) => s.fixedBranches },
  ];

  return (
    <>
      <div className={`strategy-verdict strategy-verdict--${d.verdict}`} role="status">
        <strong>{best ? t('strategy.recommended').replace('{name}', nameOf(best)) : t(`strategy.verdict.${d.verdict}`)}</strong>
        {best && <p>{t('strategy.recommendedWhy')}</p>}
        {d.missing.length > 0 && (
          <ul>
            {d.missing.map((m) => (
              <li key={m}>{t(`strategy.missing.${m}`).replace('{limit}', String(d.undecidedLimitPercent))}</li>
            ))}
          </ul>
        )}
      </div>
      <p className="hint">
        {tn('strategy.scope', d.scope.installations).replace('{production}', String(d.scope.production))}
        {d.scope.leftOut > 0 && ` ${tn('strategy.leftOut', d.scope.leftOut)}`} {t('strategy.starts').replace('{date}', formatDate(new Date(d.startsOn)))}
        {d.deadline && ` ${t('strategy.until').replace('{date}', formatDate(new Date(d.deadline)))}`}
      </p>
      {d.scope.truncated && <p className="notice">{t('readiness.truncated')}</p>}
      {strategies.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack strategy-table">
            <thead>
              <tr>
                <th scope="col">{t('strategy.aspect')}</th>
                {strategies.map((s) => (
                  <th scope="col" key={s.key}>
                    {nameOf(s)}
                    {s.key === d.recommended && <span className="tag tag--flush tag--verified">{t('strategy.tagRecommended')}</span>}
                    {s.dominated && <span className="tag tag--flush tag--unknown">{t('strategy.tagDominated')}</span>}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((r, n) => (
                <tr key={n}>
                  <th scope="row">{r.label}</th>
                  {strategies.map((s) => (
                    <td key={s.key} data-label={nameOf(s)}>
                      {r.cell(s)}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {d.notBuilt.length > 0 && (
        <ul className="hint strategy-notes">
          {d.notBuilt.map((x) => (
            <li key={x.template}>
              {t(`strategy.template.${x.template}`)}: {t(`strategy.notBuilt.${x.reason}`)}
              {x.sameAs && ` ${nameOf(strategies.find((s) => s.key === x.sameAs) ?? { key: x.sameAs, name: null, template: null })}`}
            </li>
          ))}
        </ul>
      )}
      {open && (
        <div className="subsection">
          <h3>{t('strategy.open')}</h3>
          {strategies.length > 1 && (
            <div className="segmented" role="group" aria-label={t('strategy.open')}>
              {strategies.map((s) => (
                <button key={s.key} type="button" className="segmented__option" aria-pressed={s.key === open.key} onClick={() => setChosen(s.key)}>
                  {nameOf(s)} ({s.open.length})
                </button>
              ))}
            </div>
          )}
          <OpenInstallations strategy={open} />
          {waits.size > 0 && (
            <ul className="strategy-notes">
              {waits.has('path_not_described') && (
                <li>
                  {t('strategy.next.path')} <Link href={`/products/${d.product.id}?tab=upgrades`}>{t('readiness.openPolicy')}</Link>
                </li>
              )}
              {waits.has('release_unknown') && (
                <li>
                  {t('strategy.next.measure')} <Link href="/planner">{t('nav.planner')}</Link>
                </li>
              )}
              {waits.has('data_missing') && (
                <li>
                  {t('strategy.next.data')} <Link href={`/installations/upgrades?product=${d.product.id}`}>{t('readiness.title')}</Link>
                </li>
              )}
            </ul>
          )}
        </div>
      )}
      <details className="details">
        <summary>{t('strategy.assumptions')}</summary>
        <ul className="strategy-notes">
          {d.assumptions.map((a) => (
            <li key={a}>{t(`strategy.assumption.${a}` as MessageKey)}</li>
          ))}
        </ul>
      </details>
      <TechnicalDetails
        items={[
          { label: t('strategy.lifecycleRevision'), value: d.lifecycleRevision ?? '—' },
          { label: t('strategy.upgradeRevision'), value: d.upgradePolicyRevision ?? '—' },
          { label: t('details.algorithm'), value: <span className="mono">{d.algorithm}</span> },
          { label: t('upgrade.inputHash'), value: <span className="mono">{d.inputSha256}</span> },
        ]}
      />
    </>
  );
}

function OpenInstallations({ strategy: s }: { strategy: PatchStrategy }) {
  const { t } = useI18n();
  const { shown, more } = useShown(s.open, s.key);
  if (s.open.length === 0) return <p className="hint">{t('strategy.openNone')}</p>;
  return (
    <>
      <div className="table-wrap">
        <table className="table table--stack">
          <thead>
            <tr>
              <th scope="col">{t('base.installation')}</th>
              <th scope="col">{t('strategy.state')}</th>
              <th scope="col">{t('strategy.why')}</th>
            </tr>
          </thead>
          <tbody>
            {shown.map((i) => (
              <tr key={i.installationId}>
                <th scope="row">
                  <Link href={`/installations/${i.installationId}?tab=updates`} className="mono">
                    {i.installationExternalId}
                  </Link>
                  <span className="observation__sub">
                    {i.customerName}
                    {i.production && `, ${t('strategy.isProduction')}`}
                  </span>
                </th>
                <td data-label={t('strategy.state')}>
                  <span className={`tag tag--flush tag--${groupTag[i.group]}`}>{t(`strategy.group.${i.group}`)}</span>
                </td>
                <td data-label={t('strategy.why')}>
                  {t(`strategy.reason.${i.reason}`)}
                  {i.gap && i.gap !== 'none' && <span className="observation__sub">{t(`fact.gap.${i.gap}` as MessageKey)}</span>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {more}
    </>
  );
}
