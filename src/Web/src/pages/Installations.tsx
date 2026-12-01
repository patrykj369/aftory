// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { Customer, Installation } from '../api/installedBase';
import { TopologyBadge, UnitStatusBadge } from '../components/InstalledBase';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate } from '../router';
import { canEditRegistry } from './Products';

type Api = Pick<typeof baseApi, 'listCustomers' | 'listInstallations' | 'createCustomer'>;

type List<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; items: T[]; total: number; next: string | null };

/** Installed base overview: every installation with its topology state, and the customers they belong to (FR-020/022). */
export function Installations({ tenant, client = baseApi }: { tenant: Membership; client?: Api }) {
  const { t } = useI18n();
  const [showDecommissioned, setShowDecommissioned] = useState(false);
  const [installations, setInstallations] = useState<List<Installation>>({ kind: 'loading' });
  const [customers, setCustomers] = useState<List<Customer>>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.listInstallations(tenant.tenantId, { includeDecommissioned: showDecommissioned }, null, controller.signal).then(
      (p) => setInstallations({ kind: 'ready', items: p.items, total: p.page.total, next: p.page.nextCursor }),
      () => !controller.signal.aborted && setInstallations({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, showDecommissioned]);

  useEffect(() => {
    const controller = new AbortController();
    client.listCustomers(tenant.tenantId, false, null, controller.signal).then(
      (p) => setCustomers({ kind: 'ready', items: p.items, total: p.page.total, next: p.page.nextCursor }),
      () => !controller.signal.aborted && setCustomers({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const moreInstallations = () => {
    if (installations.kind !== 'ready' || !installations.next) return;
    const current = installations;
    client.listInstallations(tenant.tenantId, { includeDecommissioned: showDecommissioned }, current.next).then(
      (p) => setInstallations({ kind: 'ready', items: [...current.items, ...p.items], total: p.page.total, next: p.page.nextCursor }),
      () => undefined,
    );
  };

  const moreCustomers = () => {
    if (customers.kind !== 'ready' || !customers.next) return;
    const current = customers;
    client.listCustomers(tenant.tenantId, false, current.next).then(
      (p) => setCustomers({ kind: 'ready', items: [...current.items, ...p.items], total: p.page.total, next: p.page.nextCursor }),
      () => undefined,
    );
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('base.title')}</h1>
        <p className="lead">{t('base.lead')}</p>
        {canEditRegistry(tenant) && (
          <p>
            <Link href="/installations/import" className="button-link">
              {t('base.import')}
            </Link>
          </p>
        )}
      </header>

      <section className="panel" aria-labelledby="installations-title" aria-busy={installations.kind === 'loading'}>
        <div className="panel-head">
          <h2 id="installations-title">
            {t('base.installations')}
            {installations.kind === 'ready' && <span className="count">{installations.total}</span>}
          </h2>
          <label className="check">
            <input
              type="checkbox"
              checked={showDecommissioned}
              onChange={(e) => {
                setInstallations({ kind: 'loading' });
                setShowDecommissioned(e.target.checked);
              }}
            />
            {t('base.showDecommissioned')}
          </label>
        </div>
        {installations.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {installations.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {installations.kind === 'ready' && installations.items.length === 0 && <p className="hint">{t('base.noInstallations')}</p>}
        {installations.kind === 'ready' && installations.items.length > 0 && <InstallationTable items={installations.items} showCustomer />}
        {installations.kind === 'ready' && installations.next && (
          <div>
            <button type="button" className="button-secondary" onClick={moreInstallations}>
              {t('products.more')}
            </button>
          </div>
        )}
      </section>

      <section className="panel" aria-labelledby="customers-title" aria-busy={customers.kind === 'loading'}>
        <div>
          <h2 id="customers-title">
            {t('base.customers')}
            {customers.kind === 'ready' && <span className="count">{customers.total}</span>}
          </h2>
          <p className="hint">{t('base.customersLead')}</p>
        </div>
        {customers.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {customers.kind === 'ready' && customers.items.length === 0 && <p className="hint">{t('base.noCustomers')}</p>}
        {customers.kind === 'ready' && customers.items.length > 0 && (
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
                {customers.items.map((c) => (
                  <tr key={c.id}>
                    <td data-label={t('base.customer')}>
                      <Link href={`/customers/${c.id}`}>{c.name}</Link>
                    </td>
                    <td data-label={t('products.externalId')} className="mono">
                      {c.externalId}
                    </td>
                    <td data-label={t('base.installationsInScope')}>{c.installationsInScope}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {customers.kind === 'ready' && customers.next && (
          <div>
            <button type="button" className="button-secondary" onClick={moreCustomers}>
              {t('products.more')}
            </button>
          </div>
        )}
      </section>

      {canEditRegistry(tenant) && <CreateCustomer tenant={tenant} client={client} />}
    </>
  );
}

/** Installations with the facts that decide scope: status, nodes in scope and topology state. */
export function InstallationTable({ items, showCustomer }: { items: Installation[]; showCustomer?: boolean }) {
  const { t } = useI18n();
  return (
    <div className="table-wrap">
      <table className="table table--stack">
        <thead>
          <tr>
            <th scope="col">{t('base.installation')}</th>
            {showCustomer && <th scope="col">{t('base.customer')}</th>}
            <th scope="col">{t('base.product')}</th>
            <th scope="col">{t('base.environment')}</th>
            <th scope="col">{t('base.nodesInScope')}</th>
            <th scope="col">{t('base.topology')}</th>
            <th scope="col">{t('products.status')}</th>
          </tr>
        </thead>
        <tbody>
          {items.map((i) => (
            <tr key={i.id} className={i.inScope ? undefined : 'is-muted'}>
              <td data-label={t('base.installation')} className="mono">
                <Link href={`/installations/${i.id}`}>{i.externalId}</Link>
              </td>
              {showCustomer && (
                <td data-label={t('base.customer')}>
                  <Link href={`/customers/${i.customerId}`}>{i.customerName}</Link>
                </td>
              )}
              <td data-label={t('base.product')}>
                <Link href={`/products/${i.productId}`}>{i.productName}</Link>
              </td>
              <td data-label={t('base.environment')}>{t(`environment.${i.environment}` as MessageKey)}</td>
              <td data-label={t('base.nodesInScope')}>{i.nodesInScope}</td>
              <td data-label={t('base.topology')}>
                <TopologyBadge topology={i.topology} />
              </td>
              <td data-label={t('products.status')}>
                <UnitStatusBadge status={i.status} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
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
    <section className="panel" aria-labelledby="create-customer-title">
      <div>
        <h2 id="create-customer-title">{t('base.addCustomer')}</h2>
        <p className="hint">{t('base.addCustomerLead')}</p>
      </div>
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
    </section>
  );
}
