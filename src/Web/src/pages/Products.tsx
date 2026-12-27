// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { AddForm } from '../components/AddForm';
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { ListTools, SearchField } from '../components/ListTools';
import { useI18n } from '../i18n/I18nProvider';
import { Link, navigate, useFilters } from '../router';
import { hasAnyRole, isLimited } from '../session/SessionProvider';

type Api = Pick<typeof productsApi, 'listProducts' | 'createProduct'>;

type State =
  | { kind: 'loading' }
  | { kind: 'failed' }
  | {
      kind: 'ready';
      items: Product[];
      total: number;
      next: string | null;
      loadingMore: boolean;
    };

/** What belongs to no single product: new products and customers, the action catalogue, plans of the whole company (PSCP-149). */
export const canEditOrganisation = (tenant: Membership) => canEditRegistry(tenant) && !isLimited(tenant);

export const canEditRegistry = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');

/** Product list (FR-010). Archived products stay in the registry and can be shown on demand. */
export function Products({ tenant, client = productsApi }: { tenant: Membership; client?: Api }) {
  const { t, formatDateTime } = useI18n();
  const [includeArchived, setIncludeArchived] = useState(false);
  const [{ q = '' }, setFilters] = useFilters(['q'] as const);
  const [state, setState] = useState<State>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.listProducts(tenant.tenantId, includeArchived, null, controller.signal, q).then(
      (p) =>
        setState({
          kind: 'ready',
          items: p.items,
          total: p.page.total,
          next: p.page.nextCursor,
          loadingMore: false,
        }),
      () => !controller.signal.aborted && setState({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, includeArchived, q]);

  const more = () => {
    if (state.kind !== 'ready' || !state.next) return;
    setState({ ...state, loadingMore: true });
    client.listProducts(tenant.tenantId, includeArchived, state.next, undefined, q).then(
      (p) =>
        setState({
          kind: 'ready',
          items: [...state.items, ...p.items],
          total: p.page.total,
          next: p.page.nextCursor,
          loadingMore: false,
        }),
      () => setState({ ...state, loadingMore: false }),
    );
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('products.title')}</h1>
        <p className="lead">{t('products.lead')}</p>
      </header>

      <section className="panel" aria-labelledby="products-title" aria-busy={state.kind === 'loading'}>
        <div className="panel-head">
          <h2 id="products-title">
            {tenant.name} · {t('products.title')}
            {state.kind === 'ready' && <span className="count">{state.total}</span>}
          </h2>
          <label className="check">
            <input
              type="checkbox"
              checked={includeArchived}
              onChange={(e) => {
                setState({ kind: 'loading' });
                setIncludeArchived(e.target.checked);
              }}
            />
            {t('products.showArchived')}
          </label>
        </div>
        <ListTools>
          <SearchField label={t('products.search')} value={q} onChange={(value) => setFilters({ q: value })} />
        </ListTools>
        {state.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {state.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('products.failed')}
          </p>
        )}
        {state.kind === 'ready' && state.items.length === 0 && <p className="hint">{t(q ? 'list.none' : 'products.empty')}</p>}
        {state.kind === 'ready' && state.items.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('products.name')}</th>
                  <th scope="col">{t('products.externalId')}</th>
                  <th scope="col">{t('products.releases')}</th>
                  <th scope="col">{t('products.latestRelease')}</th>
                  <th scope="col">{t('products.status')}</th>
                </tr>
              </thead>
              <tbody>
                {state.items.map((p) => (
                  <tr key={p.id} className={p.archived ? 'is-muted' : undefined}>
                    <td data-label={t('products.name')}>
                      <Link href={`/products/${p.id}`}>{p.name}</Link>
                    </td>
                    <td data-label={t('products.externalId')} className="mono">
                      {p.externalId}
                    </td>
                    <td data-label={t('products.releases')}>{p.releaseCount}</td>
                    <td data-label={t('products.latestRelease')}>
                      {p.latestReleaseAt ? <time dateTime={p.latestReleaseAt}>{formatDateTime(new Date(p.latestReleaseAt))}</time> : '—'}
                    </td>
                    <td data-label={t('products.status')}>
                      {p.archived ? (
                        <span className="status status-unknown">{t('products.archived')}</span>
                      ) : (
                        <span className="status status-ok">{t('products.active')}</span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {state.kind === 'ready' && state.next && (
          <div>
            <button type="button" className="button-secondary" onClick={more} disabled={state.loadingMore}>
              {t('products.more')}
            </button>
          </div>
        )}
      </section>

      {canEditOrganisation(tenant) && <CreateProduct tenant={tenant} client={client} />}
    </>
  );
}

function CreateProduct({ tenant, client }: { tenant: Membership; client: Api }) {
  const { t } = useI18n();
  const [externalId, setExternalId] = useState('');
  const [name, setName] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const created = await client.createProduct(tenant.tenantId, {
        externalId: externalId.trim(),
        name: name.trim(),
      });
      navigate(`/products/${created.id}`);
    } catch (err) {
      if (err instanceof ApiError && err.status === 409) setError(t('products.duplicate'));
      else if (err instanceof ApiError && err.status === 400) setError(t('products.invalid'));
      else setError(t('products.actionFailed'));
      setBusy(false);
    }
  };

  return (
    <section className="panel" aria-labelledby="create-product-title">
      <div>
        <h2 id="create-product-title">{t('products.create')}</h2>
        <p className="hint">{t('products.createLead')}</p>
      </div>
      <AddForm label={t('products.createSubmit')}>
        <form className="form" onSubmit={(e) => void submit(e)}>
          <div className="form-row form-row--even">
            <label className="field">
              <span>{t('products.name')}</span>
              <input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} required />
            </label>
            <label className="field">
              <span>{t('products.externalId')}</span>
              <input
                className="mono"
                value={externalId}
                onChange={(e) => setExternalId(e.target.value)}
                maxLength={128}
                pattern="[A-Za-z0-9][A-Za-z0-9._:/\-]*"
                title={t('products.externalIdHint')}
                required
              />
            </label>
          </div>
          <p className="hint">{t('products.externalIdHint')}</p>
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
          <div>
            <button type="submit" className="button-primary" disabled={busy}>
              {t('products.createSubmit')}
            </button>
          </div>
        </form>
      </AddForm>
    </section>
  );
}
