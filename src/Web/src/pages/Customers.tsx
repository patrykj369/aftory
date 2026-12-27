// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { Customer } from '../api/installedBase';
import { AddForm } from '../components/AddForm';
import { ListTools, SearchField } from '../components/ListTools';
import { useI18n } from '../i18n/I18nProvider';
import { Link, navigate, useFilters } from '../router';
import { canEditOrganisation } from './Products';

type Api = Pick<typeof baseApi, 'listCustomers' | 'createCustomer'>;

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; items: Customer[]; total: number; next: string | null };

/** The customers installations belong to (FR-020). Found by name or identifier; nothing here is about security. */
export function Customers({ tenant, client = baseApi }: { tenant: Membership; client?: Api }) {
  const { t } = useI18n();
  const [{ q = '' }, setFilters] = useFilters(['q'] as const);
  const [load, setLoad] = useState<Load>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.listCustomers(tenant.tenantId, false, null, controller.signal, q).then(
      (p) => setLoad({ kind: 'ready', items: p.items, total: p.page.total, next: p.page.nextCursor }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, q]);

  const more = () => {
    if (load.kind !== 'ready' || !load.next) return;
    const current = load;
    client.listCustomers(tenant.tenantId, false, current.next, undefined, q).then(
      (p) => setLoad((now) => (now === current ? { kind: 'ready', items: [...current.items, ...p.items], total: p.page.total, next: p.page.nextCursor } : now)),
      () => undefined,
    );
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('customers.title')}</h1>
        <p className="lead">{t('base.customersLead')}</p>
      </header>
      <section className="panel" aria-labelledby="customers-title" aria-busy={load.kind === 'loading'}>
        <h2 id="customers-title">
          {t('base.customers')}
          {load.kind === 'ready' && <span className="count">{load.total}</span>}
        </h2>
        <ListTools>
          <SearchField label={t('customers.search')} value={q} onChange={(value) => setFilters({ q: value })} />
        </ListTools>
        {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {load.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {load.kind === 'ready' && load.items.length === 0 && <p className="hint">{t(q ? 'list.none' : 'base.noCustomers')}</p>}
        {load.kind === 'ready' && load.items.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('base.customer')}</th>
                  <th scope="col">{t('products.externalId')}</th>
                  <th scope="col">{t('base.installationsInScope')}</th>
                </tr>
              </thead>
              <tbody>
                {load.items.map((c) => (
                  <tr key={c.id}>
                    <td data-label={t('base.customer')}>
                      <Link href={`/customers/${c.id}`}>{c.name}</Link>
                    </td>
                    <td data-label={t('products.externalId')} className="mono">
                      {c.externalId}
                    </td>
                    <td data-label={t('base.installationsInScope')}>
                      <Link href={`/installations?customerId=${c.id}`}>{c.installationsInScope}</Link>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {load.kind === 'ready' && load.next && (
          <div>
            <button type="button" className="button-secondary" onClick={more}>
              {t('products.more')}
            </button>
          </div>
        )}
        {canEditOrganisation(tenant) && <CreateCustomer tenant={tenant} client={client} />}
      </section>
    </>
  );
}

function CreateCustomer({ tenant, client }: { tenant: Membership; client: Api }) {
  const { t } = useI18n();
  const [externalId, setExternalId] = useState('');
  const [name, setName] = useState('');
  const [crmRef, setCrmRef] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const created = await client.createCustomer(tenant.tenantId, {
        externalId: externalId.trim(),
        name: name.trim(),
        crmRef: crmRef.trim() || undefined,
      });
      navigate(`/customers/${created.id}`);
    } catch (err) {
      if (err instanceof ApiError && err.status === 409) setError(t('base.duplicateCustomer'));
      else if (err instanceof ApiError && err.status === 400) setError(t('products.invalid'));
      else setError(t('products.actionFailed'));
      setBusy(false);
    }
  };

  return (
    <AddForm label={t('base.addCustomer')}>
      <p className="hint">{t('base.addCustomerLead')}</p>
      <form className="form" onSubmit={(e) => void submit(e)}>
        <div className="form-row form-row--even">
          <label className="field">
            <span>{t('base.customerName')}</span>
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
          <label className="field">
            <span>{t('base.crmRef')}</span>
            <input value={crmRef} onChange={(e) => setCrmRef(e.target.value)} maxLength={128} />
          </label>
        </div>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <div>
          <button type="submit" className="button-primary" disabled={busy}>
            {t('base.addCustomerSubmit')}
          </button>
        </div>
      </form>
    </AddForm>
  );
}
