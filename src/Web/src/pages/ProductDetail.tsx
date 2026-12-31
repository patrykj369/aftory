// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { AddForm } from '../components/AddForm';
import { useCallback, useEffect, useState, type ChangeEvent, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as productsApi from '../api/products';
import type { Product, Release } from '../api/products';
import { questionHref } from '../api/questions';
import { Tabs } from '../components/Tabs';
import { UpgradePolicyPanel } from '../components/UpgradePolicyPanel';
import { ProductLifecyclePanel, type LifecycleClient } from '../components/ReleaseLifecycle';
import { useI18n } from '../i18n/I18nProvider';
import { Link, useSearchParam } from '../router';
import { canConnect } from './ConnectProduct';
import { canEditRegistry } from './Products';
import { ReleaseDiscoveryPanel, type DiscoveryClient } from './ReleaseDiscovery';

type Api = Pick<typeof productsApi, 'getProduct' | 'listReleases' | 'renameProduct' | 'setArchived' | 'registerRelease'>;

type Load<T> = { kind: 'loading' } | { kind: 'missing' } | { kind: 'failed' } | { kind: 'ready'; value: T };

interface Releases {
  items: Release[];
  total: number;
  next: string | null;
}

export const shortDigest = (digest: string) => `${digest.slice(0, 12)}…`;

/** One product: its releases (newest first), registration of a new build, rename and archiving. */
export function ProductDetail({
  tenant,
  productId,
  client = productsApi,
  lifecycle,
  discovery = productsApi,
}: {
  tenant: Membership;
  productId: string;
  client?: Api;
  lifecycle?: LifecycleClient;
  discovery?: DiscoveryClient;
}) {
  const { t, formatDateTime } = useI18n();
  const editable = canEditRegistry(tenant);
  const tab = useSearchParam('tab') === 'upgrades' ? 'upgrades' : 'releases';
  const [product, setProduct] = useState<Load<Product>>({ kind: 'loading' });
  const [releases, setReleases] = useState<Load<Releases>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    const fail = (set: (s: { kind: 'failed' } | { kind: 'missing' }) => void) => (e: unknown) => {
      if (!controller.signal.aborted)
        set({
          kind: e instanceof ApiError && e.status === 404 ? 'missing' : 'failed',
        });
    };
    client.getProduct(tenant.tenantId, productId, controller.signal).then((value) => setProduct({ kind: 'ready', value }), fail(setProduct));
    client.listReleases(tenant.tenantId, productId, null, controller.signal).then(
      (p) =>
        setReleases({
          kind: 'ready',
          value: {
            items: p.items,
            total: p.page.total,
            next: p.page.nextCursor,
          },
        }),
      fail(setReleases),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, productId, version]);

  const more = () => {
    if (releases.kind !== 'ready' || !releases.value.next) return;
    const current = releases.value;
    client.listReleases(tenant.tenantId, productId, current.next).then(
      (p) =>
        setReleases({
          kind: 'ready',
          value: {
            items: [...current.items, ...p.items],
            total: p.page.total,
            next: p.page.nextCursor,
          },
        }),
      () => undefined,
    );
  };

  if (product.kind === 'missing') {
    return (
      <section className="panel">
        <h1>{t('product.missing')}</h1>
        <Link href="/products">{t('product.back')}</Link>
      </section>
    );
  }
  if (product.kind !== 'ready') {
    return product.kind === 'failed' ? (
      <p className="notice" role="alert">
        {t('product.failed')}
      </p>
    ) : (
      <p className="hint">{t('products.loading')}</p>
    );
  }

  const p = product.value;
  const connects = !p.archived && canConnect(tenant);
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/products">{t('products.title')}</Link>
        </nav>
        <h1>{p.name}</h1>
        <dl className="facts">
          <div>
            <dt>{t('products.externalId')}</dt>
            <dd className="mono">{p.externalId}</dd>
          </div>
          <div>
            <dt>{t('products.status')}</dt>
            <dd>
              {p.archived ? (
                <span className="status status-unknown">{t('products.archived')}</span>
              ) : (
                <span className="status status-ok">{t('products.active')}</span>
              )}
            </dd>
          </div>
          <div>
            <dt>{t('product.created')}</dt>
            <dd>
              <time dateTime={p.createdAt}>{formatDateTime(new Date(p.createdAt))}</time>
            </dd>
          </div>
        </dl>
        <p className="actions-row actions-row--middle">
          {connects && (
            <Link href={`/products/${p.id}/connect`} className="button-secondary">
              {t('connect.start')}
            </Link>
          )}
          <Link href={questionHref('affected_customers', { productId: p.id })}>{t('questions.q.affected_customers')}</Link>
        </p>
      </header>

      {p.archived && <p className="notice">{t('product.archivedNotice')}</p>}

      <Tabs
        label={p.name}
        items={(['releases', 'upgrades'] as const).map((x) => ({
          href: x === 'releases' ? `/products/${p.id}` : `/products/${p.id}?tab=${x}`,
          label: t(`product.tab.${x}`),
          current: x === tab,
        }))}
      />

      {tab === 'upgrades' && <UpgradePolicyPanel tenant={tenant} productId={p.id} />}

      {tab === 'releases' && (
        <>
          <section className="panel" aria-labelledby="releases-title" aria-busy={releases.kind === 'loading'}>
            <div>
              <h2 id="releases-title">
                {t('product.releases')}
                {releases.kind === 'ready' && <span className="count">{releases.value.total}</span>}
              </h2>
              <p className="hint">{t('product.releasesLead')}</p>
            </div>
            {releases.kind === 'failed' && (
              <p className="notice" role="alert">
                {t('product.failed')}
              </p>
            )}
            {releases.kind === 'ready' && releases.value.items.length === 0 && (
              <p className="hint">
                {t('product.noReleases')} {connects && <Link href={`/products/${p.id}/connect`}>{t('connect.none')}</Link>}
              </p>
            )}
            {releases.kind === 'ready' && releases.value.items.length > 0 && (
              <div className="table-wrap">
                <table className="table table--stack">
                  <thead>
                    <tr>
                      <th scope="col">{t('release.id')}</th>
                      <th scope="col">{t('release.label')}</th>
                      <th scope="col">{t('release.artifacts')}</th>
                      <th scope="col">{t('release.registered')}</th>
                      <th scope="col">{t('release.digest')}</th>
                    </tr>
                  </thead>
                  <tbody>
                    {releases.value.items.map((r) => (
                      <tr key={r.id}>
                        <td data-label={t('release.id')} className="mono">
                          <Link href={`/releases/${r.id}`}>{r.releaseExternalId}</Link>
                        </td>
                        <td data-label={t('release.label')}>{r.versionLabel}</td>
                        <td data-label={t('release.artifacts')}>{r.artifactCount}</td>
                        <td data-label={t('release.registered')}>
                          <time dateTime={r.registeredAt}>{formatDateTime(new Date(r.registeredAt))}</time>
                        </td>
                        <td data-label={t('release.digest')} className="mono" title={r.manifestDigest}>
                          {shortDigest(r.manifestDigest)}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
            {releases.kind === 'ready' && releases.value.next && (
              <div>
                <button type="button" className="button-secondary" onClick={more}>
                  {t('products.more')}
                </button>
              </div>
            )}
          </section>

          <ProductLifecyclePanel tenant={tenant} productId={p.id} client={lifecycle} key={version} />

          <ReleaseDiscoveryPanel tenant={tenant} productId={p.id} client={discovery} />
          {editable && !p.archived && (
            <RegisterRelease tenant={tenant} productId={p.id} client={client} known={releases.kind === 'ready' ? releases.value.items : []} onDone={reload} />
          )}
          {editable && <ManageProduct tenant={tenant} product={p} client={client} onChanged={(next) => setProduct({ kind: 'ready', value: next })} />}
        </>
      )}
    </>
  );
}

type Outcome = { kind: 'created' | 'unchanged'; release: Release } | { kind: 'error'; message: string; fields: [string, string[]][] };

function RegisterRelease({
  tenant,
  productId,
  client,
  known,
  onDone,
}: {
  tenant: Membership;
  productId: string;
  client: Api;
  known: Release[];
  onDone: () => void;
}) {
  const { t } = useI18n();
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [outcome, setOutcome] = useState<Outcome | null>(null);

  const load = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    if (file) setText(await file.text());
  };

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    let manifest: unknown;
    try {
      manifest = JSON.parse(text);
    } catch {
      setOutcome({ kind: 'error', message: t('register.notJson'), fields: [] });
      return;
    }
    setBusy(true);
    setOutcome(null);
    try {
      const release = await client.registerRelease(tenant.tenantId, productId, manifest);
      setOutcome({
        kind: known.some((r) => r.id === release.id) ? 'unchanged' : 'created',
        release,
      });
      setText('');
      onDone();
    } catch (err) {
      if (err instanceof ApiError && err.status === 400)
        setOutcome({
          kind: 'error',
          message: t('register.invalid'),
          fields: Object.entries(err.errors ?? {}),
        });
      else if (err instanceof ApiError && err.status === 409)
        setOutcome({
          kind: 'error',
          message: err.detail ?? t('register.conflict'),
          fields: [],
        });
      else
        setOutcome({
          kind: 'error',
          message: t('products.actionFailed'),
          fields: [],
        });
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="panel" aria-labelledby="register-title">
      <div>
        <h2 id="register-title">{t('register.title')}</h2>
        <p className="hint">{t('register.lead')}</p>
      </div>
      <AddForm label={t('register.submit')}>
        <form className="form" onSubmit={(e) => void submit(e)}>
          <label className="field">
            <span>{t('register.file')}</span>
            <input type="file" accept="application/json,.json" onChange={(e) => void load(e)} />
          </label>
          <label className="field">
            <span>{t('register.manifest')}</span>
            <textarea className="mono" rows={8} value={text} onChange={(e) => setText(e.target.value)} spellCheck={false} required />
          </label>
          {outcome?.kind === 'error' && (
            <div className="notice" role="alert">
              <p>{outcome.message}</p>
              {outcome.fields.length > 0 && (
                <ul className="field-errors">
                  {outcome.fields.map(([field, messages]) => (
                    <li key={field}>
                      <span className="mono">{field}</span>: {messages.join(' ')}
                    </li>
                  ))}
                </ul>
              )}
            </div>
          )}
          {outcome && outcome.kind !== 'error' && (
            <p className="notice" role="status">
              {t(outcome.kind === 'created' ? 'register.created' : 'register.unchanged')}{' '}
              <Link href={`/releases/${outcome.release.id}`} className="mono">
                {outcome.release.releaseExternalId}
              </Link>
            </p>
          )}
          <div>
            <button type="submit" className="button-primary" disabled={busy || text.trim() === ''}>
              {t('register.submit')}
            </button>
          </div>
        </form>
      </AddForm>
    </section>
  );
}

function ManageProduct({ tenant, product, client, onChanged }: { tenant: Membership; product: Product; client: Api; onChanged: (p: Product) => void }) {
  const { t } = useI18n();
  const [name, setName] = useState(product.name);
  const [confirming, setConfirming] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const run = async (work: () => Promise<Product>) => {
    setError(null);
    setBusy(true);
    try {
      onChanged(await work());
      setConfirming(false);
    } catch {
      setError(t('products.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  const rename = (e: FormEvent) => {
    e.preventDefault();
    void run(() => client.renameProduct(tenant.tenantId, product.id, name.trim()));
  };

  return (
    <section className="panel" aria-labelledby="manage-title">
      <h2 id="manage-title">{t('product.manage')}</h2>
      <form className="form-inline" onSubmit={rename}>
        <label className="field">
          <span>{t('products.name')}</span>
          <input value={name} onChange={(e) => setName(e.target.value)} maxLength={200} required />
        </label>
        <button type="submit" className="button-secondary" disabled={busy || name.trim() === '' || name.trim() === product.name}>
          {t('product.rename')}
        </button>
      </form>
      <div className="panel-footer">
        <p className="hint">{product.archived ? t('product.reactivateLead') : t('product.archiveLead')}</p>
        {product.archived ? (
          <button
            type="button"
            className="button-secondary"
            disabled={busy}
            onClick={() => void run(() => client.setArchived(tenant.tenantId, product.id, false))}
          >
            {t('product.reactivate')}
          </button>
        ) : confirming ? (
          <span className="cell-actions">
            <button
              type="button"
              className="button-danger"
              disabled={busy}
              onClick={() => void run(() => client.setArchived(tenant.tenantId, product.id, true))}
            >
              {t('product.archiveConfirm')}
            </button>
            <button type="button" className="button-quiet" onClick={() => setConfirming(false)}>
              {t('members.cancel')}
            </button>
          </span>
        ) : (
          <button type="button" className="button-quiet" onClick={() => setConfirming(true)}>
            {t('product.archive')}
          </button>
        )}
      </div>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
    </section>
  );
}
