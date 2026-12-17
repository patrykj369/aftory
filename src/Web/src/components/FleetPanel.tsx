// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import * as fleetApi from '../api/fleet';
import type { Consistency, Freshness, InstallationFleet } from '../api/fleet';
import type { Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

export type FleetClient = Pick<typeof fleetApi, 'getInstallationFleet'>;

export const freshnessTag: Record<Freshness, string> = {
  fresh: 'tag tag--flush tag--verified',
  stale: 'tag tag--flush tag--review',
  conflict: 'tag tag--flush tag--affected',
  unverified: 'tag tag--flush tag--review',
  missing: 'tag tag--flush tag--unknown',
};

export const consistencyTag: Record<Consistency, string> = {
  consistent: 'tag tag--flush tag--verified',
  rollout: 'tag tag--flush tag--review',
  divergent: 'tag tag--flush tag--affected',
  incomplete: 'tag tag--flush tag--unknown',
};

// Reasons that only repeat a state in other words.
const quiet = ['all_nodes_fresh', 'single_release'];

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: InstallationFleet };

/**
 * How current and how consistent the knowledge about one installation is (FR-026/028): freshness, consistency of the nodes,
 * which releases they verifiably run, release moves with rollbacks, and the recorded history. A node that is not verified is
 * never counted as consistent, and none of this says anything about vulnerabilities.
 */
export function FleetPanel({ tenant, installationId, client = fleetApi }: { tenant: Membership; installationId: string; client?: FleetClient }) {
  const { t, formatDateTime } = useI18n();
  const [state, setState] = useState<Load>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.getInstallationFleet(tenant.tenantId, installationId, controller.signal).then(
      (value) => setState({ kind: 'ready', value }),
      () => !controller.signal.aborted && setState({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, installationId]);

  const f = state.kind === 'ready' ? state.value : null;
  const reasons = f?.reasons.filter((r) => !quiet.includes(r)) ?? [];
  return (
    <section className="panel" aria-labelledby="fleet-title" aria-busy={state.kind === 'loading'}>
      <div className="panel-head">
        <h2 id="fleet-title">{t('fleet.title')}</h2>
        {f && (
          <span className="tag-row">
            <span className={freshnessTag[f.freshness]}>{t(`fleet.freshness.${f.freshness}` as MessageKey)}</span>
            <span className={consistencyTag[f.consistency]}>{t(`fleet.consistency.${f.consistency}` as MessageKey)}</span>
          </span>
        )}
      </div>
      <p className="hint">{t('fleet.lead')}</p>
      {state.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {f && (
        <>
          <dl className="facts">
            <div>
              <dt>{t('fleet.coverage')}</dt>
              <dd>{t('fleet.coverageValue').replace('{fresh}', String(f.nodesFresh)).replace('{total}', String(f.nodesInScope))}</dd>
            </div>
            <div>
              <dt>{t('fleet.validUntil')}</dt>
              <dd>{f.validUntil ? <time dateTime={f.validUntil}>{formatDateTime(new Date(f.validUntil))}</time> : t('fleet.untilNewEvidence')}</dd>
            </div>
            <div>
              <dt>{t('fleet.evaluated')}</dt>
              <dd>
                <time dateTime={f.evaluatedAt}>{formatDateTime(new Date(f.evaluatedAt))}</time>
              </dd>
            </div>
          </dl>
          {reasons.length > 0 && (
            <ul className="observation__reasons">
              {reasons.map((r) => (
                <li key={r}>{t(`fleet.reason.${r}` as MessageKey)}</li>
              ))}
            </ul>
          )}

          {f.releases.length > 0 && (
            <div>
              <h3 className="subhead">{t('fleet.releases')}</h3>
              <ul className="fleet-releases">
                {f.releases.map((r) => (
                  <li key={r.release.id}>
                    <span className="mono">{r.release.releaseExternalId}</span> <span className="hint">{r.release.versionLabel}</span>
                    <span className="fleet-releases__count">{t('fleet.nodesCount').replace('{count}', String(r.nodes))}</span>
                  </li>
                ))}
              </ul>
            </div>
          )}

          {f.nodes.length > 0 && (
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('base.node')}</th>
                    <th scope="col">{t('fleet.freshnessColumn')}</th>
                    <th scope="col">{t('support.runs')}</th>
                  </tr>
                </thead>
                <tbody>
                  {f.nodes.map((n) => (
                    <tr key={n.nodeId}>
                      <td className="mono">{n.nodeExternalId}</td>
                      <td data-label={t('fleet.freshnessColumn')}>
                        <span className={freshnessTag[n.freshness]}>{t(`fleet.freshness.${n.freshness}` as MessageKey)}</span>
                      </td>
                      <td data-label={t('support.runs')}>
                        {n.release ? (
                          <span className="mono">
                            {n.release.releaseExternalId} · {n.release.versionLabel}
                          </span>
                        ) : (
                          <span className="hint">{t('fleet.notKnown')}</span>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}

          {f.changes.length > 0 && (
            <div>
              <h3 className="subhead">{t('fleet.changes')}</h3>
              <ul className="fleet-changes">
                {f.changes.map((c) => (
                  <li key={`${c.nodeId}-${c.at}`}>
                    <span className={c.kind === 'rollback' ? 'tag tag--flush tag--affected' : 'tag tag--flush'}>
                      {t(`fleet.change.${c.kind}` as MessageKey)}
                    </span>
                    <span>
                      <span className="mono">{c.nodeExternalId}</span>: <span className="mono">{c.from.releaseExternalId}</span> →{' '}
                      <span className="mono">{c.to.releaseExternalId}</span>
                    </span>
                    <time className="hint" dateTime={c.at}>
                      {formatDateTime(new Date(c.at))}
                    </time>
                  </li>
                ))}
              </ul>
            </div>
          )}

          {f.history.length > 0 && (
            <details className="revisions">
              <summary>{t('fleet.history').replace('{count}', String(f.history.length))}</summary>
              <ol className="revision-list">
                {f.history.map((h) => (
                  <li key={h.id}>
                    <span className="tag-row">
                      <span className={freshnessTag[h.freshness]}>{t(`fleet.freshness.${h.freshness}` as MessageKey)}</span>
                      <span className={consistencyTag[h.consistency]}>{t(`fleet.consistency.${h.consistency}` as MessageKey)}</span>
                    </span>
                    <span className="observation__sub">
                      {t('fleet.historyFacts')
                        .replace('{time}', formatDateTime(new Date(h.evaluatedAt)))
                        .replace('{fresh}', String(h.nodesFresh))
                        .replace('{total}', String(h.nodesInScope))
                        .replace('{trigger}', t(h.trigger === 'sweep' ? 'fleet.trigger.sweep' : 'fleet.trigger.event'))}
                    </span>
                  </li>
                ))}
              </ol>
            </details>
          )}
          <p className="hint">{t('fleet.notVulnerability')}</p>
        </>
      )}
    </section>
  );
}
