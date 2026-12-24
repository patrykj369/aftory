// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import * as campaignsApi from '../api/campaigns';
import type { CampaignSort, CampaignSummary } from '../api/campaigns';
import { ApiError } from '../api/client';
import type { ExploitSources } from '../api/exploitData';
import type { Membership } from '../api/identity';
import { ExploitBadge, ExploitSourcesLine } from '../components/Exploitation';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { currentSearch, Link, navigate } from '../router';
import { canEditRegistry } from './Products';

export type CampaignsClient = Pick<typeof campaignsApi, 'listCampaigns' | 'createCampaign'> & Pick<typeof productsApi, 'listProducts'>;

const defaultClient: CampaignsClient = {
  ...campaignsApi,
  listProducts: productsApi.listProducts,
};

type Load = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; items: CampaignSummary[]; sources: ExploitSources | null };

/** End of the chosen day in the viewer's time zone, as an RFC 3339 timestamp. */
export const endOfDay = (date: string) => (date ? new Date(`${date}T23:59:59`).toISOString() : undefined);

export const campaignStatusTag = (status: string) => (status === 'open' || status === 'reopened' ? 'tag tag--info' : 'tag');

/** Campaign list and the form that starts one (FR-060). */
export function Campaigns({ tenant, client = defaultClient }: { tenant: Membership; client?: CampaignsClient }) {
  const { t, formatDate } = useI18n();
  const [load, setLoad] = useState<Load>({ kind: 'loading' });
  const [sort, setSort] = useState<CampaignSort>('newest');

  useEffect(() => {
    const controller = new AbortController();
    client.listCampaigns(tenant.tenantId, controller.signal, sort).then(
      (page) => setLoad({ kind: 'ready', items: page.items, sources: page.exploitSources ?? null }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, sort]);

  return (
    <>
      <header className="page-header">
        <h1>{t('campaigns.title')}</h1>
        <p className="lead">{t('campaigns.lead')}</p>
      </header>

      {canEditRegistry(tenant) && <CreateCampaign tenant={tenant} client={client} />}

      <section className="panel" aria-labelledby="campaigns-list">
        <h2 id="campaigns-list" className="visually-hidden">
          {t('campaigns.title')}
        </h2>
        <div className="sort-toggle" role="group" aria-label={t('campaigns.sort')}>
          <span className="hint">{t('campaigns.sort')}</span>
          {(['newest', 'priority'] as const).map((s) => (
            <button key={s} type="button" className={s === sort ? 'button-secondary' : 'button-quiet'} aria-pressed={s === sort} onClick={() => setSort(s)}>
              {t(s === 'newest' ? 'campaigns.sort.newest' : 'campaigns.sort.priority')}
            </button>
          ))}
        </div>
        {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {load.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {load.kind === 'ready' && load.items.length === 0 && <p className="hint">{t('campaigns.none')}</p>}
        {load.kind === 'ready' && load.items.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('campaigns.campaign')}</th>
                  <th scope="col">{t('campaigns.status')}</th>
                  <th scope="col">{t('campaigns.scope')}</th>
                  <th scope="col">{t('campaigns.openTasks')}</th>
                  <th scope="col">{t('campaigns.due')}</th>
                </tr>
              </thead>
              <tbody>
                {load.items.map(({ campaign: c, included, excluded, openTasks, exploitation }) => (
                  <tr key={c.id}>
                    <td data-label={t('campaigns.campaign')}>
                      <Link href={`/campaigns/${c.id}`}>{c.title}</Link>
                      <span className="hint observation__sub">
                        <span className="mono">{c.vulnerabilityId}</span> · {c.productName} · {c.ownerRef}
                      </span>
                      <ExploitBadge value={exploitation} />
                    </td>
                    <td data-label={t('campaigns.status')}>
                      <span className={`${campaignStatusTag(c.status)} tag--flush`}>{t(`campaign.status.${c.status}` as MessageKey)}</span>
                    </td>
                    <td data-label={t('campaigns.scope')}>
                      {t('campaigns.scopeCount').replace('{included}', String(included)).replace('{excluded}', String(excluded))}
                    </td>
                    <td data-label={t('campaigns.openTasks')}>{openTasks}</td>
                    <td data-label={t('campaigns.due')}>{c.dueAt ? <time dateTime={c.dueAt}>{formatDate(new Date(c.dueAt))}</time> : '—'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {load.kind === 'ready' && load.items.length > 0 && <ExploitSourcesLine sources={load.sources} />}
      </section>
    </>
  );
}

function CreateCampaign({ tenant, client }: { tenant: Membership; client: CampaignsClient }) {
  const { t } = useI18n();
  const params = new URLSearchParams(currentSearch());
  const [products, setProducts] = useState<Product[]>([]);
  const [productId, setProductId] = useState(params.get('productId') ?? '');
  const [vulnerability, setVulnerability] = useState(params.get('vulnerabilityId') ?? '');
  const [owner, setOwner] = useState('');
  const [due, setDue] = useState('');
  const [title, setTitle] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    client.listProducts(tenant.tenantId, false, null, controller.signal).then(
      (p) => setProducts(p.items),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client
      .createCampaign(tenant.tenantId, {
        productId,
        vulnerabilityId: vulnerability.trim(),
        ownerRef: owner.trim(),
        title:
          title.trim() ||
          t('campaigns.defaultTitle')
            .replace('{vulnerability}', vulnerability.trim())
            .replace('{product}', products.find((p) => p.id === productId)?.name ?? ''),
        ...(due ? { dueAt: endOfDay(due) } : {}),
      })
      .then(
        (created) => navigate(`/campaigns/${created.campaign.id}`),
        (err: unknown) => {
          setBusy(false);
          if (err instanceof ApiError && err.status === 409) setError(t('campaigns.running'));
          else if (err instanceof ApiError && err.errors?.vulnerabilityId) setError(t('exposure.unknownVulnerability'));
          else setError(t('campaign.failed'));
        },
      );
  };

  return (
    <section className="panel" aria-labelledby="campaigns-new">
      <h2 id="campaigns-new">{t('campaigns.new')}</h2>
      <p className="hint">{t('campaigns.scopeHint')}</p>
      <form className="form-inline" onSubmit={submit}>
        <label className="field field--narrow">
          <span>{t('base.product')}</span>
          <select value={productId} onChange={(e) => setProductId(e.target.value)} required>
            <option value="">{t('campaigns.choose')}</option>
            {products.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('campaigns.vulnerability')}</span>
          <input
            className="mono"
            value={vulnerability}
            onChange={(e) => setVulnerability(e.target.value)}
            placeholder="CVE-2026-12345"
            maxLength={100}
            spellCheck={false}
            autoComplete="off"
            required
          />
        </label>
        <label className="field field--narrow">
          <span>{t('campaigns.owner')}</span>
          <input value={owner} onChange={(e) => setOwner(e.target.value)} placeholder={t('campaigns.ownerPlaceholder')} maxLength={200} required />
        </label>
        <label className="field field--narrow">
          <span>{t('campaigns.due')}</span>
          <input type="date" value={due} onChange={(e) => setDue(e.target.value)} />
        </label>
        <label className="field form-inline__full">
          <span>{t('campaigns.titleOptional')}</span>
          <input value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} />
        </label>
        <button type="submit" className="button-primary" disabled={busy || !productId || !vulnerability.trim() || !owner.trim()}>
          {t('campaigns.create')}
        </button>
      </form>
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
    </section>
  );
}
