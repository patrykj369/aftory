// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import * as plannerApi from '../api/planner';
import type { Coverage } from '../api/planner';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { PlanPanel } from './PlanPanel';
import { canEditRegistry } from './Products';

export type PlannerClient = Pick<typeof plannerApi, 'getCoverage' | 'listPlans' | 'getPlan' | 'computePlan' | 'approvePlan'>;

/**
 * The verification plan of one campaign (FR-051–055): the data it lacks against the action catalogue, with costs,
 * exclusions and what stays uncovered; the plan chosen within a budget and its approval.
 */
export function CampaignPlan({
  tenant,
  campaignId,
  client = plannerApi,
  onApproved,
}: {
  tenant: Membership;
  campaignId: string;
  client?: PlannerClient;
  onApproved?: () => void;
}) {
  const { t } = useI18n();
  return (
    <>
      <section className="panel" aria-labelledby="planner-plan">
        <h2 id="planner-plan">{t('plan.title')}</h2>
        <p>
          <Link href="/planner">{t('gaps.company')}</Link>
        </p>
        <PlanPanel tenant={tenant} client={client} campaignId={campaignId} canEdit={canEditRegistry(tenant)} onApproved={onApproved} />
      </section>
      <section className="panel" aria-labelledby="planner-coverage">
        <h2 id="planner-coverage">{t('planner.coverage')}</h2>
        <CoverageView tenant={tenant} client={client} campaignId={campaignId} />
      </section>
    </>
  );
}

function CoverageView({ tenant, client, campaignId }: { tenant: Membership; client: PlannerClient; campaignId: string }) {
  const { t, formatDateTime } = useI18n();
  const [coverage, setCoverage] = useState<Coverage | 'failed' | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.getCoverage(tenant.tenantId, campaignId, controller.signal).then(setCoverage, () => !controller.signal.aborted && setCoverage('failed'));
    return () => controller.abort();
  }, [client, tenant.tenantId, campaignId]);

  if (coverage === null) return <p className="hint">{t('products.loading')}</p>;
  if (coverage === 'failed')
    return (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    );
  if (coverage.totals.gaps === 0) return <p className="hint">{t('planner.noGaps')}</p>;

  const uncovered = coverage.gaps.filter((g) => coverage.uncoveredGapIds.includes(g.id));
  return (
    <div className="coverage">
      <p>
        {t('planner.totals')
          .replace('{gaps}', String(coverage.totals.gaps))
          .replace('{coverable}', String(coverage.totals.coverable))
          .replace('{uncovered}', String(coverage.totals.uncovered))}
      </p>

      {uncovered.length > 0 && (
        <div className="subsection">
          <h3>{t('planner.uncovered')}</h3>
          <p className="hint">
            {t('planner.uncoveredHint')} <Link href="/settings/actions">{t('nav.actionCatalog')}</Link>
          </p>
          <ul className="catalog">
            {uncovered.map((g) => (
              <li key={g.id} className="catalog__item">
                <span>
                  <Link href={`/installations/${g.installationId}`} className="mono">
                    {g.installationExternalId}
                  </Link>
                  {g.nodeExternalId && <span className="mono"> · {g.nodeExternalId}</span>}
                </span>
                <span className="observation__sub">
                  {t(`gap.reason.${g.reason}` as MessageKey)}{' '}
                  {t('planner.needs').replace('{resolution}', t(`planner.resolution.${g.resolution}` as MessageKey).toLowerCase())}
                </span>
              </li>
            ))}
          </ul>
        </div>
      )}
      {(coverage.candidates.length > 0 || coverage.exclusions.length > 0) && (
        <details className="details">
          <summary>{t('planner.choices').replace('{n}', String(coverage.candidates.length))}</summary>
          {coverage.candidates.length > 0 && (
            <div className="subsection">
              <h3>{t('planner.candidates')}</h3>
              <div className="table-wrap">
                <table className="table table--stack">
                  <thead>
                    <tr>
                      <th scope="col">{t('planner.action')}</th>
                      <th scope="col">{t('planner.for')}</th>
                      <th scope="col">{t('planner.cost')}</th>
                      <th scope="col">{t('planner.gapsCovered')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {coverage.candidates.map((c) => (
                      <tr key={c.id}>
                        <td data-label={t('planner.action')}>
                          {c.action.name}
                          {t(`planner.type.${c.action.type}` as MessageKey) !== c.action.name && (
                            <span className="hint observation__sub">{t(`planner.type.${c.action.type}` as MessageKey)}</span>
                          )}
                        </td>
                        <td data-label={t('planner.for')}>
                          {c.installationExternalId ? <span className="mono">{c.installationExternalId}</span> : t('planner.allMatching')}
                        </td>
                        <td data-label={t('planner.cost')}>{t('planner.minutes').replace('{minutes}', String(c.minutes))}</td>
                        <td data-label={t('planner.gapsCovered')}>{c.gapIds.length}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          )}

          {coverage.exclusions.length > 0 && (
            <div className="subsection">
              <h3>{t('planner.excluded')}</h3>
              <ul className="catalog">
                {coverage.exclusions.map((e) => (
                  <li key={`${e.action.id}:${e.installationId ?? ''}`} className="catalog__item">
                    <span>
                      {e.action.name}
                      {e.installationExternalId && (
                        <>
                          {' · '}
                          <span className="mono">{e.installationExternalId}</span>
                        </>
                      )}
                    </span>
                    <span className="observation__sub">
                      {t(`planner.exclusion.${e.reason}` as MessageKey)} {t('planner.gapsCovered')}: {e.gapIds.length}
                    </span>
                  </li>
                ))}
              </ul>
            </div>
          )}
        </details>
      )}
      <TechnicalDetails
        items={[
          { label: t('details.evaluatedAt'), value: formatDateTime(new Date(coverage.evaluatedAt)) },
          { label: t('details.policy'), value: coverage.policyRevision },
        ]}
      />
    </div>
  );
}
