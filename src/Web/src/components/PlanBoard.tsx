// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useId, useMemo, useState, type CSSProperties, type ReactNode } from 'react';
import type { CompanyCheck, CompanyGap, CompanyPlanner, CompanyPoint } from '../api/planner';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { PlanCables, type Cable } from './PlanCables';

/** What the planner shows first when nobody has chosen a time: two hours of work, or less when less is enough. */
const FIRST = 120;
export const ROWS = 9;

const nothing: CompanyPoint = { budgetMinutes: 0, minutes: 0, covered: 0, mode: 'optimal', checkIds: [] };
const whole = (points: CompanyPoint[]) => points[points.length - 1]?.budgetMinutes ?? 0;

/** "45 min", "2 h 15 min": the same in every language of the product. */
export function duration(minutes: number): string {
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return h === 0 ? `${m} min` : m === 0 ? `${h} h` : `${h} h ${m} min`;
}

/** What the board needs; the planner of the organisation and a drill both have it. */
export type Planned = Pick<CompanyPlanner, 'gaps' | 'checks' | 'points' | 'stepMinutes'>;

/**
 * Time, what it buys, and light from the actions to the installations (PSCP-143). Every selection comes from the server;
 * moving the time only picks one of them. What the selection leaves out stays on the page with its reason.
 */
export function PlanBoard({
  view,
  minutes,
  contact,
  offline,
  onMinutes,
  onContact,
  onOffline,
  footer,
  children,
}: {
  view: Planned;
  minutes: number;
  /** What the plan may use; without them the board does not ask. */
  contact?: boolean;
  offline?: boolean;
  onMinutes: (n: number) => void;
  onContact?: (on: boolean) => void;
  onOffline?: (on: boolean) => void;
  /** Stands under the board, inside its panel. */
  footer: (point: CompanyPoint, steps: CompanyCheck[]) => ReactNode;
  /** Panels between the board and what the plan leaves out. */
  children?: (point: CompanyPoint, steps: CompanyCheck[], planned: ReadonlySet<string>) => ReactNode;
}) {
  const { t } = useI18n();
  const [hot, setHot] = useState<number | null>(null);
  const [all, setAll] = useState(false);
  const { points, stepMinutes: step } = view;
  const most = whole(points);
  const [chosen, setChosen] = useState(minutes);
  const budget = Math.min(chosen || Math.min(FIRST, most), most);
  const point = points.reduce((a, b) => (b.budgetMinutes <= budget ? b : a), nothing);

  // The address follows the slider a moment later: browsers limit how often a page may rewrite it.
  useEffect(() => {
    if (chosen === minutes || chosen === 0) return;
    const timer = setTimeout(() => onMinutes(chosen), 300);
    return () => clearTimeout(timer);
  }, [chosen, minutes, onMinutes]);

  const checks = useMemo(() => new Map(view.checks.map((c) => [c.id, c])), [view]);
  const steps = point.checkIds.flatMap((x) => checks.get(x) ?? []);
  const planned = new Set(steps.flatMap((c) => c.gapIds));
  const next = points.find((p) => p.covered > point.covered);

  const actions = useMemo(() => groupBy(view.checks, (c) => c.actionId), [view]);
  const sites = useMemo(
    () =>
      groupBy(view.gaps, (g) => g.installationId).sort(
        (a, b) => b.items.length - a.items.length || a.first.installationExternalId.localeCompare(b.first.installationExternalId),
      ),
    [view],
  );
  const shown = useMemo(() => (all ? sites : sites.slice(0, ROWS)), [all, sites]);
  const left = view.gaps.filter((g) => !planned.has(g.id));
  const why = new Map<MessageKey, typeof left>();
  for (const g of left) {
    const keys: MessageKey[] = g.coverable
      ? ['gaps.why.time']
      : g.exclusionReasons.length > 0
        ? g.exclusionReasons.map((r) => `planner.exclusion.${r}` as MessageKey)
        : ['plan.uncovered.no_candidate'];
    for (const k of keys) why.set(k, [...(why.get(k) ?? []), g]);
  }

  return (
    <>
      <section className="panel gapplan" aria-labelledby="gaps-time">
        <div className="gapplan__top">
          <div className="gapplan__time">
            <div className="gapplan__label">
              <label id="gaps-time" htmlFor="gaps-range">
                {t('gaps.time')}
              </label>
              <output htmlFor="gaps-range">{duration(budget)}</output>
            </div>
            <Curve points={points} budget={budget} total={view.gaps.length} onPick={setChosen} />
            <input
              id="gaps-range"
              className="range"
              type="range"
              min={0}
              max={most}
              step={step}
              value={budget}
              disabled={most === 0}
              onChange={(e) => setChosen(Math.max(step, Number(e.target.value)))}
              aria-valuetext={`${duration(budget)}. ${t('gaps.closed')}: ${point.covered} / ${view.gaps.length}`}
              style={{ '--fill': `${most === 0 ? 0 : (budget / most) * 100}%` } as CSSProperties}
            />
            <p className="hint gapplan__next" role="status">
              {next
                ? t('gaps.next')
                    .replace('{time}', duration(next.budgetMinutes - budget))
                    .replace('{count}', String(next.covered - point.covered))
                : t('gaps.nextNone')}
            </p>
          </div>
          <div className="gapplan__side">
            <dl className="gapplan__sums">
              <div>
                <dt>{t('gaps.closed')}</dt>
                <dd>
                  {point.covered}
                  <small> / {view.gaps.length}</small>
                </dd>
              </div>
              <div>
                <dt>{t('gaps.work')}</dt>
                <dd>{duration(point.minutes)}</dd>
              </div>
              <div>
                <dt>{t('gaps.checks')}</dt>
                <dd>{point.checkIds.length}</dd>
              </div>
            </dl>
            {onContact && onOffline && (
              <div className="check-row">
                <label className="check">
                  <input type="checkbox" checked={contact} onChange={(e) => onContact(e.target.checked)} />
                  {t('plan.allowContact')}
                </label>
                <label className="check">
                  <input type="checkbox" checked={offline} onChange={(e) => onOffline(e.target.checked)} />
                  {t('plan.allowOffline')}
                </label>
              </div>
            )}
          </div>
        </div>

        {actions.length === 0 ? (
          <p className="notice">
            {t('gaps.noChecks')} <Link href="/settings/actions">{t('planner.catalog')}</Link>
          </p>
        ) : (
          <div className="gapplan__board">
            <div className="gapplan__col">
              <p id="gaps-actions">{t('gaps.whatToDo')}</p>
              <ul aria-labelledby="gaps-actions">
                {actions.map((group, i) => {
                  const mine = group.items.filter((c) => point.checkIds.includes(c.id));
                  const time = mine.reduce((n, c) => n + c.minutes, 0);
                  return (
                    <li
                      key={group.first.actionId}
                      className={mine.length > 0 ? 'is-on' : undefined}
                      onPointerEnter={() => setHot(i)}
                      onPointerLeave={() => setHot(null)}
                    >
                      <span className="gapplan__name">{group.first.actionName}</span>
                      <span className="gapplan__meta">
                        {mine.length === 0
                          ? t('gaps.notChosen')
                          : group.first.installationId === null
                            ? duration(time)
                            : t('gaps.times')
                                .replace('{n}', String(mine.length))
                                .replace('{all}', String(group.items.length))
                                .replace('{time}', duration(time))}
                        {group.first.requiresCustomerContact && ` · ${t('gaps.contact')}`}
                      </span>
                      <i data-plug="check" aria-hidden="true" />
                    </li>
                  );
                })}
              </ul>
            </div>
            <BoardCables view={view} actions={actions} sites={shown} checkIds={point.checkIds} hot={hot} />
            <div className="gapplan__col gapplan__col--gaps">
              <p id="gaps-sites">{t('gaps.where')}</p>
              <ul aria-labelledby="gaps-sites">
                {shown.map((site) => {
                  const covered = site.items.filter((g) => planned.has(g.id)).length;
                  return (
                    <li key={site.first.installationId} className={covered === site.items.length ? 'is-on' : covered > 0 ? 'is-part' : undefined}>
                      <i data-plug="gap" aria-hidden="true" />
                      <Link href={`/installations/${site.first.installationId}`} className="gapplan__name">
                        {site.first.installationExternalId}
                      </Link>
                      <span className="gapplan__meta">{t('gaps.planned').replace('{n}', String(covered)).replace('{all}', String(site.items.length))}</span>
                    </li>
                  );
                })}
              </ul>
              {sites.length > ROWS && (
                <button type="button" className="button-secondary" onClick={() => setAll(!all)}>
                  {all ? t('gaps.fewer') : t('gaps.more').replace('{n}', String(sites.length - ROWS))}
                </button>
              )}
            </div>
          </div>
        )}

        {footer(point, steps)}
      </section>

      {children?.(point, steps, planned)}

      {left.length > 0 && (
        <section className="panel" aria-labelledby="gaps-left">
          <h2 id="gaps-left">{t('plan.uncoveredTitle')}</h2>
          <ul className="catalog">
            {[...why].map(([key, gaps]) => {
              const where = [...new Map(gaps.map((g) => [g.installationId, g.installationExternalId]))];
              return (
                <li key={key} className="catalog__item">
                  <span>
                    <strong>{gaps.length}</strong> · {t(key)}
                  </span>
                  <span className="observation__sub">
                    {where.slice(0, 5).map(([i, name], n) => (
                      <span key={i}>
                        {n > 0 && ', '}
                        <Link href={`/installations/${i}`}>{name}</Link>
                      </span>
                    ))}
                    {where.length > 5 && ` ${t('gaps.andMore').replace('{n}', String(where.length - 5))}`}
                  </span>
                </li>
              );
            })}
          </ul>
        </section>
      )}
    </>
  );
}

/** One cable from an action to every installation on the board it can help, lit when the selection sends it there. */
function BoardCables({
  view,
  actions,
  sites,
  checkIds,
  hot,
}: {
  view: Planned;
  actions: Group<CompanyCheck>[];
  sites: Group<CompanyGap>[];
  checkIds: string[];
  hot: number | null;
}) {
  const links = useMemo<Cable[]>(() => {
    const selected = new Set(checkIds);
    const installationOf = new Map(view.gaps.map((g) => [g.id, g.installationId]));
    const rows = new Map(sites.map((s, i) => [s.first.installationId, i]));
    return actions.flatMap((group, from) => {
      const reach = new Map<number, boolean>();
      for (const c of group.items)
        for (const g of c.gapIds) {
          const to = rows.get(installationOf.get(g) ?? '');
          if (to !== undefined) reach.set(to, (reach.get(to) ?? false) || selected.has(c.id));
        }
      return [...reach].sort(([a], [b]) => a - b).map(([to, on]) => ({ from, to, on }));
    });
  }, [view, actions, sites, checkIds]);
  return <PlanCables links={links} hot={hot} />;
}

/** What each amount of time buys. The slider below says the same in words, so the drawing is only for the eye. */
function Curve({ points, budget, total, onPick }: { points: CompanyPoint[]; budget: number; total: number; onPick: (n: number) => void }) {
  const clip = useId();
  const most = whole(points);
  if (most === 0) return null;
  const x = (n: number) => (n / most) * 1000;
  const y = (n: number) => 100 - (n / total) * 96;
  const line = points.map((p, i) => `${i === 0 ? `M0 ${y(p.covered)}` : `H${x(p.budgetMinutes)} V${y(p.covered)}`}`).join(' ');

  return (
    <svg
      className="gapplan__curve"
      viewBox="0 0 1000 100"
      preserveAspectRatio="none"
      aria-hidden="true"
      onPointerDown={(e) => {
        const box = e.currentTarget.getBoundingClientRect();
        const wanted = ((e.clientX - box.left) / box.width) * most;
        const nearest = points
          .slice(1)
          .reduce((a, b) => (Math.abs(b.budgetMinutes - wanted) < Math.abs(a.budgetMinutes - wanted) ? b : a), points[0] ?? nothing);
        onPick(nearest.budgetMinutes || (points[1] ?? nothing).budgetMinutes);
      }}
    >
      <clipPath id={clip}>
        <rect x="0" y="0" width={x(budget)} height="100" />
      </clipPath>
      <path className="gapplan__area" d={`${line} V100 H0 Z`} />
      <path className="gapplan__area is-on" d={`${line} V100 H0 Z`} clipPath={`url(#${clip})`} />
      <path className="gapplan__line" d={line} />
    </svg>
  );
}

interface Group<T> {
  first: T;
  items: T[];
}

function groupBy<T>(items: readonly T[], key: (item: T) => string): Group<T>[] {
  const groups = new Map<string, Group<T>>();
  for (const item of items) {
    const group = groups.get(key(item));
    if (group) group.items.push(item);
    else groups.set(key(item), { first: item, items: [item] });
  }
  return [...groups.values()];
}
