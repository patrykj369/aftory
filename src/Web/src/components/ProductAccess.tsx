// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Access limited to chosen products (PSCP-149, docs/104): giving the limit, and saying on every screen that one holds.
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import type * as productsApi from '../api/products';
import { useI18n } from '../i18n/I18nProvider';

export type ProductAccessApi = Pick<typeof productsApi, 'listProducts'>;

export interface ProductChoice {
  id: string;
  name: string;
}

/** Every product of the organisation, archived ones too: a limit may name them. Null while loading. */
export function useAllProducts(tenantId: string, client: ProductAccessApi, wanted: boolean): ProductChoice[] | 'failed' | null {
  const [products, setProducts] = useState<ProductChoice[] | 'failed' | null>(null);
  useEffect(() => {
    if (!wanted) return;
    const controller = new AbortController();
    const load = async () => {
      const all: ProductChoice[] = [];
      let cursor: string | null = null;
      do {
        const { items, page }: Awaited<ReturnType<ProductAccessApi['listProducts']>> = await client.listProducts(tenantId, true, cursor, controller.signal);
        all.push(...items.map(({ id, name }) => ({ id, name })));
        cursor = page.nextCursor;
      } while (cursor);
      return all.sort((a, b) => a.name.localeCompare(b.name));
    };
    load().then(setProducts, () => !controller.signal.aborted && setProducts('failed'));
    return () => controller.abort();
  }, [client, tenantId, wanted]);
  return products;
}

/** The names of a limit; a product that is not in the list any more keeps its place, so nobody reads the limit as wider. */
export function useLimitText(products: ProductChoice[] | 'failed' | null) {
  const { t, tn } = useI18n();
  return (limit: string[]) => {
    if (products === null || products === 'failed' || limit.length > 3) return tn('access.products', limit.length);
    return limit.map((id) => products.find((p) => p.id === id)?.name ?? t('access.unknownProduct')).join(', ');
  };
}

/** A long list gets a field to narrow it. */
const LONG = 8;

/**
 * All products or chosen ones. Null means all. An empty choice is a state on the way, which the form around refuses:
 * the server would, too, because "none" could be read as "all".
 */
export function ProductLimitField({
  value,
  products,
  administrator,
  onChange,
}: {
  value: string[] | null;
  products: ProductChoice[] | 'failed' | null;
  administrator: boolean;
  onChange: (value: string[] | null) => void;
}) {
  const { t } = useI18n();
  const [q, setQ] = useState('');
  if (administrator) return <p className="hint">{t('access.administrator')}</p>;
  const all = Array.isArray(products) ? products : [];
  const shown = all.filter((p) => p.name.toLocaleLowerCase().includes(q.trim().toLocaleLowerCase()));
  return (
    <fieldset className="product-limit">
      <legend>{t('access.title')}</legend>
      <div className="check-row">
        <label className="check">
          <input type="radio" checked={value === null} onChange={() => onChange(null)} />
          {t('access.all')}
        </label>
        <label className="check">
          <input type="radio" checked={value !== null} onChange={() => onChange([])} />
          {t('access.chosen')}
        </label>
      </div>
      {value !== null && (
        <>
          {products === null && <p className="hint">{t('products.loading')}</p>}
          {products === 'failed' && (
            <p className="notice" role="alert">
              {t('access.failed')}
            </p>
          )}
          {all.length > LONG && (
            <label className="field">
              <span>{t('access.search')}</span>
              <input type="search" value={q} onChange={(e) => setQ(e.target.value)} />
            </label>
          )}
          <div className="product-limit__list">
            {shown.map((p) => (
              <label key={p.id} className="check">
                <input
                  type="checkbox"
                  checked={value.includes(p.id)}
                  onChange={(e) => onChange(e.target.checked ? [...value, p.id] : value.filter((x) => x !== p.id))}
                />
                {p.name}
              </label>
            ))}
          </div>
          <p className="hint">{t(value.length === 0 ? 'access.pick' : 'access.hint')}</p>
        </>
      )}
    </fieldset>
  );
}

/** Above every screen with data: these are not all products, so no number here speaks for the organisation. */
export function ProductLimitNotice({ tenant }: { tenant: Membership }) {
  const { t, tn } = useI18n();
  const limit = tenant.products;
  if (!limit) return null;
  return (
    <p className="limit-notice" role="note">
      <strong>{t('access.yours')}</strong>{' '}
      <span>{limit.length > 5 ? tn('access.products', limit.length) : limit.map((p) => p.name).join(', ')}.</span>{' '}
      <span className="hint">{t('access.notAll')}</span>
    </p>
  );
}

/** Instead of a screen that is about the organisation as a whole. */
export function WholeOrganisationOnly() {
  const { t } = useI18n();
  return (
    <section className="panel">
      <h1>{t('access.wholeTitle')}</h1>
      <p>{t('access.wholeBody')}</p>
    </section>
  );
}
