// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import type { ReleaseName } from '../api/knownIssues';
import type { InstallationUpgrade, UpgradeNeed, UpgradeObstacle, UpgradeOutcome, UpgradePath, UpgradeStep } from '../api/upgrades';
import { useI18n } from '../i18n/I18nProvider';
import { rangeText } from './ComponentRanges';

type Words = (key: MessageKey) => string;

/** One look per result, the same in every place that shows it: the word says it, the colour only helps. */
export const outcomeLook: Record<UpgradeOutcome, 'verified' | 'info' | 'review' | 'unknown'> = {
  at_target: 'verified',
  direct: 'verified',
  via_intermediate: 'info',
  environment_first: 'review',
  insufficient_data: 'unknown',
  no_confirmed_path: 'review',
};

/** The colour of a count that is not zero (styles.css, count-filter--…). */
export const outcomeCount: Record<UpgradeOutcome, 'resolved' | 'undecided' | 'plain'> = {
  at_target: 'resolved',
  direct: 'resolved',
  via_intermediate: 'plain',
  environment_first: 'undecided',
  insufficient_data: 'undecided',
  no_confirmed_path: 'undecided',
};

export function OutcomeTag({ outcome, basis }: { outcome: UpgradeOutcome; basis: 'confirmed' | 'declared' }) {
  const { t } = useI18n();
  return (
    <>
      <span className={`tag tag--flush tag--${outcomeLook[outcome]}`}>{t(`upgrade.outcome.${outcome}`)}</span>
      {basis === 'declared' && <span className="observation__sub">{t('upgrade.basisDeclared')}</span>}
    </>
  );
}

const productText = (p: NonNullable<UpgradeNeed['product']>, t: Words) =>
  p.productName
    ? t('upgrade.needProduct')
        .replace('{product}', p.productName)
        .replace('{versions}', p.versions.join(t('upgrade.or')))
    : t('upgrade.needHidden');

/** A requirement in words: "PostgreSQL from 15 or SQL Server from 2019". */
export function needText(n: Pick<UpgradeNeed, 'kind' | 'product'> & { ranges: Parameters<typeof rangeText>[0][] }, t: Words): string {
  if (n.kind === 'description') return t('upgrade.needDescription');
  if (n.kind === 'product') return n.product ? productText(n.product, t) : t('upgrade.needHidden');
  return n.ranges.map((r) => rangeText(r, t)).join(t('upgrade.or'));
}

export function obstacleText(o: UpgradeObstacle, t: Words): string {
  const what =
    o.kind === 'start'
      ? t('upgrade.startUnknown')
      : o.kind === 'server_list'
        ? t('upgrade.serverList')
        : o.kind === 'description' && o.release
          ? t('upgrade.needDescriptionOf').replace('{version}', o.release.versionLabel)
          : needText({ kind: o.kind, product: o.product, ranges: o.anyOf }, t);
  return o.role ? `${what} (${t('upgrade.onRole').replace('{role}', o.role)})` : what;
}

const known = (values: string[], t: Words) =>
  values.length === 0 ? '' : ` (${t('upgrade.now').replace('{values}', values.map((v) => v || t('env.absent')).join(', '))})`;

const needLook = { met: 'verified', unmet: 'review', undecided: 'unknown' } as const;

function Step({ step: s, number }: { step: UpgradeStep; number: number }) {
  const { t } = useI18n();
  const facts = [
    s.schemaMigration !== 'none' && t(`upgrade.schema.${s.schemaMigration}`),
    s.reversible !== 'yes' && t(`upgrade.reversible.${s.reversible}`),
    s.supportEnded && t('upgrade.stopUnsupported'),
  ].filter((x): x is string => !!x);
  return (
    <li className="history__item">
      <div className="history__head">
        <strong>
          {number}. <Versions from={s.from} to={s.to} />
        </strong>
        <span className={`tag tag--flush tag--${needLook[s.status]}`}>{t(`upgrade.step.${s.status}`)}</span>
      </div>
      {s.work.length > 0 && (
        <div>
          <p>{t('upgrade.workTitle')}</p>
          <ul className="upgrade-needs">
            {s.work.map((w, n) => (
              <li key={n}>
                {w.options.map((o, k) => (
                  <span key={k}>
                    {k > 0 && t('upgrade.or')}
                    <strong>{rangeText(o.range, t)}</strong>
                    {known(o.values, t)}
                    <span className="observation__sub">{t(`upgrade.timing.${o.timing}`)}</span>
                  </span>
                ))}
                {w.role && <span className="observation__sub">{t('upgrade.onRole').replace('{role}', w.role)}</span>}
              </li>
            ))}
          </ul>
        </div>
      )}
      {s.needs.length > 0 && (
        <ul className="upgrade-needs">
          {s.needs.map((n, k) => (
            <li key={k}>
              <span className={`tag tag--flush tag--${needLook[n.status]}`}>{t(`upgrade.need.${n.status}`)}</span>{' '}
              {needText({ kind: n.kind, product: n.product, ranges: n.anyOf.map((a) => a.range) }, t)}
              {n.status !== 'unmet' &&
                known(
                  n.anyOf.flatMap((a) => a.values),
                  t,
                )}
              {n.role && <span className="observation__sub">{t('upgrade.onRole').replace('{role}', n.role)}</span>}
              {n.servers.length > 0 && <span className="observation__sub">{t('upgrade.onServers').replace('{list}', n.servers.join(', '))}</span>}
              {n.gap !== 'none' && n.kind !== 'description' && <span className="observation__sub">{t(`fact.gap.${n.gap}` as MessageKey)}</span>}
              {n.status === 'met' && n.basis === 'declared' && <span className="observation__sub">{t('upgrade.basisDeclared')}</span>}
            </li>
          ))}
        </ul>
      )}
      {facts.length > 0 && <p className="hint">{facts.join(' ')}</p>}
      {s.note && <p className="upgrade-note">{s.note}</p>}
    </li>
  );
}

export function Versions({ from, to }: { from: ReleaseName; to: ReleaseName }) {
  const { t } = useI18n();
  return (
    <span className="mono" title={`${from.releaseExternalId} → ${to.releaseExternalId}`}>
      {t('upgrade.fromTo').replace('{from}', from.versionLabel).replace('{to}', to.versionLabel)}
    </span>
  );
}

function Path({ path: p, several }: { path: UpgradePath; several: boolean }) {
  const { t, formatDateTime } = useI18n();
  return (
    <div className="upgrade-path">
      {several && (
        <p>
          {t('upgrade.pathFrom').replace('{version}', p.from.versionLabel)} <OutcomeTag outcome={p.outcome} basis={p.basis} />
        </p>
      )}
      {p.supportEnded && (
        <p className="hint">
          {p.supportUntil
            ? t('upgrade.fromUnsupportedSince')
                .replace('{version}', p.from.versionLabel)
                .replace('{time}', formatDateTime(new Date(p.supportUntil)))
            : t('upgrade.fromUnsupported').replace('{version}', p.from.versionLabel)}
        </p>
      )}
      {p.outcome === 'no_confirmed_path' && <p>{t(p.noPath === 'forbidden' ? 'upgrade.noPath.forbidden' : 'upgrade.noPath.not_described')}</p>}
      {p.steps.length > 0 && (
        <ol className="history">
          {p.steps.map((s, n) => (
            <Step key={s.to.id} step={s} number={n + 1} />
          ))}
        </ol>
      )}
    </div>
  );
}

/** The whole way of one installation: every start it has, every step, and what has to be done or found out first (docs/115 §6). */
export function UpgradeWay({ row }: { row: InstallationUpgrade }) {
  const { t } = useI18n();
  return (
    <>
      {row.serverList !== 'confirmed' && (
        <p className="notice">
          {t(`upgrade.servers.${row.serverList}`)} <Link href={`/installations/${row.installationId}`}>{t('upgrade.servers.confirm')}</Link>
        </p>
      )}
      {row.startUnknown && (row.unconfirmedNodes.length > 0 || row.paths.length === 0) && (
        <p className="notice">
          {t('upgrade.startUnknown')}
          {row.unconfirmedNodes.length > 0 && (
            <>
              {': '}
              <span className="mono">{row.unconfirmedNodes.join(', ')}</span>
            </>
          )}
        </p>
      )}
      {row.dependencyCycle && <p className="notice">{t('links.cycle')}</p>}
      {row.paths.map((p) => (
        <Path key={p.from.id} path={p} several={row.paths.length > 1} />
      ))}
      {row.indicative.length > 0 && (
        <div className="upgrade-indicative">
          <h3>{t('upgrade.indicative')}</h3>
          <p className="hint">{t('upgrade.indicativeHint')}</p>
          {row.indicative.map((p) => (
            <Path key={p.from.id} path={p} several />
          ))}
        </div>
      )}
    </>
  );
}

/** Always next to a result (docs/115 §2). */
export function UpgradeStatement() {
  const { t } = useI18n();
  return <p className="hint">{t('upgrade.statement')}</p>;
}
