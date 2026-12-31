// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { Pick as PickOne } from '../components/PickField';
import { everyPage, largestPage } from '../api/everyPage';
import { useEffect, useMemo, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as impactApi from '../api/impact';
import { decidedStates, undecidedStates, type ExposureFilter, type ExposurePage, type ExposureRow } from '../api/impact';
import * as baseApi from '../api/installedBase';
import type { Customer, InstallationState } from '../api/installedBase';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { questionHref } from '../api/questions';
import { summaryHref } from '../api/reporting';
import * as vulnerabilitiesApi from '../api/vulnerabilities';
import type { AiAssistClient } from '../components/AiAssist';
import { RemediationAdvicePanel, type AdviceClient } from '../components/RemediationAdvicePanel';
import { stateTag } from '../components/Exposure';
import { hasLibraryUse, libraryUseStates, libraryUseTag, LibraryUseLine } from '../components/LibraryUse';
import { ExploitBadge, ExploitSourcesLine } from '../components/Exploitation';
import { KnownVulnerabilitiesPanel } from '../components/KnownVulnerabilitiesPanel';
import { IdentityPanel, type IdentityClient } from '../components/IdentityPanel';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate, useSearchParam } from '../router';
import { canEditRegistry } from './Products';

export type VulnerabilitiesClient = Pick<typeof impactApi, 'listExposures' | 'downloadExposures'> &
  Pick<typeof productsApi, 'listProducts'> &
  Pick<typeof baseApi, 'listCustomers'> &
  Pick<typeof vulnerabilitiesApi, 'listVulnerabilities'> &
  IdentityClient;

const defaultClient: VulnerabilitiesClient = {
  ...impactApi,
  listProducts: productsApi.listProducts,
  listCustomers: baseApi.listCustomers,
  ...vulnerabilitiesApi,
};

/** `concerned` says which part of the scope the rows are from; null when nothing is recorded and all of it is shown. */
type Outcome = 'unknown' | 'failed' | { page: ExposurePage; items: ExposureRow[]; concerned: boolean | null };
type Result =
  | { kind: 'idle' }
  | { kind: 'loading' }
  | { kind: 'unknown' }
  | { kind: 'failed' }
  | { kind: 'ready'; filter: ExposureFilter; page: ExposurePage; items: ExposureRow[]; concerned: boolean | null };

/**
 * The known vulnerabilities (PSCP-119), and where one of them stands across installations (FR-034): totals that add up to the scope, decided and
 * undecided states side by side, and every row explained in words. Nothing is computed here.
 */
export function Vulnerabilities({
  tenant,
  client = defaultClient,
  reporting,
  aiClient,
}: {
  tenant: Membership;
  client?: VulnerabilitiesClient;
  reporting?: AdviceClient;
  aiClient?: AiAssistClient;
}) {
  const { t, formatDateTime } = useI18n();
  const asked = useSearchParam('vulnerabilityId') ?? '';
  // The search over the whole application may lead here with a text instead of one identifier.
  const wanted = useSearchParam('q') ?? '';
  const [vulnerability, setVulnerability] = useState(asked || wanted);
  const [followed, setFollowed] = useState(asked);
  const [productId, setProductId] = useState('');
  const [customerId, setCustomerId] = useState('');
  const [products, setProducts] = useState<Product[]>([]);
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [narrowed, setNarrowed] = useState<Omit<ExposureFilter, 'vulnerabilityId'>>({});
  // The address says which vulnerability is open, so a link, the menu and the browser's back button all work.
  const filter = useMemo<ExposureFilter | null>(() => (asked ? { concerned: true, ...narrowed, vulnerabilityId: asked } : null), [asked, narrowed]);
  if (asked !== followed) {
    setFollowed(asked);
    setVulnerability(asked || wanted);
    setNarrowed({ productId: productId || null, customerId: customerId || null });
  }
  const [loaded, setLoaded] = useState<{ filter: ExposureFilter; outcome: Outcome } | null>(null);
  const [loadingMore, setLoadingMore] = useState(false);
  const [exportFailed, setExportFailed] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    everyPage((c) => client.listProducts(tenant.tenantId, false, c, controller.signal, undefined, largestPage)).then(setProducts, () => undefined);
    everyPage((c) => client.listCustomers(tenant.tenantId, false, c, controller.signal, undefined, largestPage)).then(setCustomers, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  useEffect(() => {
    if (!filter) return;
    const controller = new AbortController();
    const read = async () => {
      const page = await client.listExposures(tenant.tenantId, filter, null, controller.signal);
      if (page.concerned.scope > 0 || !filter.concerned) return { page, items: page.items, concerned: filter.concerned ?? null };
      // Nothing is recorded for any product, so there is no part to put first: every installation is shown.
      const all = await client.listExposures(tenant.tenantId, { ...filter, concerned: null }, null, controller.signal);
      return { page: all, items: all.items, concerned: null };
    };
    read().then(
      (outcome) => setLoaded({ filter, outcome }),
      (err: unknown) => !controller.signal.aborted && setLoaded({ filter, outcome: err instanceof ApiError && err.status === 400 ? 'unknown' : 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, filter]);

  // A result for another filter is stale: show loading until this one arrives.
  const result: Result =
    filter === null
      ? { kind: 'idle' }
      : loaded?.filter !== filter
        ? { kind: 'loading' }
        : typeof loaded.outcome === 'string'
          ? { kind: loaded.outcome }
          : { kind: 'ready', filter, ...loaded.outcome };

  const submit = (e: FormEvent) => {
    e.preventDefault();
    const id = vulnerability.trim();
    if (!id) return;
    navigate(`/vulnerabilities?vulnerabilityId=${encodeURIComponent(id)}`, { replace: asked !== '' });
    setExportFailed(false);
    setNarrowed({ productId: productId || null, customerId: customerId || null });
  };

  const filterState = (state: InstallationState | null) => {
    setNarrowed({ ...narrowed, state });
  };

  const more = () => {
    if (result.kind !== 'ready' || !result.page.page.nextCursor || !loaded) return;
    const current = loaded;
    const { page, items, concerned } = result;
    setLoadingMore(true);
    client.listExposures(tenant.tenantId, { ...current.filter, concerned }, page.page.nextCursor).then(
      (next) => {
        setLoaded({ filter: current.filter, outcome: { page: next, items: [...items, ...next.items], concerned } });
        setLoadingMore(false);
      },
      () => setLoadingMore(false),
    );
  };

  const part = result.kind !== 'ready' ? null : result.concerned === null ? result.page : result.concerned ? result.page.concerned : result.page.others;
  const use = result.kind === 'ready' && result.concerned && hasLibraryUse(result.page.libraryUse) ? result.page.libraryUse : null;
  const count = (states: InstallationState[]) => String(states.reduce((n, s) => n + (part?.totals[s] ?? 0), 0));

  return (
    <>
      <header className="page-header">
        <h1>{t('impact.title')}</h1>
        <p className="lead">{t('impact.lead')}</p>
      </header>

      <section className="panel" aria-labelledby="impact-filter-title">
        <h2 id="impact-filter-title" className="visually-hidden">
          {t('impact.filter')}
        </h2>
        <form className="form-inline impact-filter" onSubmit={submit}>
          <label className="field">
            <span>{t('exposure.vulnerability')}</span>
            <input
              className="mono"
              value={vulnerability}
              onChange={(e) => setVulnerability(e.target.value)}
              placeholder="CVE-2026-12345"
              maxLength={100}
              spellCheck={false}
              autoComplete="off"
            />
          </label>
          <label className="field field--narrow">
            <span>{t('base.product')}</span>
            <PickOne
              value={productId}
              all={t('impact.allProducts')}
              options={products.map((p) => ({ value: p.id, label: p.name }))}
              onChange={(v) => setProductId(v)}
            />
          </label>
          <label className="field field--narrow">
            <span>{t('base.customer')}</span>
            <PickOne
              value={customerId}
              all={t('impact.allCustomers')}
              options={customers.map((c) => ({ value: c.id, label: c.name, hint: c.externalId }))}
              onChange={(v) => setCustomerId(v)}
            />
          </label>
          <button type="submit" className="button-secondary" disabled={result.kind === 'loading' || vulnerability.trim() === ''}>
            {t('exposure.check')}
          </button>
        </form>
        {result.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {result.kind === 'unknown' && (
          <p className="notice" role="alert">
            {t('exposure.unknownVulnerability')}
          </p>
        )}
        {result.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
      </section>

      {result.kind === 'idle' && (
        <KnownVulnerabilitiesPanel
          tenant={tenant}
          list={client.listVulnerabilities}
          productId={productId}
          search={vulnerability}
          customerChosen={customerId !== ''}
        />
      )}
      {result.kind === 'ready' && (
        <section className="panel" aria-labelledby="impact-result-title">
          <div className="panel-head">
            <div>
              <h2 id="impact-result-title">
                <span className="mono">{result.page.vulnerabilityId}</span>
              </h2>
              <ExploitBadge value={result.page.exploitation} />
            </div>
            <div className="actions-row">
              {canEditRegistry(tenant) && (
                <Link
                  href={`/campaigns?vulnerabilityId=${encodeURIComponent(result.page.vulnerabilityId)}${result.filter.productId ? `&productId=${result.filter.productId}` : ''}`}
                  className="exposure__all"
                >
                  {t('campaigns.new')}
                </Link>
              )}
              <Link
                href={`/patch-strategies?${new URLSearchParams({ vulnerabilityId: result.page.vulnerabilityId, ...(result.filter.productId ? { productId: result.filter.productId } : {}) }).toString()}`}
                className="exposure__all"
              >
                {t('strategy.compareLink')}
              </Link>
              <Link
                href={questionHref('affected_customers', {
                  vulnerabilityId: result.page.vulnerabilityId,
                  productId: result.filter.productId ?? undefined,
                  customerId: result.filter.customerId ?? undefined,
                })}
                className="exposure__all"
              >
                {t('questions.q.affected_customers')}
              </Link>
              <Link
                href={summaryHref({
                  subject: 'vulnerability',
                  vulnerabilityId: result.page.vulnerabilityId,
                  productId: result.filter.productId ?? undefined,
                  customerId: result.filter.customerId ?? undefined,
                })}
                className="exposure__all"
              >
                {t('summary.link')}
              </Link>
              <button
                type="button"
                className="button-quiet"
                onClick={() => {
                  setExportFailed(false);
                  client.downloadExposures(tenant.tenantId, result.filter).catch(() => setExportFailed(true));
                }}
              >
                {t('impact.export')}
              </button>
            </div>
          </div>
          <p>
            {(result.concerned ? t('impact.concerned').replace('{products}', result.page.concerned.products.map((p) => p.name).join(', ')) : t('impact.scope'))
              .replace('{scope}', String(part?.scope ?? 0))
              .replace('{decided}', count(decidedStates))
              .replace('{undecided}', count(undecidedStates))}
          </p>
          {result.concerned === null && result.page.scope > 0 && <p className="hint">{t('impact.noRecord')}</p>}
          {result.concerned === false && (
            <p>
              <button
                type="button"
                className="text-button"
                onClick={() =>
                  setNarrowed({
                    ...narrowed,
                    concerned: true,
                    state: null,
                    libraryUse: null,
                  })
                }
              >
                {t('impact.showConcerned')}
              </button>
            </p>
          )}
          <IdentityPanel
            key={result.page.vulnerabilityId}
            tenant={tenant}
            vulnerabilityId={result.page.vulnerabilityId}
            linked={result.page.linked}
            client={client}
            onChanged={() => setNarrowed({ ...narrowed })}
          />
          {result.page.truncated && <p className="notice">{t('impact.truncated')}</p>}
          {exportFailed && (
            <p className="notice" role="alert">
              {t('impact.exportFailed')}
            </p>
          )}
          <div className="impact-totals">
            {[
              { label: 'impact.decided', states: decidedStates },
              { label: 'impact.undecided', states: undecidedStates },
            ].map((group) => (
              <div key={group.label} className="impact-totals__group" role="group" aria-label={t(group.label as MessageKey)}>
                <span className="hint">{t(group.label as MessageKey)}</span>
                <div className="impact-totals__row">
                  {/* Affected is said even when it is none; any other state only when some installation is in it. */}
                  {group.states
                    .filter((s) => s === 'affected' || (part?.totals[s] ?? 0) > 0 || result.filter.state === s)
                    .map((s) => (
                      <button
                        key={s}
                        type="button"
                        className="impact-total"
                        aria-pressed={result.filter.state === s}
                        onClick={() => filterState(result.filter.state === s ? null : s)}
                      >
                        <span className="impact-total__count">{part?.totals[s] ?? 0}</span>
                        <span className={part?.totals[s] ? stateTag(s) : 'tag'}>{t(`exposure.state.${s}` as MessageKey)}</span>
                      </button>
                    ))}
                </div>
              </div>
            ))}
          </div>
          {use && (
            <div className="library-use" role="group" aria-label={t('use.title')}>
              <strong>{t('use.title')}</strong>
              {use.libraries.length > 0 && <span className="hint mono"> {use.libraries.join(', ')}</span>}
              <div className="impact-totals__row">
                {libraryUseStates
                  .filter((s) => s === 'loaded' || (use.totals[s] ?? 0) > 0 || result.filter.libraryUse === s)
                  .map((s) => (
                    <button
                      key={s}
                      type="button"
                      className="impact-total"
                      aria-pressed={result.filter.libraryUse === s}
                      onClick={() =>
                        setNarrowed({
                          ...narrowed,
                          libraryUse: result.filter.libraryUse === s ? null : s,
                        })
                      }
                    >
                      <span className="impact-total__count">{use.totals[s] ?? 0}</span>
                      <span className={use.totals[s] ? libraryUseTag(s) : 'tag'}>{t(`use.state.${s}` as MessageKey)}</span>
                    </button>
                  ))}
              </div>
              <p className="hint">{t('use.lead').replace('{days}', String(use.enoughDays))}</p>
            </div>
          )}
          {(result.filter.state || result.filter.libraryUse) && (
            <p className="hint">
              {t('impact.filtered').replace(
                '{state}',
                [
                  result.filter.state && t(`exposure.state.${result.filter.state}` as MessageKey),
                  result.filter.libraryUse && t(`use.state.${result.filter.libraryUse}` as MessageKey),
                ]
                  .filter(Boolean)
                  .join(' + '),
              )}{' '}
              <button type="button" className="button-link" onClick={() => setNarrowed({ ...narrowed, state: null, libraryUse: null })}>
                {t('impact.clearFilter')}
              </button>
            </p>
          )}
          {result.items.length === 0 ? (
            <p className="hint">{t('impact.none')}</p>
          ) : (
            <div className="table-wrap">
              <table className="table table--stack">
                <thead>
                  <tr>
                    <th scope="col">{t('base.installation')}</th>
                    <th scope="col">{t('impact.state')}</th>
                    {use && <th scope="col">{t('use.column')}</th>}
                    <th scope="col">{t('exposure.gaps')}</th>
                    <th scope="col">{t('topology.validUntil')}</th>
                  </tr>
                </thead>
                <tbody>
                  {result.items.map((r) => (
                    <tr key={r.installationId}>
                      <td data-label={t('base.installation')}>
                        <Link href={`/installations/${r.installationId}`} className="mono">
                          {r.installationExternalId}
                        </Link>
                        <span className="hint observation__sub">
                          {r.customer.name} · {r.product.name} · {t(`environment.${r.environment}` as MessageKey)}
                        </span>
                      </td>
                      <td data-label={t('impact.state')}>
                        <span className={stateTag(r.state)}>{t(`exposure.state.${r.state}` as MessageKey)}</span>
                        <span className="observation__sub">{t(`exposure.reason.${r.reason}` as MessageKey)}</span>
                      </td>
                      {use && (
                        <td data-label={t('use.column')} className={r.libraryUse ? undefined : 'cell-none'}>
                          {r.libraryUse ? <LibraryUseLine use={r.libraryUse} /> : '—'}
                        </td>
                      )}
                      <td data-label={t('exposure.gaps')}>{r.gaps}</td>
                      <td data-label={t('topology.validUntil')} className={r.validUntil ? undefined : 'cell-none'}>
                        {r.validUntil ? <time dateTime={r.validUntil}>{formatDateTime(new Date(r.validUntil))}</time> : '—'}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          {result.page.page.nextCursor && (
            <button type="button" className="button-secondary" onClick={more} disabled={loadingMore}>
              {t('impact.more')}
            </button>
          )}
          {result.concerned && result.page.others.scope > 0 && (
            <p className="hint">
              {t('impact.others').replace('{n}', String(result.page.others.scope))}{' '}
              <button
                type="button"
                className="text-button"
                onClick={() =>
                  setNarrowed({
                    ...narrowed,
                    concerned: false,
                    state: null,
                    libraryUse: null,
                  })
                }
              >
                {t('impact.showOthers')}
              </button>
            </p>
          )}
          <p className="hint exposure__basis">
            {t('impact.basis')
              .replace('{policy}', String(result.page.policyRevision))
              .replace('{time}', formatDateTime(new Date(result.page.evaluatedAt)))}
          </p>
          {result.page.exploitation && <ExploitSourcesLine sources={result.page.exploitSources} />}
        </section>
      )}
      {result.kind === 'ready' && !result.filter.customerId && (
        <RemediationAdvicePanel
          tenant={tenant}
          scope={{ vulnerabilityId: result.page.vulnerabilityId, productId: result.filter.productId ?? undefined }}
          version={result.page.evaluatedAt}
          client={reporting}
          aiClient={aiClient}
        />
      )}
    </>
  );
}
