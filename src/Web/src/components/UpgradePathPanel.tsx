// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useState } from 'react';
import { everyPage } from '../api/everyPage';
import type { Membership } from '../api/identity';
import type { Installation } from '../api/installedBase';
import * as productsApi from '../api/products';
import * as upgradesApi from '../api/upgrades';
import { useI18n } from '../i18n/I18nProvider';
import { Link, useFilters } from '../router';
import { TargetRelease } from './TargetRelease';
import { TechnicalDetails } from './TechnicalDetails';
import { OutcomeTag, UpgradeStatement, UpgradeWay } from './UpgradeParts';
import { useLoaded } from './useLoaded';

export type UpgradePathClient = Pick<typeof upgradesApi, 'getUpgradePath'> & Pick<typeof productsApi, 'listReleases'>;

const defaultClient: UpgradePathClient = { getUpgradePath: upgradesApi.getUpgradePath, listReleases: productsApi.listReleases };

/** The way of one installation to a chosen release, step by step (FR-116, docs/115 §6). */
export function UpgradePathPanel({
  tenant,
  installation: i,
  client = defaultClient,
}: {
  tenant: Membership;
  installation: Installation;
  client?: UpgradePathClient;
}) {
  const { t } = useI18n();
  const [filters, setFilters] = useFilters(['target']);
  const [allowed, setAllowed] = useState<string | null>(null);
  const target = filters.target ?? '';
  const allowUnsupported = allowed === target && target !== '';
  const [releases] = useLoaded(
    useCallback(
      (signal: AbortSignal) => everyPage((c) => client.listReleases(tenant.tenantId, i.productId, c, signal)),
      [client, tenant.tenantId, i.productId],
    ),
  );
  const [path] = useLoaded(
    useCallback(
      (signal: AbortSignal) =>
        target ? client.getUpgradePath(tenant.tenantId, i.id, { targetReleaseId: target, allowUnsupported }, signal) : Promise.resolve(null),
      [client, tenant.tenantId, i.id, target, allowUnsupported],
    ),
  );
  const answer = path.kind === 'ready' ? path.value : null;
  const refused = path.kind === 'failed' && path.status === 409;

  return (
    <section className="panel" aria-labelledby="upgrade-path" aria-busy={path.kind === 'loading'}>
      <div>
        <h2 id="upgrade-path">{t('upgrade.pathTitle')}</h2>
        <p className="hint">{t('upgrade.pathLead')}</p>
      </div>
      {releases.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {releases.kind === 'ready' && releases.value.length === 0 && <p className="hint">{t('product.noReleases')}</p>}
      {releases.kind === 'ready' && releases.value.length > 0 && (
        <div className="form-inline">
          <TargetRelease
            releases={releases.value}
            value={target}
            allowUnsupported={allowUnsupported}
            refused={refused}
            onChange={(c) => {
              setAllowed(c.allowUnsupported ? c.target : null);
              if (c.target !== target) setFilters({ target: c.target });
            }}
          />
        </div>
      )}
      {path.kind === 'failed' && !refused && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {answer && (
        <>
          <p role="status">
            <OutcomeTag outcome={answer.installation.outcome} basis={answer.installation.basis} />
          </p>
          <p>{t(`upgrade.means.${answer.installation.outcome}`)}</p>
          <UpgradeWay row={answer.installation} />
          {answer.answer.policyRevision === null && (
            <p className="hint">
              {t('upgrade.noPolicy')} <Link href={`/products/${i.productId}?tab=upgrades`}>{t('upgrade.openPolicy')}</Link>
            </p>
          )}
          <UpgradeStatement />
          <TechnicalDetails
            items={[
              { label: t('details.policy'), value: answer.answer.policyRevision ?? '—' },
              { label: t('details.algorithm'), value: <span className="mono">{answer.answer.algorithm}</span> },
              { label: t('upgrade.inputHash'), value: <span className="mono">{answer.installation.inputSha256}</span> },
            ]}
          />
        </>
      )}
    </section>
  );
}
