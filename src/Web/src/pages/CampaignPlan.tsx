// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { Membership } from '../api/identity';
import * as plannerApi from '../api/planner';
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';
import { PlannerView, type CompanyClient } from './GapPlanner';
import { PlanHistory, type PlanClient } from './PlanPanel';
import { canEditRegistry } from './Products';

export type PlannerClient = CompanyClient & PlanClient;

/**
 * The gap planner of one campaign (FR-051–055): the planner of the whole organisation narrowed to it (PSCP-172, docs/99),
 * so the same settings give the same answer in both places. Plans computed before that stay readable below.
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
      <p className="hint">
        {t('gaps.leadCampaign')} <Link href="/planner">{t('gaps.company')}</Link>
      </p>
      <PlannerView tenant={tenant} client={client} campaignId={campaignId} canApprove={canEditRegistry(tenant)} onApproved={onApproved} />
      <PlanHistory tenant={tenant} client={client} campaignId={campaignId} />
    </>
  );
}
