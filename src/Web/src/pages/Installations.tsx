// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { pageSize } from '../components/ShowMore';
import { everyPage, largestPage } from '../api/everyPage';
import { useEffect, useState } from 'react';
import * as fleetApi from '../api/fleet';
import { consistencyStates, freshnessStates, installationSorts, standingStates, supportStates, updateStates } from '../api/fleet';
import type { Fleet, FleetQuery, FleetRow } from '../api/fleet';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { Customer, Installation } from '../api/installedBase';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { questionHref } from '../api/questions';
import { summaryHref } from '../api/reporting';
import { consistencyTag, freshnessTag } from '../components/FleetPanel';
import { InstallationTable } from '../components/InstallationTable';
import { FilterNote, FilterSelect, FilterToggle, ListTools, SearchField, SortSelect, SortTh } from '../components/ListTools';
import { supportTag, updateTag } from '../components/ReleaseLifecycle';
import { StandingCell, StandingNote, standingTag } from '../components/Standing';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, useFilters } from '../router';
import { canEditOrganisation, canEditRegistry } from './Products';

export type InstallationsClient = Pick<typeof fleetApi, 'getFleet'> &
  Pick<typeof productsApi, 'listProducts'> &
  Pick<typeof baseApi, 'listCustomers' | 'listInstallations'>;

const defaultClient: InstallationsClient = {
  getFleet: fleetApi.getFleet,
  listProducts: productsApi.listProducts,
  listCustomers: baseApi.listCustomers,
  listInstallations: baseApi.listInstallations,
};

/** One count group: its query key, the totals field, the states in order, their tags and label prefix. */
const groups: {
  key: 'vulnerability' | 'update' | 'support' | 'freshness' | 'consistency';
  counts: (f: Fleet) => Record<string, number> | undefined;
  states: readonly string[];
  tag: Record<string, string>;
  label: string;
}[] = [
  {
    key: 'vulnerability',
    counts: (f) => f.vulnerabilities?.installations,
    states: standingStates,
    tag: standingTag,
    label: 'standing',
  },
  {
    key: 'update',
    counts: (f) => f.updateState,
    states: updateStates,
    tag: updateTag,
    label: 'support.update',
  },
  {
    key: 'support',
    counts: (f) => f.supportState,
    states: supportStates,
    tag: supportTag,
    label: 'support.state',
  },
  {
    key: 'freshness',
    counts: (f) => f.freshness,
    states: freshnessStates,
    tag: freshnessTag,
    label: 'fleet.freshness',
  },
  {
    key: 'consistency',
    counts: (f) => f.consistency,
    states: consistencyStates,
    tag: consistencyTag,
    label: 'fleet.consistency',
  },
];

const environments = ['production', 'staging', 'test', 'other'] as const;

/** Everything the address may say about the list; the first two are its scope, which the counts follow. */
const keys = [
  'productId',
  'customerId',
  'vulnerability',
  'update',
  'support',
  'freshness',
  'consistency',
  'environment',
  'backlog',
  'q',
  'sort',
  'desc',
] as const;
type Filters = Partial<Record<(typeof keys)[number], string>>;

/** Half as many at a time on a phone, where every installation is a card. */

const asked = (f: Filters): FleetQuery =>
  ({
    ...f,
    vulnerabilities: true,
    backlog: f.backlog === 'true' || undefined,
    desc: f.desc === 'true' || undefined,
    sort: f.sort ?? 'urgency',
    limit: pageSize(),
  }) as FleetQuery;

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

/**
 * The one list of installations (WF-07, FR-020–028, PSCP-139, docs/44): what runs where, which known
 * vulnerabilities affect it (PSCP-172), whether it is up to date by the release policy, how fresh the evidence is and whether
 * servers agree. Every count is over the whole scope; the filters only narrow the list.
 */
export function Installations({ tenant, client = defaultClient }: { tenant: Membership; client?: InstallationsClient }) {
  const { t, formatDateTime } = useI18n();
  const [filters, setFilters] = useFilters(keys);
  const [data, setData] = useState<Load<Fleet>>({ kind: 'loading' });
  const [rows, setRows] = useState<FleetRow[]>([]);
  const [next, setNext] = useState<string | null>(null);
  const [products, setProducts] = useState<Product[]>([]);
  const [customers, setCustomers] = useState<Customer[]>([]);

  useEffect(() => {
    const controller = new AbortController();
    everyPage((c) => client.listProducts(tenant.tenantId, false, c, controller.signal, undefined, largestPage)).then(setProducts, () => undefined);
    everyPage((c) => client.listCustomers(tenant.tenantId, false, c, controller.signal, undefined, largestPage)).then(setCustomers, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  useEffect(() => {
    const controller = new AbortController();
    client.getFleet(tenant.tenantId, asked(filters), controller.signal).then(
      (value) => {
        setData({ kind: 'ready', value });
        setRows(value.items);
        setNext(value.nextCursor);
      },
      () => !controller.signal.aborted && setData({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, filters]);

  const more = () => {
    if (!next || data.kind !== 'ready') return;
    const { value: shown } = data;
    client.getFleet(tenant.tenantId, { ...asked(filters), cursor: next }).then(
      (value) =>
        // A filter changed meanwhile: the newer list stays.
        setData((now) => {
          if (now.kind !== 'ready' || now.value !== shown) return now;
          setRows((r) => [...r, ...value.items]);
          setNext(value.nextCursor);
          return now;
        }),
      () => undefined,
    );
  };

  const f = data.kind === 'ready' ? data.value : null;
  const sort = filters.sort ?? 'urgency';
  const desc = filters.desc === 'true';
  const order = (by: string, reverse: boolean) =>
    setFilters({
      sort: by === 'urgency' ? undefined : by,
      desc: reverse ? 'true' : undefined,
    });
  const narrowed = Boolean(filters.q || filters.backlog || filters.environment || groups.some((g) => filters[g.key]));
  const clear = () =>
    setFilters({
      q: '',
      backlog: '',
      environment: '',
      vulnerability: '',
      update: '',
      support: '',
      freshness: '',
      consistency: '',
    });
  const label = (g: (typeof groups)[number], state: string) => t(`${g.label}.${state}` as MessageKey);

  return (
    <>
      <header className="page-header">
        <h1>{t('dash.title')}</h1>
        <p className="lead">{t('dash.lead')}</p>
        {(canEditRegistry(tenant) || canEditOrganisation(tenant)) && (
          <div className="page-add actions-row">
            {canEditOrganisation(tenant) && (
              <Link href="/installations/import" className="button-secondary">
                {t('base.import')}
              </Link>
            )}
            {canEditRegistry(tenant) && (
              <Link href="/installations/new" className="button-primary">
                {t('base.addInstallation')}
              </Link>
            )}
          </div>
        )}
        <p className="actions-row">
          <Link href={questionHref('stale_evidence')}>{t('questions.q.stale_evidence')}</Link>
          <Link
            href={summaryHref({
              subject: 'evidence_gaps',
              productId: filters.productId,
              customerId: filters.customerId,
            })}
          >
            {t('summary.title.evidence_gaps')}
          </Link>
        </p>
      </header>

      {data.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}

      <section className="panel" aria-labelledby="dash-state" aria-busy={data.kind === 'loading'}>
        <h2 id="dash-state">{t('dash.state')}</h2>
        {f && (
          <>
            <p className="dash-denominator">
              {t('dash.denominator')
                .replace('{installations}', String(f.installations))
                .replace('{fresh}', String(f.nodesFresh))
                .replace('{nodes}', String(f.nodesInScope))}
            </p>
            <div className="dash-groups">
              {groups.map((g) => (
                <div key={g.key} className="dash-group" role="group" aria-labelledby={`dash-${g.key}`}>
                  <h3 id={`dash-${g.key}`} className="subhead">
                    {t(`dash.group.${g.key}` as MessageKey)}
                  </h3>
                  <ul>
                    {g.states.map((s) => {
                      const count = g.counts(f)?.[s] ?? 0;
                      const pressed = filters[g.key] === s;
                      if (count === 0 && !pressed) return null;
                      return (
                        <li key={s}>
                          <button type="button" className="dash-count" aria-pressed={pressed} onClick={() => setFilters({ [g.key]: pressed ? '' : s })}>
                            <span className={g.tag[s]}>{label(g, s)}</span>
                            <span className="dash-count__n">{count}</span>
                          </button>
                        </li>
                      );
                    })}
                  </ul>
                </div>
              ))}
            </div>
            <p className="hint">
              {t('overview.evaluatedAt').replace('{time}', formatDateTime(new Date(f.evaluatedAt)))}
              {f.truncated && ` ${t('dash.truncated')}`}
            </p>
            {f.vulnerabilities && <StandingNote totals={f.vulnerabilities} />}
          </>
        )}
      </section>

      <section className="panel" aria-labelledby="dash-list" aria-busy={data.kind === 'loading'}>
        <h2 id="dash-list">
          {t('base.installations')}
          {f && <span className="count">{f.matching}</span>}
        </h2>
        <ListTools>
          <SearchField label={t('dash.search')} value={filters.q ?? ''} onChange={(q) => setFilters({ q })} />
          <FilterSelect
            label={t('base.product')}
            all={t('dash.allProducts')}
            value={filters.productId ?? ''}
            options={products.map((p) => ({ value: p.id, label: p.name }))}
            onChange={(productId) => setFilters({ productId })}
          />
          <FilterSelect
            label={t('base.customer')}
            all={t('dash.allCustomers')}
            value={filters.customerId ?? ''}
            options={customers.map((c) => ({ value: c.id, label: c.name, hint: c.externalId }))}
            onChange={(customerId) => setFilters({ customerId })}
          />
          <FilterSelect
            label={t('base.environment')}
            all={t('dash.allEnvironments')}
            value={filters.environment ?? ''}
            options={environments.map((e) => ({
              value: e,
              label: t(`environment.${e}` as MessageKey),
            }))}
            onChange={(environment) => setFilters({ environment })}
          />
          <FilterToggle
            label={t('dash.toMove')}
            count={f?.backlog}
            pressed={filters.backlog === 'true'}
            onChange={(pressed) => setFilters({ backlog: pressed ? 'true' : '' })}
          />
          <SortSelect
            value={sort}
            desc={desc}
            options={installationSorts.map((s) => ({
              value: s,
              label: t(`dash.sort.${s}` as MessageKey),
            }))}
            onChange={order}
          />
        </ListTools>
        {groups.some((g) => filters[g.key]) && (
          <p className="tag-row">
            {groups
              .filter((g) => filters[g.key])
              .map((g) => (
                <button key={g.key} type="button" className="dash-chip" onClick={() => setFilters({ [g.key]: '' })}>
                  {t(`dash.group.${g.key}` as MessageKey)}: {label(g, String(filters[g.key]))}
                  <span aria-hidden="true"> ×</span>
                  <span className="visually-hidden">, {t('dash.removeFilter')}</span>
                </button>
              ))}
          </p>
        )}
        {f && <FilterNote shown={f.matching} all={f.installations} active={narrowed} onClear={clear} />}
        {data.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {f && rows.length === 0 && <p className="hint">{t(narrowed ? 'dash.noMatch' : 'base.noInstallations')}</p>}
        {rows.length > 0 && <StateTable rows={rows} sort={sort} desc={desc} onSort={order} />}
        {next && (
          <div>
            <button type="button" className="button-secondary" onClick={more}>
              {t('dash.more')}
            </button>
          </div>
        )}
      </section>

      <Withdrawn tenant={tenant} client={client} />
    </>
  );
}

function StateTable({ rows, sort, desc, onSort }: { rows: FleetRow[]; sort: string; desc: boolean; onSort: (sort: string, desc: boolean) => void }) {
  const { t, formatDate } = useI18n();
  const heading = { sort, desc, onSort };
  return (
    <div className="table-wrap">
      <table className="table table--stack">
        <thead>
          <tr>
            <SortTh by="name" {...heading}>
              {t('base.installation')}
            </SortTh>
            <SortTh by="customer" {...heading}>
              {t('base.customer')}
            </SortTh>
            <th scope="col">{t('dash.version')}</th>
            <th scope="col">{t('dash.group.vulnerability')}</th>
            <SortTh by="urgency" {...heading}>
              {t('dash.group.update')}
            </SortTh>
            <th scope="col">{t('dash.group.freshness')}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => {
            const toMove = r.updateState === 'overdue' || r.updateState === 'update_due' || r.supportState === 'eol';
            const more = r.releases.length - 2;
            // Without a version nothing below can be said, so the lack is named once, in the last column.
            const unknown = r.updateState === 'unknown' && r.supportState === 'unknown';
            return (
              <tr key={r.installationId}>
                <td className="cell-line">
                  <Link href={`/installations/${r.installationId}`} className="mono">
                    {r.installationExternalId}
                  </Link>
                  <span className="hint observation__sub">{t(`environment.${r.environment}` as MessageKey)}</span>
                </td>
                <td data-label={t('base.customer')}>
                  <Link href={`/customers/${r.customer.id}`}>{r.customer.name}</Link>
                  <span className="hint observation__sub">
                    {r.product.name}
                    {r.channel && ` · ${r.channel}`}
                  </span>
                </td>
                <td data-label={t('dash.version')}>
                  {r.releases.length === 0 && <span className="hint">{t('dash.versionUnknown')}</span>}
                  {r.releases.slice(0, 2).map((x) => (
                    <Link key={x.release.id} href={`/releases/${x.release.id}`} className="mono block" title={x.release.releaseExternalId}>
                      {x.release.versionLabel}
                    </Link>
                  ))}
                  {more > 0 && <span className="hint observation__sub">{t('dash.moreVersions').replace('{count}', String(more))}</span>}
                  {toMove && r.recommendedRelease && (
                    <span className="hint observation__sub">{t('dash.recommendedIs').replace('{version}', r.recommendedRelease.versionLabel)}</span>
                  )}
                </td>
                <td data-label={t('dash.group.vulnerability')}>
                  <StandingCell standing={r.vulnerabilities} />
                </td>
                <td data-label={t('dash.group.update')}>
                  {unknown ? (
                    <span className="hint">{t(r.releases.length === 0 ? 'dash.needsVersion' : 'dash.noPolicy')}</span>
                  ) : (
                    <>
                      <span className={updateTag[r.updateState]}>{t(`support.update.${r.updateState}` as MessageKey)}</span>
                      {r.updateDeadline && (
                        <span className="hint observation__sub">{t('dash.deadline').replace('{date}', formatDate(new Date(r.updateDeadline)))}</span>
                      )}
                      {r.supportState === 'eol' && (
                        <span className="hint observation__sub">
                          {r.supportUntil ? t('dash.supportEnded').replace('{date}', formatDate(new Date(r.supportUntil))) : t('support.state.eol')}
                        </span>
                      )}
                    </>
                  )}
                </td>
                <td className="cell-line" data-label={t('dash.group.freshness')}>
                  <span className={freshnessTag[r.freshness]}>{t(`fleet.freshness.${r.freshness}` as MessageKey)}</span>
                  <span className="hint observation__sub">
                    {r.nodesInScope === 0
                      ? t('dash.noServers')
                      : t('fleet.coverageValue').replace('{fresh}', String(r.nodesFresh)).replace('{total}', String(r.nodesInScope))}
                  </span>
                  {(r.consistency === 'rollout' || r.consistency === 'divergent') && (
                    <span className={consistencyTag[r.consistency]}>{t(`fleet.consistency.${r.consistency}` as MessageKey)}</span>
                  )}
                </td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

/** Installations out of scope for good. Their history stays, so they can be found, but they count nowhere. */
function Withdrawn({ tenant, client }: { tenant: Membership; client: InstallationsClient }) {
  const { t } = useI18n();
  const [items, setItems] = useState<Installation[] | 'failed' | null>(null);
  const [next, setNext] = useState<string | null>(null);
  const load = (cursor: string | null) =>
    client.listInstallations(tenant.tenantId, { status: 'decommissioned' }, cursor).then(
      (p) => {
        setItems((now) => [...(Array.isArray(now) ? now : []), ...p.items]);
        setNext(p.page.nextCursor);
      },
      () => setItems('failed'),
    );
  return (
    <details className="add-form" onToggle={(e) => e.currentTarget.open && items === null && void load(null)}>
      <summary className="add-form__summary">
        <span className="add-form__icon" aria-hidden="true" />
        {t('dash.withdrawn')}
      </summary>
      <div className="add-form__body">
        {items === null && <p className="hint">{t('products.loading')}</p>}
        {items === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {Array.isArray(items) && items.length === 0 && <p className="hint">{t('dash.withdrawnNone')}</p>}
        {Array.isArray(items) && items.length > 0 && <InstallationTable items={items} showCustomer />}
        {next && (
          <button type="button" className="button-secondary" onClick={() => void load(next)}>
            {t('dash.more')}
          </button>
        )}
      </div>
    </details>
  );
}
