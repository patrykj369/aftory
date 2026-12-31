// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useState } from 'react';
import { everyPage, largestPage } from '../api/everyPage';
import type { Membership } from '../api/identity';
import * as issuesApi from '../api/knownIssues';
import { issueCategories, issueGroups, issueSeverities, issueStatuses, type KnownIssueCounts, type ListedKnownIssue } from '../api/knownIssues';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { groupLook, IssueName, IssueStatusTag } from '../components/KnownIssueParts';
import { FilterNote, FilterSelect, ListTools, SearchField } from '../components/ListTools';
import { useLoaded } from '../components/useLoaded';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, useFilters } from '../router';

/** Why a row has no numbers: nobody approved it, it is withdrawn, or the product has more installations than one list reads. */
const notCounted: Record<ListedKnownIssue['issue']['status'], MessageKey> = {
  draft: 'issues.notCounted',
  withdrawn: 'issues.notCountedWithdrawn',
  approved: 'issues.notCountedMany',
};
import { canEditRegistry } from './Products';

export type KnownIssuesClient = Pick<typeof issuesApi, 'listKnownIssues'> & Pick<typeof productsApi, 'listProducts'>;

const defaultClient: KnownIssuesClient = { listKnownIssues: issuesApi.listKnownIssues, listProducts: productsApi.listProducts };

const filterKeys = ['q', 'productId', 'category', 'severity', 'status'] as const;

/** The register of faults of the own products (PSCP-176/177, docs/114): beside vulnerabilities, never among them. */
export function KnownIssues({ tenant, client = defaultClient }: { tenant: Membership; client?: KnownIssuesClient }) {
  const { t } = useI18n();
  const [filters, setFilters] = useFilters(filterKeys);
  const { q, productId, category, severity, status } = filters;
  const canEdit = canEditRegistry(tenant);
  const active = Boolean(q || productId || category || severity || status);
  const load = useCallback(
    (signal: AbortSignal) => client.listKnownIssues(tenant.tenantId, { q, productId, category, severity, status }, null, signal),
    [client, tenant.tenantId, q, productId, category, severity, status],
  );
  const [page] = useLoaded(load);
  // Further pages belong to the answer they follow; another filter starts from the first one.
  const [next, setNext] = useState<{ of: unknown; items: ListedKnownIssue[]; cursor: string | null } | null>(null);
  const [loadingMore, setLoadingMore] = useState(false);
  const [products, setProducts] = useState<Product[]>([]);
  useEffect(() => {
    const controller = new AbortController();
    everyPage((c) => client.listProducts(tenant.tenantId, false, c, controller.signal, undefined, largestPage)).then(setProducts, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const first = page.kind === 'ready' ? page.value : null;
  const further = next?.of === first ? next : null;
  const items = first ? [...first.items, ...(further?.items ?? [])] : [];
  const cursor = further ? further.cursor : (first?.nextCursor ?? null);
  const more = () => {
    setLoadingMore(true);
    client
      .listKnownIssues(tenant.tenantId, { q, productId, category, severity, status }, cursor)
      .then(
        (p) => setNext({ of: first, items: [...(further?.items ?? []), ...p.items], cursor: p.nextCursor }),
        () => undefined,
      )
      .finally(() => setLoadingMore(false));
  };
  const words = (prefix: string, values: readonly string[]) => values.map((value) => ({ value, label: t(`${prefix}.${value}` as MessageKey) }));

  return (
    <>
      <header className="page-header">
        <h1>{t('nav.knownIssues')}</h1>
        <p className="lead">{t('issues.lead')}</p>
        {canEdit && (
          <div className="page-add">
            <Link href="/known-issues/new" className="button-primary">
              {t('issues.add')}
            </Link>
          </div>
        )}
      </header>

      <section className="panel" aria-labelledby="known-issues-list" aria-busy={page.kind === 'loading'}>
        <h2 id="known-issues-list" className="visually-hidden">
          {t('nav.knownIssues')}
        </h2>
        <ListTools>
          <SearchField label={t('issues.search')} value={q ?? ''} onChange={(value) => setFilters({ q: value })} />
          <FilterSelect
            label={t('base.product')}
            all={t('dash.allProducts')}
            value={productId ?? ''}
            options={products.map((p) => ({ value: p.id, label: p.name }))}
            onChange={(value) => setFilters({ productId: value })}
          />
          <FilterSelect
            label={t('issues.category')}
            all={t('issues.allCategories')}
            value={category ?? ''}
            options={words('issues.category', issueCategories)}
            onChange={(value) => setFilters({ category: value })}
          />
          <FilterSelect
            label={t('issues.severity')}
            all={t('issues.allSeverities')}
            value={severity ?? ''}
            options={words('issues.severity', issueSeverities)}
            onChange={(value) => setFilters({ severity: value })}
          />
          <FilterSelect
            label={t('issues.status')}
            all={t('issues.allStatuses')}
            value={status ?? ''}
            options={words('issues.status', issueStatuses)}
            onChange={(value) => setFilters({ status: value })}
          />
        </ListTools>
        {first && active && (
          <FilterNote
            shown={items.length}
            all={first.total}
            active
            onClear={() => setFilters({ q: '', productId: '', category: '', severity: '', status: '' })}
          />
        )}
        {page.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {page.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {first && items.length === 0 && <p className="hint">{t(active ? 'list.none' : canEdit ? 'issues.none' : 'issues.noneReader')}</p>}
        {first?.moreThanListed && <p className="hint">{t('issues.more')}</p>}
        {items.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('issues.issue')}</th>
                  <th scope="col">{t('base.product')}</th>
                  <th scope="col">{t('issues.status')}</th>
                  <th scope="col">{t('issues.installations')}</th>
                  <th scope="col">{t('issues.campaignRunning')}</th>
                </tr>
              </thead>
              <tbody>
                {items.map(({ issue, counts, campaign }) => (
                  <tr key={issue.id}>
                    <td data-label={t('issues.issue')}>
                      <IssueName issue={issue} />
                    </td>
                    <td data-label={t('base.product')}>{issue.product.name}</td>
                    <td data-label={t('issues.status')}>
                      <IssueStatusTag issue={issue} />
                      {issue.changesWaiting && <span className="hint observation__sub">{t('issues.changesWaiting')}</span>}
                    </td>
                    <td data-label={t('issues.installations')}>
                      {counts ? <Counts counts={counts} /> : <span className="hint">{t(notCounted[issue.status])}</span>}
                    </td>
                    <td data-label={t('issues.campaignRunning')}>
                      {campaign ? <Link href={`/campaigns/${campaign.id}`}>{campaign.title}</Link> : <span className="hint">{t('issues.campaignNone')}</span>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {cursor && (
          <div className="show-more">
            <button type="button" className="button-secondary" onClick={more} disabled={loadingMore}>
              {t('dash.more')}
            </button>
          </div>
        )}
      </section>
    </>
  );
}

/** The four counts of installations in words; they add up to every installation of the product. */
function Counts({ counts }: { counts: KnownIssueCounts }) {
  const { t } = useI18n();
  return (
    <ul className="issue-counts">
      {issueGroups.map((g) => (
        <li key={g} className={`count-filter--${groupLook[g]}${(counts.installations[g] ?? 0) === 0 ? ' is-zero' : ''}`}>
          <span className="count-filter__n">{counts.installations[g] ?? 0}</span> {t(`issues.group.${g}` as MessageKey)}
        </li>
      ))}
    </ul>
  );
}
