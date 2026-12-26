// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import { environments, type Customer, type Environment, type HistoryEvent, type Installation } from '../api/installedBase';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { CustomerAccessPanel } from '../components/CustomerAccessPanel';
import { EvidencePackPanel } from '../components/EvidencePackPanel';
import { HistoryList, ReasonForm } from '../components/InstalledBase';
import { SecurityContactsPanel } from '../components/SecurityContactsPanel';
import { AddForm } from '../components/AddForm';
import { Tabs } from '../components/Tabs';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate, useSearchParam } from '../router';
import { InstallationTable } from '../components/InstallationTable';
import { isLimited } from '../session/SessionProvider';
import { canEditOrganisation, canEditRegistry } from './Products';

type Api = Pick<typeof baseApi, 'getCustomer' | 'listInstallations' | 'customerHistory' | 'updateCustomer' | 'setCustomerArchived' | 'createInstallation'> &
  Pick<typeof productsApi, 'listProducts'>;

const defaultClient: Api = { ...baseApi, listProducts: productsApi.listProducts };

type Load<T> = { kind: 'loading' } | { kind: 'missing' } | { kind: 'failed' } | { kind: 'ready'; value: T };

/** One customer: its installations (decommissioned ones included), new installations, settings and history. */
const tabs = ['installations', 'contact', 'settings'] as const;
type Tab = (typeof tabs)[number];

export function CustomerDetail({ tenant, customerId, client = defaultClient }: { tenant: Membership; customerId: string; client?: Api }) {
  const { t, formatDateTime } = useI18n();
  const asked = useSearchParam('tab');
  const tab: Tab = tabs.find((x) => x === asked) ?? 'installations';
  const editable = canEditRegistry(tenant);
  const [customer, setCustomer] = useState<Load<Customer>>({ kind: 'loading' });
  const [installations, setInstallations] = useState<Installation[] | null>(null);
  const [history, setHistory] = useState<HistoryEvent[] | null>(null);
  const [version, setVersion] = useState(0);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    client.getCustomer(tenant.tenantId, customerId, signal).then(
      (value) => setCustomer({ kind: 'ready', value }),
      (e: unknown) => !signal.aborted && setCustomer({ kind: e instanceof ApiError && e.status === 404 ? 'missing' : 'failed' }),
    );
    client.listInstallations(tenant.tenantId, { customerId, includeDecommissioned: true }, null, signal).then(
      (p) => setInstallations(p.items),
      () => undefined,
    );
    client.customerHistory(tenant.tenantId, customerId, signal).then(
      (p) => setHistory(p.items),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, customerId, version]);

  if (customer.kind === 'missing') {
    return (
      <section className="panel">
        <h1>{t('base.customerMissing')}</h1>
        <Link href="/installations">{t('base.back')}</Link>
      </section>
    );
  }
  if (customer.kind !== 'ready') {
    return customer.kind === 'failed' ? (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    ) : (
      <p className="hint">{t('products.loading')}</p>
    );
  }

  const c = customer.value;
  const archived = c.status === 'archived';
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/installations">{t('base.title')}</Link>
        </nav>
        <h1>{c.name}</h1>
        <dl className="facts">
          <div>
            <dt>{t('products.externalId')}</dt>
            <dd className="mono">{c.externalId}</dd>
          </div>
          <div>
            <dt>{t('base.crmRef')}</dt>
            <dd>{c.crmRef ?? '—'}</dd>
          </div>
          <div>
            <dt>{t('products.status')}</dt>
            <dd>
              {archived ? (
                <span className="status status-unknown">{t('products.archived')}</span>
              ) : (
                <span className="status status-ok">{t('products.active')}</span>
              )}
            </dd>
          </div>
          <div>
            <dt>{t('product.created')}</dt>
            <dd>
              <time dateTime={c.createdAt}>{formatDateTime(new Date(c.createdAt))}</time>
            </dd>
          </div>
        </dl>
      </header>

      {archived && <p className="notice">{t('base.customerArchivedNotice')}</p>}

      <Tabs
        label={c.name}
        items={tabs.map((x) => ({
          href: x === 'installations' ? `/customers/${c.id}` : `/customers/${c.id}?tab=${x}`,
          label: t(`customer.tab.${x}` as MessageKey),
          current: x === tab,
        }))}
      />

      {tab === 'installations' && (
        <section className="panel" aria-labelledby="customer-installations-title" aria-busy={installations === null}>
          <div>
            <h2 id="customer-installations-title">
              {t('base.installations')}
              <span className="count">{c.installationsInScope}</span>
            </h2>
            <p className="hint">{t('base.customerInstallationsLead')}</p>
          </div>
          {installations !== null && installations.length === 0 && <p className="hint">{t('base.noInstallations')}</p>}
          {installations !== null && installations.length > 0 && <InstallationTable items={installations} />}
          {editable && !archived && <CreateInstallation tenant={tenant} customer={c} client={client} />}
        </section>
      )}

      {tab === 'contact' && (
        <>
          <SecurityContactsPanel tenant={tenant} customerId={c.id} archived={archived} />

          {/* Both speak to the customer about every product they have. */}
          {!isLimited(tenant) && (
            <>
              <CustomerAccessPanel tenant={tenant} customerId={c.id} customerExternalId={c.externalId} archived={archived} />

              <EvidencePackPanel tenant={tenant} customerId={c.id} />
            </>
          )}
        </>
      )}

      {tab === 'settings' && (
        <>
          {canEditOrganisation(tenant) && <ManageCustomer tenant={tenant} customer={c} client={client} onChanged={reload} />}

          <section className="panel" aria-labelledby="customer-history-title">
            <h2 id="customer-history-title">{t('history.title')}</h2>
            {history !== null && <HistoryList events={history} />}
          </section>
        </>
      )}
    </>
  );
}

function CreateInstallation({ tenant, customer, client }: { tenant: Membership; customer: Customer; client: Api }) {
  const { t } = useI18n();
  const [products, setProducts] = useState<Product[]>([]);
  const [externalId, setExternalId] = useState('');
  const [productId, setProductId] = useState('');
  const [environment, setEnvironment] = useState<Environment>('production');
  const [owner, setOwner] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    client.listProducts(tenant.tenantId, false, null, controller.signal).then(
      (p) => setProducts(p.items),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      const created = await client.createInstallation(tenant.tenantId, {
        externalId: externalId.trim(),
        customerId: customer.id,
        productId,
        environment,
        processOwnerRef: owner.trim() || undefined,
      });
      navigate(`/installations/${created.id}`);
    } catch (err) {
      if (err instanceof ApiError && err.code === 'license_limit') setError(t('base.licenseLimit'));
      else if (err instanceof ApiError && err.status === 409 && (err.detail ?? '').includes('identifier')) setError(t('base.duplicateInstallation'));
      else if (err instanceof ApiError && err.status === 409) setError(t('base.archivedParent'));
      else if (err instanceof ApiError && err.status === 400) setError(t('products.invalid'));
      else setError(t('products.actionFailed'));
      setBusy(false);
    }
  };

  return (
    <AddForm label={t('base.addInstallation')}>
      <p className="hint">{t('base.addInstallationLead')}</p>
      {products.length === 0 ? (
        <p className="hint">
          {t('base.needProduct')} <Link href="/products">{t('products.title')}</Link>
        </p>
      ) : (
        <form className="form" onSubmit={(e) => void submit(e)}>
          <div className="form-row form-row--even">
            <label className="field">
              <span>{t('base.product')}</span>
              <select value={productId} onChange={(e) => setProductId(e.target.value)} required>
                <option value="">{t('base.chooseProduct')}</option>
                {products.map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.name} ({p.externalId})
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              <span>{t('base.installationId')}</span>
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
          <div className="form-row form-row--even">
            <label className="field">
              <span>{t('base.environment')}</span>
              <select value={environment} onChange={(e) => setEnvironment(e.target.value as Environment)}>
                {environments.map((env) => (
                  <option key={env} value={env}>
                    {t(`environment.${env}` as MessageKey)}
                  </option>
                ))}
              </select>
            </label>
            <label className="field">
              <span>{t('base.processOwner')}</span>
              <input value={owner} onChange={(e) => setOwner(e.target.value)} maxLength={128} placeholder={t('base.processOwnerExample')} />
            </label>
          </div>
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
          <div>
            <button type="submit" className="button-primary" disabled={busy || productId === ''}>
              {t('base.addInstallationSubmit')}
            </button>
          </div>
        </form>
      )}
    </AddForm>
  );
}

function ManageCustomer({ tenant, customer, client, onChanged }: { tenant: Membership; customer: Customer; client: Api; onChanged: () => void }) {
  const { t } = useI18n();
  const [name, setName] = useState(customer.name);
  const [crmRef, setCrmRef] = useState(customer.crmRef ?? '');
  const [archiving, setArchiving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const archived = customer.status === 'archived';

  const save = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    try {
      await client.updateCustomer(tenant.tenantId, customer.id, { name: name.trim(), crmRef: crmRef.trim() });
      onChanged();
    } catch {
      setError(t('products.actionFailed'));
    }
  };

  const changed = name.trim() !== customer.name || crmRef.trim() !== (customer.crmRef ?? '');
  return (
    <section className="panel" aria-labelledby="manage-customer-title">
      <h2 id="manage-customer-title">{t('base.customerSettings')}</h2>
      <form className="form-inline" onSubmit={(e) => void save(e)}>
        <label className="field">
          <span>{t('base.customerName')}</span>
          <input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} required />
        </label>
        <label className="field">
          <span>{t('base.crmRef')}</span>
          <input value={crmRef} onChange={(e) => setCrmRef(e.target.value)} maxLength={128} />
        </label>
        <button type="submit" className="button-secondary" disabled={!changed || name.trim() === ''}>
          {t('base.save')}
        </button>
      </form>
      <div className="panel-footer">
        <p className="hint">{archived ? t('base.reactivateCustomerLead') : t('base.archiveCustomerLead')}</p>
        {!archiving && (
          <button type="button" className={archived ? 'button-secondary' : 'button-quiet'} onClick={() => setArchiving(true)}>
            {archived ? t('product.reactivate') : t('product.archive')}
          </button>
        )}
      </div>
      {archiving && (
        <ReasonForm
          withEvidence={false}
          submitLabel={() => (archived ? t('product.reactivate') : t('base.archiveCustomer'))}
          onCancel={() => setArchiving(false)}
          onSubmit={async (reason) => {
            setError(null);
            try {
              await client.setCustomerArchived(tenant.tenantId, customer.id, !archived, reason);
              setArchiving(false);
              onChanged();
            } catch (err) {
              setArchiving(false);
              setError(err instanceof ApiError && err.status === 409 ? t('base.customerHasInstallations') : t('products.actionFailed'));
            }
          }}
        />
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
    </section>
  );
}
