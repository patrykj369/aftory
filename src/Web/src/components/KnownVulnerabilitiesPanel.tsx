// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import type { KnownVulnerabilities, VulnerabilityFilter, listVulnerabilities } from '../api/vulnerabilities';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { ExploitBadge, ExploitSourcesLine } from './Exploitation';
import { LinkedIdentifiers } from './LinkedIdentifiers';

const filters: VulnerabilityFilter[] = ['to_assess', 'affected', 'all'];

/**
 * What the organisation knows about before anyone types an identifier (PSCP-119): undecided releases first. It counts
 * releases as the server read them from the records. Whether a customer is affected is only on the page a row opens.
 */
export function KnownVulnerabilitiesPanel({
  tenant,
  list,
  productId,
  search,
  customerChosen,
  searchDelayMs = 250,
}: {
  tenant: Membership;
  list: typeof listVulnerabilities;
  productId: string;
  search: string;
  customerChosen: boolean;
  searchDelayMs?: number;
}) {
  const { t, formatDate } = useI18n();
  const [filter, setFilter] = useState<VulnerabilityFilter>('all');
  const [q, setQ] = useState(search);
  const [loaded, setLoaded] = useState<KnownVulnerabilities | 'failed' | null>(null);
  const [loadingMore, setLoadingMore] = useState(false);

  useEffect(() => {
    const timer = setTimeout(() => setQ(search.trim()), searchDelayMs);
    return () => clearTimeout(timer);
  }, [search, searchDelayMs]);

  useEffect(() => {
    const controller = new AbortController();
    list(tenant.tenantId, { filter, productId, q }, null, controller.signal).then(setLoaded, () => !controller.signal.aborted && setLoaded('failed'));
    return () => controller.abort();
  }, [list, tenant.tenantId, filter, productId, q]);

  const page = loaded === 'failed' ? null : loaded;
  const more = () => {
    if (!page?.page.nextCursor) return;
    setLoadingMore(true);
    list(tenant.tenantId, { filter, productId, q }, page.page.nextCursor).then(
      (next) => {
        // A filter changed meanwhile: the newer list stays.
        setLoaded((now) => (now === page ? { ...next, items: [...page.items, ...next.items] } : now));
        setLoadingMore(false);
      },
      () => setLoadingMore(false),
    );
  };

  return (
    <section className="panel" aria-labelledby="known-title" aria-busy={loaded === null}>
      <div>
        <h2 id="known-title">{t('known.title')}</h2>
        <p className="hint">{t('known.lead')}</p>
      </div>
      <div className="segmented" role="group" aria-label={t('known.show')}>
        {filters.map((f) => (
          <button key={f} type="button" className="segmented__option" aria-pressed={filter === f} onClick={() => setFilter(f)}>
            {t(`known.filter.${f}` as MessageKey)}
            {page && f !== 'affected' && ` (${f === 'all' ? page.all : page.toAssess})`}
          </button>
        ))}
      </div>
      {customerChosen && <p className="hint">{t('known.customerHint')}</p>}
      {loaded === null && <p className="hint">{t('products.loading')}</p>}
      {loaded === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {page && page.items.length === 0 && <p className="hint">{t(page.all === 0 ? 'known.empty' : 'known.none')}</p>}
      {page && page.items.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('exposure.vulnerability')}</th>
                <th scope="col">{t('known.severity')}</th>
                <th scope="col">{t('known.releases')}</th>
                <th scope="col">{t('known.campaign')}</th>
                <th scope="col">{t('known.lastReported')}</th>
              </tr>
            </thead>
            <tbody>
              {page.items.map((v) => (
                <tr key={v.vulnerabilityId}>
                  <td data-label={t('exposure.vulnerability')}>
                    <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(v.vulnerabilityId)}`} className="mono">
                      {v.vulnerabilityId}
                    </Link>
                    <span className="hint observation__sub">{v.products.map((p) => p.name).join(', ')}</span>
                    <LinkedIdentifiers linked={v.linked} brief />
                    <ExploitBadge value={v.exploitation} />
                  </td>
                  <td data-label={t('known.severity')}>
                    {v.severity ? <span className={`sev sev--${v.severity}`}>{t(`severity.${v.severity}` as MessageKey)}</span> : '—'}
                  </td>
                  <td data-label={t('known.releases')}>
                    {v.toAssess > 0 ? (
                      <strong>{t('known.toAssess').replace('{count}', String(v.toAssess)).replace('{releases}', String(v.releases))}</strong>
                    ) : (
                      t('known.allAssessed').replace('{releases}', String(v.releases))
                    )}
                    <span className="hint observation__sub">
                      {(['affected', 'fixed', 'notAffected'] as const)
                        .filter((k) => v[k] > 0)
                        .map((k) => t(`known.count.${k}` as MessageKey).replace('{count}', String(v[k])))
                        .join(' · ')}
                    </span>
                  </td>
                  <td data-label={t('known.campaign')}>
                    {v.openCampaigns.length === 0
                      ? '—'
                      : v.openCampaigns.map((c) => (
                          <Link key={c.id} href={`/campaigns/${c.id}`} className="observation__sub">
                            {c.name}
                          </Link>
                        ))}
                  </td>
                  <td data-label={t('known.lastReported')}>
                    {v.lastReportedAt ? <time dateTime={v.lastReportedAt}>{formatDate(new Date(v.lastReportedAt))}</time> : '—'}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {page?.page.nextCursor && (
        <button type="button" className="button-secondary" onClick={more} disabled={loadingMore}>
          {t('impact.more')}
        </button>
      )}
      {page && page.items.length > 0 && <ExploitSourcesLine sources={page.exploitSources} />}
    </section>
  );
}
