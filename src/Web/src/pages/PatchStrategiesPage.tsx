// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback } from 'react';
import { everyPage, largestPage } from '../api/everyPage';
import type { Membership } from '../api/identity';
import * as productsApi from '../api/products';
import { Pick as PickOne } from '../components/PickField';
import { PatchStrategies, type PatchStrategiesClient } from '../components/strategies/PatchStrategies';
import { SubjectLink } from '../components/SubjectField';
import { useLoaded } from '../components/useLoaded';
import { useI18n } from '../i18n/I18nProvider';
import { useFilters } from '../router';

/** Strategies about a vulnerability or a known issue before any campaign: the decision is what starts one (docs/116 §8). */
export function PatchStrategiesPage({
  tenant,
  products: productsClient = productsApi,
  client,
}: {
  tenant: Membership;
  products?: Pick<typeof productsApi, 'listProducts'>;
  client?: PatchStrategiesClient;
}) {
  const { t } = useI18n();
  const [filters, setFilters] = useFilters(['productId', 'vulnerabilityId', 'knownIssueId', 'issue', 'comparison']);
  const [products] = useLoaded(
    useCallback(
      (signal: AbortSignal) => everyPage((c) => productsClient.listProducts(tenant.tenantId, false, c, signal, undefined, largestPage)),
      [productsClient, tenant.tenantId],
    ),
  );
  const subject = filters.knownIssueId
    ? { kind: 'known_issue' as const, id: filters.knownIssueId, identifier: filters.issue ?? '', title: null }
    : filters.vulnerabilityId
      ? { kind: 'vulnerability' as const, id: '', identifier: filters.vulnerabilityId, title: null }
      : null;
  return (
    <>
      <header className="page-header">
        <h1>{t('strategy.title')}</h1>
        <p className="lead">{t('strategy.pageLead')}</p>
        {subject?.identifier && (
          <p>
            {t('strategy.about')} <SubjectLink subject={subject} />
          </p>
        )}
      </header>
      {!subject && <p className="notice">{t('strategy.noSubject')}</p>}
      {products.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {subject?.kind === 'vulnerability' && products.kind === 'ready' && (
        <label className="field field--narrow">
          <span>{t('base.product')}</span>
          <PickOne
            all={t('readiness.chooseProduct')}
            value={filters.productId ?? ''}
            options={products.value.map((p) => ({ value: p.id, label: p.name, hint: p.externalId }))}
            onChange={(productId) => setFilters({ productId, comparison: '' })}
          />
        </label>
      )}
      {subject && filters.productId && (
        <PatchStrategies key={filters.productId} tenant={tenant} productId={filters.productId} subject={subject} client={client} />
      )}
    </>
  );
}
