// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import * as fleetApi from '../api/fleet';
import { consistencyStates, freshnessStates, supportStates, updateStates } from '../api/fleet';
import type { AdoptionGroup, Fleet as FleetData, FleetQuery, FleetRow } from '../api/fleet';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { Customer } from '../api/installedBase';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { questionHref } from '../api/questions';
import { summaryHref } from '../api/reporting';
import { consistencyTag, freshnessTag } from '../components/FleetPanel';
import { supportTag, updateTag } from '../components/ReleaseLifecycle';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { currentSearch, Link, navigate } from '../router';

export type FleetPageClient = Pick<typeof fleetApi, 'getFleet'> &
  Pick<typeof productsApi, 'listProducts'> &
  Pick<typeof baseApi, 'listCustomers'>;

const defaultClient: FleetPageClient = { getFleet: fleetApi.getFleet, listProducts: productsApi.listProducts, listCustomers: baseApi.listCustomers };

type Dimension = 'update' | 'support' | 'freshness' | 'consistency';

/** One count group: its query key, the totals field, the states in order, their tags and label prefix. */
const groups: { key: Dimension; field: 'updateState' | 'supportState' | 'freshness' | 'consistency'; states: string[]; tag: Record<string, string>; label: string }[] =
  [
    { key: 'update', field: 'updateState', states: updateStates, tag: updateTag, label: 'support.update' },
    { key: 'support', field: 'supportState', states: supportStates, tag: supportTag, label: 'support.state' },
    { key: 'freshness', field: 'freshness', states: freshnessStates, tag: freshnessTag, label: 'fleet.freshness' },
    { key: 'consistency', field: 'consistency', states: consistencyStates, tag: consistencyTag, label: 'fleet.consistency' },
  ];

type Filters = Pick<FleetQuery, 'productId' | 'customerId' | Dimension>;

const keys = ['productId', 'customerId', 'update', 'support', 'freshness', 'consistency'] as const;

function readFilters(search: string): Filters {
  const q = new URLSearchParams(search);
  const f: Record<string, string> = {};
  for (const k of keys) {
    const v = q.get(k);
    if (v) f[k] = v;
  }
  return f as Filters;
}

function writeFilters(f: Filters) {
  const q = new URLSearchParams();
  for (const k of keys) if (f[k]) q.set(k, String(f[k]));
  const s = q.toString();
  navigate(`/fleet${s ? `?${s}` : ''}`, { replace: true });
}

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

/**
 * The fleet dashboard (WF-07, FR-025–028, PSCP-048, docs/44): what runs where, whether it is up to date by the release
 * policy, how fresh the evidence is and whether nodes agree. Every count is over the whole scope; filters only narrow the
 * list. Nothing here is about vulnerabilities, which have their own view.
 */
export function Fleet({ tenant, client = defaultClient }: { tenant: Membership; client?: FleetPageClient }) {
  const { t, formatDateTime, formatDate } = useI18n();
  const [filters, setFilters] = useState<Filters>(() => readFilters(currentSearch()));
  const [data, setData] = useState<Load<FleetData>>({ kind: 'loading' });
  const [rows, setRows] = useState<FleetRow[]>([]);
  const [next, setNext] = useState<string | null>(null);
  const [backlog, setBacklog] = useState<Load<FleetData>>({ kind: 'loading' });
  const [products, setProducts] = useState<Product[]>([]);
  const [customers, setCustomers] = useState<Customer[]>([]);

  useEffect(() => {
    const controller = new AbortController();
    client.listProducts(tenant.tenantId, false, null, controller.signal).then((p) => setProducts(p.items), () => undefined);
    client.listCustomers(tenant.tenantId, false, null, controller.signal).then((p) => setCustomers(p.items), () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  useEffect(() => {
    const controller = new AbortController();
    client.getFleet(tenant.tenantId, { ...filters, limit: 50 }, controller.signal).then(
      (value) => {
        setData({ kind: 'ready', value });
        setRows(value.items);
        setNext(value.nextCursor);
      },
      () => !controller.signal.aborted && setData({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, filters]);

  const scope = { productId: filters.productId, customerId: filters.customerId };
  useEffect(() => {
    const controller = new AbortController();
    client
      .getFleet(tenant.tenantId, { productId: scope.productId, customerId: scope.customerId, backlog: true, limit: 10 }, controller.signal)
      .then(
        (value) => setBacklog({ kind: 'ready', value }),
        () => !controller.signal.aborted && setBacklog({ kind: 'failed' }),
      );
    return () => controller.abort();
  }, [client, tenant.tenantId, scope.productId, scope.customerId]);

  const update = (change: Filters) => {
    const all: Filters = { ...filters, ...change };
    const merged = Object.fromEntries(Object.entries(all).filter(([, v]) => v)) as Filters;
    setData({ kind: 'loading' });
    if ('productId' in change || 'customerId' in change)
      setBacklog({ kind: 'loading' });
    setFilters(merged);
    writeFilters(merged);
  };

  const more = () => {
    if (!next) return;
    client.getFleet(tenant.tenantId, { ...filters, limit: 50, cursor: next }).then(
      (value) => {
        setRows((r) => [...r, ...value.items]);
        setNext(value.nextCursor);
      },
      () => undefined,
    );
  };

  const f = data.kind === 'ready' ? data.value : null;
  const active = groups.filter((g) => filters[g.key]);
  const label = (g: (typeof groups)[number], state: string) => t(`${g.label}.${state}` as MessageKey);

  return (
    <>
      <header className="page-header">
        <h1>{t('dash.title')}</h1>
        <p className="lead">{t('dash.lead')}</p>
        <p className="hint">
          {t('dash.notCve')} <Link href="/vulnerabilities">{t('dash.toVulnerabilities')}</Link>
        </p>
        <p>
          <Link href="/fleet/reports" className="button-link">
            {t('freports.link')}
          </Link>{' '}
          <Link href={questionHref('stale_evidence')} className="button-link">
            {t('questions.q.stale_evidence')}
          </Link>{' '}
          <Link href={summaryHref({ subject: 'evidence_gaps', productId: filters.productId, customerId: filters.customerId })} className="button-link">
            {t('summary.title.evidence_gaps')}
          </Link>
        </p>
      </header>

      <section className="panel" aria-labelledby="dash-scope">
        <h2 id="dash-scope" className="visually-hidden">
          {t('dash.scope')}
        </h2>
        <div className="form-row form-row--even">
          <label className="field">
            <span>{t('base.product')}</span>
            <select value={filters.productId ?? ''} onChange={(e) => update({ productId: e.target.value || undefined })}>
              <option value="">{t('dash.allProducts')}</option>
              {products.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('base.customer')}</span>
            <select value={filters.customerId ?? ''} onChange={(e) => update({ customerId: e.target.value || undefined })}>
              <option value="">{t('dash.allCustomers')}</option>
              {customers.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </select>
          </label>
        </div>
      </section>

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
                      const count = (f[g.field] as Record<string, number>)[s] ?? 0;
                      const pressed = filters[g.key] === s;
                      return (
                        <li key={s}>
                          <button
                            type="button"
                            className="dash-count"
                            aria-pressed={pressed}
                            disabled={count === 0 && !pressed}
                            onClick={() => update({ [g.key]: pressed ? undefined : s })}
                          >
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
          </>
        )}
      </section>

      <BacklogPanel load={backlog} />

      {f && <AdoptionPanel groups={f.adoption} />}

      <section className="panel" aria-labelledby="dash-list">
        <div className="panel-head">
          <h2 id="dash-list">
            {t('base.installations')}
            {f && <span className="count">{f.matching}</span>}
          </h2>
          {active.length > 0 && (
            <span className="tag-row">
              {active.map((g) => (
                <button key={g.key} type="button" className="dash-chip" onClick={() => update({ [g.key]: undefined })}>
                  {t(`dash.group.${g.key}` as MessageKey)}: {label(g, String(filters[g.key]))}
                  <span aria-hidden="true"> ×</span>
                  <span className="visually-hidden">, {t('dash.removeFilter')}</span>
                </button>
              ))}
            </span>
          )}
        </div>
        {f && rows.length === 0 && <p className="hint">{active.length > 0 ? t('dash.noMatch') : t('dash.empty')}</p>}
        {rows.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('base.installation')}</th>
                  <th scope="col">{t('dash.group.update')}</th>
                  <th scope="col">{t('dash.group.support')}</th>
                  <th scope="col">{t('dash.group.freshness')}</th>
                  <th scope="col">{t('dash.group.consistency')}</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => (
                  <tr key={r.installationId}>
                    <td>
                      <Link href={`/installations/${r.installationId}`} className="mono">
                        {r.installationExternalId}
                      </Link>
                      <span className="hint observation__sub">
                        {r.customer.name} · {r.product.name}
                        {r.channel && ` · ${r.channel}`}
                      </span>
                    </td>
                    <td data-label={t('dash.group.update')}>
                      <span className={updateTag[r.updateState]}>{t(`support.update.${r.updateState}` as MessageKey)}</span>
                      {r.updateDeadline && (
                        <span className="hint observation__sub">
                          {t('dash.deadline').replace('{date}', formatDate(new Date(r.updateDeadline)))}
                        </span>
                      )}
                    </td>
                    <td data-label={t('dash.group.support')}>
                      <span className={supportTag[r.supportState]}>{t(`support.state.${r.supportState}` as MessageKey)}</span>
                    </td>
                    <td data-label={t('dash.group.freshness')}>
                      <span className={freshnessTag[r.freshness]}>{t(`fleet.freshness.${r.freshness}` as MessageKey)}</span>
                      <span className="hint observation__sub">
                        {t('fleet.coverageValue').replace('{fresh}', String(r.nodesFresh)).replace('{total}', String(r.nodesInScope))}
                      </span>
                    </td>
                    <td data-label={t('dash.group.consistency')}>
                      <span className={consistencyTag[r.consistency]}>{t(`fleet.consistency.${r.consistency}` as MessageKey)}</span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        {next && (
          <button type="button" className="button-secondary" onClick={more}>
            {t('dash.more')}
          </button>
        )}
      </section>
    </>
  );
}

/** Installations that have to move: overdue first, then end of support, then due by deadline. Unknown is a gap, not backlog. */
function BacklogPanel({ load }: { load: Load<FleetData> }) {
  const { t, formatDate } = useI18n();
  const b = load.kind === 'ready' ? load.value : null;
  return (
    <section className="panel" aria-labelledby="dash-backlog" aria-busy={load.kind === 'loading'}>
      <h2 id="dash-backlog">
        {t('dash.backlog')}
        {b && <span className="count">{b.matching}</span>}
      </h2>
      <p className="hint">{t('dash.backlogLead')}</p>
      {b && b.items.length === 0 && <p className="hint">{t('dash.backlogEmpty')}</p>}
      {b && b.items.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('base.installation')}</th>
                <th scope="col">{t('dash.why')}</th>
                <th scope="col">{t('dash.deadlineColumn')}</th>
                <th scope="col">{t('dash.target')}</th>
              </tr>
            </thead>
            <tbody>
              {b.items.map((r) => (
                <tr key={r.installationId}>
                  <td>
                    <Link href={`/installations/${r.installationId}`} className="mono">
                      {r.installationExternalId}
                    </Link>
                    <span className="hint observation__sub">
                      {r.customer.name} · {r.product.name}
                    </span>
                  </td>
                  <td data-label={t('dash.why')}>
                    <span className="tag-row">
                      {r.updateState !== 'unknown' && (
                        <span className={updateTag[r.updateState]}>{t(`support.update.${r.updateState}` as MessageKey)}</span>
                      )}
                      {r.supportState === 'eol' && <span className={supportTag.eol}>{t('support.state.eol')}</span>}
                    </span>
                  </td>
                  <td data-label={t('dash.deadlineColumn')}>
                    {r.updateDeadline ? (
                      <time dateTime={r.updateDeadline}>{formatDate(new Date(r.updateDeadline))}</time>
                    ) : r.supportState === 'eol' && r.supportUntil ? (
                      t('dash.supportEnded').replace('{date}', formatDate(new Date(r.supportUntil)))
                    ) : (
                      <span className="hint">{t('dash.noDeadline')}</span>
                    )}
                  </td>
                  <td data-label={t('dash.target')}>
                    {r.recommendedRelease ? (
                      <Link href={`/releases/${r.recommendedRelease.id}`} className="mono">
                        {r.recommendedRelease.releaseExternalId}
                      </Link>
                    ) : (
                      <span className="hint">{t('dash.noTarget')}</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {b && b.matching > b.items.length && (
        <p className="hint">{t('dash.backlogMore').replace('{count}', String(b.matching - b.items.length))}</p>
      )}
    </section>
  );
}

/** Release adoption per product channel; nodes without current evidence stay in the bar as their own share. */
function AdoptionPanel({ groups: adoption }: { groups: AdoptionGroup[] }) {
  const { t, formatDate } = useI18n();
  const pct = (n: number, of: number) => (of === 0 ? 0 : Math.round((n / of) * 1000) / 10);
  return (
    <section className="panel" aria-labelledby="dash-adoption">
      <h2 id="dash-adoption">{t('dash.adoption')}</h2>
      <p className="hint">{t('dash.adoptionLead')}</p>
      {adoption.length === 0 && <p className="hint">{t('dash.empty')}</p>}
      {adoption.map((g) => {
        const unknown = g.nodesInScope - g.nodesKnown;
        return (
          <div key={`${g.product.id}:${g.channel ?? ''}`} className="adoption">
            <h3 className="subhead">
              <Link href={`/products/${g.product.id}`}>{g.product.name}</Link>
              <span className="hint">
                {' '}
                · {g.channel ? t('dash.channel').replace('{name}', g.channel) : t('dash.noPolicy')}
              </span>
            </h3>
            <p className="hint">
              {t('dash.adoptionFacts')
                .replace('{installations}', String(g.installations))
                .replace('{known}', String(g.nodesKnown))
                .replace('{nodes}', String(g.nodesInScope))}
              {g.updateDeadline && ` ${t('dash.deadline').replace('{date}', formatDate(new Date(g.updateDeadline)))}.`}
            </p>
            <ul className="adoption__list">
              {g.releases.map((r) => (
                <li key={r.release.id}>
                  <span className="adoption__name">
                    <Link href={`/releases/${r.release.id}`} className="mono">
                      {r.release.releaseExternalId}
                    </Link>{' '}
                    <span className="hint">{r.release.versionLabel}</span>
                    {r.recommended && <span className="tag tag--flush tag--info">{t('dash.recommended')}</span>}
                    {r.supportState === 'eol' && <span className={supportTag.eol}>{t('support.state.eol')}</span>}
                  </span>
                  <span className="adoption__bar" aria-hidden="true">
                    <span style={{ width: `${pct(r.nodes, g.nodesInScope)}%` }} />
                  </span>
                  <span className="adoption__n">{t('dash.nodesOf').replace('{count}', String(r.nodes)).replace('{pct}', String(pct(r.nodes, g.nodesInScope)))}</span>
                </li>
              ))}
              {unknown > 0 && (
                <li className="adoption__unknown">
                  <span className="adoption__name">{t('dash.unknownNodes')}</span>
                  <span className="adoption__bar adoption__bar--unknown" aria-hidden="true">
                    <span style={{ width: `${pct(unknown, g.nodesInScope)}%` }} />
                  </span>
                  <span className="adoption__n">{t('dash.nodesOf').replace('{count}', String(unknown)).replace('{pct}', String(pct(unknown, g.nodesInScope)))}</span>
                </li>
              )}
            </ul>
          </div>
        );
      })}
    </section>
  );
}
