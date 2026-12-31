// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { Pick as PickOne } from '../components/PickField';
import { everyPage, largestPage } from '../api/everyPage';
import { useEffect, useState, type FormEvent } from 'react';
import * as campaignsApi from '../api/campaigns';
import type { CampaignSort, CampaignSummary } from '../api/campaigns';
import { ApiError } from '../api/client';
import type { ExploitSources } from '../api/exploitData';
import type { Membership } from '../api/identity';
import { AddForm } from '../components/AddForm';
import { ExploitBadge, ExploitSourcesLine } from '../components/Exploitation';
import { FilterNote, FilterSelect, ListTools, SearchField, SortSelect, SortTh } from '../components/ListTools';
import { holds, sorted } from '../components/listOrder';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { currentSearch, Link, navigate, useFilters } from '../router';
import { SubjectField, subjectBody, type SubjectChoice } from '../components/SubjectField';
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
  const [filters, setFilters] = useFilters(['status', 'productId', 'q', 'sort', 'desc'] as const);
  const { status, productId, q = '' } = filters;
  const sort = filters.sort ?? 'newest';
  const desc = filters.desc === 'true';
  // The server knows what is exploited; every other order needs only what the list already holds.
  const asked: CampaignSort = sort === 'priority' ? 'priority' : 'newest';

  useEffect(() => {
    const controller = new AbortController();
    client.listCampaigns(tenant.tenantId, controller.signal, asked).then(
      (page) => setLoad({ kind: 'ready', items: page.items, sources: page.exploitSources ?? null }),
      () => !controller.signal.aborted && setLoad({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, asked]);

  const all = load.kind === 'ready' ? load.items : [];
  const isOpen = (c: CampaignSummary) => c.campaign.status === 'open' || c.campaign.status === 'reopened';
  const items = sorted(
    all.filter(
      (c) =>
        holds(q, c.campaign.title, c.campaign.subject.identifier, c.campaign.subject.title ?? '', c.campaign.productName, c.campaign.ownerRef) &&
        (!status || isOpen(c) === (status === 'open')) &&
        (!productId || c.campaign.productId === productId),
    ),
    {
      due: (c: CampaignSummary) => (c.campaign.dueAt ? new Date(c.campaign.dueAt).getTime() : null),
      tasks: (c: CampaignSummary) => -c.openTasks,
      name: (c: CampaignSummary) => c.campaign.title,
    }[sort],
    desc,
  );
  const order = (by: string, reverse: boolean) => setFilters({ sort: by === 'newest' ? '' : by, desc: reverse ? 'true' : '' });
  const heading = { sort, desc, onSort: order };

  return (
    <>
      <header className="page-header">
        <h1>{t('campaigns.title')}</h1>
        <p className="lead">{t('campaigns.lead')}</p>
        {canEditRegistry(tenant) && <CreateCampaign tenant={tenant} client={client} />}
      </header>

      <section className="panel" aria-labelledby="campaigns-list">
        <h2 id="campaigns-list" className="visually-hidden">
          {t('campaigns.title')}
        </h2>
        <ListTools>
          <SearchField label={t('campaigns.search')} value={q} onChange={(value) => setFilters({ q: value })} />
          <FilterSelect
            label={t('campaigns.status')}
            all={t('campaigns.allStatuses')}
            value={status ?? ''}
            options={[
              { value: 'open', label: t('campaigns.onlyOpen') },
              { value: 'closed', label: t('campaigns.onlyClosed') },
            ]}
            onChange={(value) => setFilters({ status: value })}
          />
          <FilterSelect
            label={t('base.product')}
            all={t('dash.allProducts')}
            value={productId ?? ''}
            options={[...new Map(all.map((c) => [c.campaign.productId, c.campaign.productName]))].map(([value, label]) => ({ value, label }))}
            onChange={(value) => setFilters({ productId: value })}
          />
          <SortSelect
            value={sort}
            desc={desc}
            options={(['newest', 'priority', 'due', 'tasks', 'name'] as const).map((s) => ({ value: s, label: t(`campaigns.sort.${s}` as MessageKey) }))}
            onChange={order}
          />
        </ListTools>
        <FilterNote
          shown={items.length}
          all={all.length}
          active={Boolean(q || status || productId)}
          onClear={() => setFilters({ q: '', status: '', productId: '' })}
        />
        {load.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {load.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {load.kind === 'ready' && items.length === 0 && <p className="hint">{t(all.length > 0 ? 'list.none' : 'campaigns.none')}</p>}
        {items.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <SortTh by="name" {...heading}>
                    {t('campaigns.campaign')}
                  </SortTh>
                  <th scope="col">{t('campaigns.status')}</th>
                  <th scope="col">{t('campaigns.scope')}</th>
                  <SortTh by="tasks" {...heading}>
                    {t('campaigns.openTasks')}
                  </SortTh>
                  <SortTh by="due" {...heading}>
                    {t('campaigns.due')}
                  </SortTh>
                </tr>
              </thead>
              <tbody>
                {items.map(({ campaign: c, included, excluded, openTasks, exploitation }) => (
                  <tr key={c.id}>
                    <td data-label={t('campaigns.campaign')}>
                      <Link href={`/campaigns/${c.id}`}>{c.title}</Link>
                      <span className="hint observation__sub">
                        <span className="mono">{c.subject.identifier}</span> · {c.productName} · {c.ownerRef}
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
  const [about, setAbout] = useState<SubjectChoice>(
    params.has('knownIssueId')
      ? { kind: 'known_issue', value: params.get('knownIssueId') ?? '' }
      : { kind: 'vulnerability', value: params.get('vulnerabilityId') ?? '' },
  );
  const [issueNumber, setIssueNumber] = useState(params.get('issue') ?? '');
  const [owner, setOwner] = useState('');
  const [due, setDue] = useState('');
  const [title, setTitle] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    everyPage((c) => client.listProducts(tenant.tenantId, false, c, controller.signal, undefined, largestPage)).then(setProducts, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client
      .createCampaign(tenant.tenantId, {
        productId,
        ...subjectBody(about),
        ownerRef: owner.trim(),
        title:
          title.trim() ||
          t('campaigns.defaultTitle')
            .replace('{vulnerability}', about.kind === 'known_issue' ? issueNumber : about.value.trim())
            .replace('{product}', products.find((p) => p.id === productId)?.name ?? ''),
        ...(due ? { dueAt: endOfDay(due) } : {}),
      })
      .then(
        (created) => navigate(`/campaigns/${created.campaign.id}`),
        (err: unknown) => {
          setBusy(false);
          if (err instanceof ApiError && err.status === 409) setError(t(about.kind === 'known_issue' ? 'campaigns.runningIssue' : 'campaigns.running'));
          else if (err instanceof ApiError && err.errors?.vulnerabilityId) setError(t('exposure.unknownVulnerability'));
          else setError(t('campaign.failed'));
        },
      );
  };

  return (
    <div className="page-add" id="campaigns-new">
      <AddForm label={t('campaigns.new')} defaultOpen={params.has('vulnerabilityId') || params.has('knownIssueId')}>
        <p className="hint">{t('campaigns.scopeHint')}</p>
        <form className="form-inline" onSubmit={submit}>
          <label className="field field--narrow">
            <span>{t('base.product')}</span>
            <PickOne
              value={productId}
              required
              all={t('campaigns.choose')}
              options={products.map((p) => ({ value: p.id, label: p.name }))}
              onChange={(v) => {
                setProductId(v);
                if (about.kind === 'known_issue') setAbout({ kind: 'known_issue', value: '' });
              }}
            />
          </label>
          <SubjectField
            tenant={tenant}
            productId={productId}
            choice={about}
            vulnerabilityLabel={t('campaigns.vulnerability')}
            onChange={(choice, issue) => {
              setAbout(choice);
              setIssueNumber(issue?.issue.externalId ?? '');
            }}
          />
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
          <button type="submit" className="button-primary" disabled={busy || !productId || !about.value.trim() || !owner.trim()}>
            {t('campaigns.create')}
          </button>
        </form>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
      </AddForm>
    </div>
  );
}
