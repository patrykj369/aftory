// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import * as campaignsApi from '../api/campaigns';
import type { CampaignSummary } from '../api/campaigns';
import type { Membership } from '../api/identity';
import * as plannerApi from '../api/planner';
import type { Coverage } from '../api/planner';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { currentSearch, Link, navigate } from '../router';
import { PlanPanel } from './PlanPanel';
import { canEditRegistry } from './Products';

export type PlannerClient = Pick<typeof plannerApi, 'getCoverage' | 'listPlans' | 'getPlan' | 'computePlan' | 'approvePlan'> &
  Pick<typeof campaignsApi, 'listCampaigns'>;

const defaultClient: PlannerClient = { ...plannerApi, listCampaigns: campaignsApi.listCampaigns };

/**
 * Gap Planner (FR-051–055): the gaps of a campaign against the action catalogue, with costs, exclusions and what
 * stays uncovered; the plan chosen within a budget and its approval. The catalogue is in the settings (ActionCatalog).
 */
export function Planner({ tenant, client = defaultClient }: { tenant: Membership; client?: PlannerClient }) {
  const { t } = useI18n();
  const canEdit = canEditRegistry(tenant);
  const [campaigns, setCampaigns] = useState<CampaignSummary[] | null>(null);
  const [campaignId, setCampaignId] = useState(new URLSearchParams(currentSearch()).get('campaignId') ?? '');

  useEffect(() => {
    const controller = new AbortController();
    client.listCampaigns(tenant.tenantId, controller.signal).then(
      (p) => setCampaigns(p.items),
      () => setCampaigns([]),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const choose = (id: string) => {
    setCampaignId(id);
    navigate(id ? `/planner?campaignId=${id}` : '/planner', { replace: true });
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('planner.title')}</h1>
        <p className="lead">{t('planner.lead')}</p>
      </header>

      <section className="panel" aria-labelledby="planner-coverage">
        <h2 id="planner-coverage">{t('planner.coverage')}</h2>
        {campaigns !== null && campaigns.length === 0 ? (
          <p className="hint">
            {t('planner.noCampaigns')} <Link href="/campaigns">{t('campaigns.title')}</Link>
          </p>
        ) : (
          <label className="field field--narrow planner-campaign">
            <span>{t('planner.campaign')}</span>
            <select value={campaignId} onChange={(e) => choose(e.target.value)}>
              <option value="">{t('planner.chooseCampaign')}</option>
              {(campaigns ?? []).map((c) => (
                <option key={c.campaign.id} value={c.campaign.id}>
                  {c.campaign.title}
                </option>
              ))}
            </select>
          </label>
        )}
        {campaignId && <CoverageView key={campaignId} tenant={tenant} client={client} campaignId={campaignId} />}
      </section>

      {campaignId && (
        <section className="panel" aria-labelledby="planner-plan">
          <h2 id="planner-plan">{t('plan.title')}</h2>
          <PlanPanel key={campaignId} tenant={tenant} client={client} campaignId={campaignId} canEdit={canEdit} />
        </section>
      )}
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
                      <span className="hint observation__sub">{t(`planner.type.${c.action.type}` as MessageKey)}</span>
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
      <p className="hint exposure__basis">
        {t('planner.nextStep')}{' '}
        {t('impact.basis')
          .replace('{policy}', String(coverage.policyRevision))
          .replace('{time}', formatDateTime(new Date(coverage.evaluatedAt)))}
      </p>
    </div>
  );
}
