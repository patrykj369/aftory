// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as craApi from '../api/cra';
import {
  awarenessSources,
  caseKinds,
  incidentCriteria,
  stepTypes,
  type AwarenessSource,
  type CraCandidates,
  type CraCase,
  type CraCaseKind,
  type CraClosure,
  type CraStage,
  type CraStepType,
  type IncidentCriterion,
} from '../api/cra';
import type { Membership } from '../api/identity';
import * as productsApi from '../api/products';
import type { Page, Product, Release } from '../api/products';
import { AddForm } from '../components/AddForm';
import type { AiAssistClient } from '../components/AiAssist';
import { CraMaterialPanel, type CraMaterialClient } from '../components/CraMaterialPanel';
import { ShortListSearch } from '../components/ListTools';
import { holds } from '../components/listOrder';
import { Tabs } from '../components/Tabs';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate, useFilters, useSearchParam } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type CraClient = Pick<typeof craApi, 'listCraCases' | 'listCraCandidates' | 'openCraCase' | 'getCraCase' | 'recordCraStep'>;
type ProductsClient = Pick<typeof productsApi, 'listProducts'>;
export type CraReleasesClient = Pick<typeof productsApi, 'listReleases'>;

type Load<T> = { kind: 'loading' } | { kind: 'missing' } | { kind: 'failed' } | { kind: 'ready'; value: T };

/** Stating awareness and recording reports is the manufacturer's regulatory decision (docs/54). */
export const canRecordCra = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager');

/** Value for a datetime-local input, in the browser's time zone. */
const localInput = (d: Date) => {
  const pad = (n: number) => String(n).padStart(2, '0');
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
};

const stageTag = (s: CraStage) =>
  s.state === 'overdue' ? 'tag tag--affected' : s.state === 'due' ? 'tag tag--info' : s.state === 'done_late' ? 'tag tag--review' : 'tag';

function StageCell({ stage }: { stage: CraStage }) {
  const { t, formatDateTime } = useI18n();
  const when = stage.doneAt ?? stage.dueAt;
  return (
    <>
      <span className={`${stageTag(stage)} tag--flush`}>{t(`cra.state.${stage.state}` as MessageKey)}</span>
      {when && <span className="observation__sub">{t(stage.doneAt ? 'cra.doneAt' : 'cra.dueAt').replace('{time}', formatDateTime(new Date(when)))}</span>}
    </>
  );
}

/** What a case is called: the vulnerability's identifier, or the name a person gave the incident. */
const caseName = (c: CraCase) => c.vulnerabilityId ?? c.title ?? '';

/** CRA reporting clock for exploited vulnerabilities (PSCP-085) and severe incidents (PSCP-101): cases, KEV prompts and opening a case. */
export function Cra({ tenant, client = craApi, products = productsApi }: { tenant: Membership; client?: CraClient; products?: ProductsClient }) {
  const { t, formatDate } = useI18n();
  const [cases, setCases] = useState<Load<CraCase[]>>({ kind: 'loading' });
  const [candidates, setCandidates] = useState<CraCandidates | null>(null);
  const [productList, setProductList] = useState<Product[]>([]);
  const [prefill, setPrefill] = useState('');
  const mayRecord = canRecordCra(tenant);

  useEffect(() => {
    const controller = new AbortController();
    client.listCraCases(tenant.tenantId, controller.signal).then(
      (value) => setCases({ kind: 'ready', value }),
      () => !controller.signal.aborted && setCases({ kind: 'failed' }),
    );
    client.listCraCandidates(tenant.tenantId, controller.signal).then(setCandidates, () => undefined);
    if (mayRecord)
      products.listProducts(tenant.tenantId, false, null, controller.signal).then(
        (p) => setProductList(p.items),
        () => undefined,
      );
    return () => controller.abort();
  }, [client, products, tenant.tenantId, mayRecord]);

  const [{ q = '' }, setFilters] = useFilters(['q'] as const);
  const all = cases.kind === 'ready' ? cases.value : [];
  const found = all.filter((c) => holds(q, caseName(c), c.productName));
  const open = found.filter((c) => c.clock.status === 'open');
  const closed = found.filter((c) => c.clock.status === 'closed');

  const table = (items: CraCase[]) => (
    <div className="table-wrap">
      <table className="table table--stack">
        <thead>
          <tr>
            <th scope="col">{t('cra.case')}</th>
            <th scope="col">{t('cra.awareAt')}</th>
            <th scope="col">{t('cra.earlyWarning')}</th>
            <th scope="col">{t('cra.notification')}</th>
            <th scope="col">{t('cra.finalReport')}</th>
          </tr>
        </thead>
        <tbody>
          {items.map((c) => (
            <tr key={c.id}>
              <td data-label={t('cra.case')}>
                <Link href={`/cra/${c.id}`} className={c.kind === 'vulnerability' ? 'mono' : undefined}>
                  {caseName(c)}
                </Link>
                <span className="observation__sub">{t(`cra.kind.${c.kind}`)}</span>
                {c.productName && <span className="observation__sub">{c.productName}</span>}
                {c.clock.closure && <span className="observation__sub">{t(`cra.closure.${c.clock.closure}` as MessageKey)}</span>}
              </td>
              <td data-label={t('cra.awareAt')}>
                <time dateTime={c.clock.awareAt}>{formatDate(new Date(c.clock.awareAt))}</time>
              </td>
              <td data-label={t('cra.earlyWarning')}>
                <StageCell stage={c.clock.earlyWarning} />
              </td>
              <td data-label={t('cra.notification')}>
                <StageCell stage={c.clock.notification} />
              </td>
              <td data-label={t('cra.finalReport')}>
                <StageCell stage={c.clock.finalReport} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );

  return (
    <>
      <header className="page-header">
        <h1>{t('cra.title')}</h1>
        <p className="lead">{t('cra.lead')}</p>
      </header>

      <ShortListSearch label={t('cra.search')} value={q} rows={all.length} onChange={(value) => setFilters({ q: value })} />

      <section className="panel" aria-labelledby="cra-open" aria-busy={cases.kind === 'loading'}>
        <h2 id="cra-open">{t('cra.openCases')}</h2>
        {cases.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {cases.kind === 'ready' && open.length === 0 && <p className="hint">{t('cra.noOpen')}</p>}
        {open.length > 0 && table(open)}
      </section>

      {mayRecord && (
        <OpenCase key={prefill} tenant={tenant} client={client} products={productList} vulnerabilityId={prefill} onOpened={(c) => navigate(`/cra/${c.id}`)} />
      )}

      {candidates && (
        <section className="panel" aria-labelledby="cra-candidates">
          <h2 id="cra-candidates">{t('cra.candidates')}</h2>
          <p className="hint">{candidates.kev ? t('cra.candidatesLead').replace('{file}', candidates.kev.fileName) : t('cra.noKev')}</p>
          {candidates.kev && candidates.items.length === 0 && <p className="hint">{t('cra.noCandidates')}</p>}
          {candidates.items.length > 0 && (
            <ul className="catalog">
              {candidates.items.map((c) => (
                <li key={c.vulnerabilityId} className="catalog__item">
                  <span className="catalog__head">
                    <span className="mono">{c.vulnerabilityId}</span>
                    <span className="tag tag--affected">KEV</span>
                  </span>
                  <span className="observation__sub">
                    {t(c.exploitation.viaAlias ? 'cra.kevViaAlias' : 'cra.kevAdded')
                      .replace('{cve}', c.exploitation.cve)
                      .replace('{date}', c.exploitation.kev ? formatDate(new Date(c.exploitation.kev.dateAdded)) : '')}
                  </span>
                  {mayRecord && (
                    <span>
                      <button type="button" className="button-quiet" onClick={() => setPrefill(c.vulnerabilityId)}>
                        {t('cra.openFor')}
                      </button>
                    </span>
                  )}
                </li>
              ))}
            </ul>
          )}
          {candidates.truncated && <p className="hint">{t('cra.truncated')}</p>}
        </section>
      )}

      {closed.length > 0 && (
        <section className="panel" aria-labelledby="cra-closed">
          <h2 id="cra-closed">{t('cra.closedCases')}</h2>
          {table(closed)}
        </section>
      )}
    </>
  );
}

function OpenCase({
  tenant,
  client,
  products,
  vulnerabilityId,
  onOpened,
}: {
  tenant: Membership;
  client: CraClient;
  products: Product[];
  vulnerabilityId: string;
  onOpened: (c: CraCase) => void;
}) {
  const { t } = useI18n();
  const [kind, setKind] = useState<CraCaseKind>('vulnerability');
  const [vulnerability, setVulnerability] = useState(vulnerabilityId);
  const [title, setTitle] = useState('');
  const [criterion, setCriterion] = useState<IncidentCriterion | ''>('');
  const [malicious, setMalicious] = useState<'' | 'suspected' | 'not_suspected'>('');
  const [productId, setProductId] = useState('');
  const [awareAt, setAwareAt] = useState(localInput(new Date()));
  const [source, setSource] = useState<AwarenessSource>(vulnerabilityId ? 'kev_catalogue' : 'customer_report');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const incident = kind === 'severe_incident';
  const panel = useRef<HTMLElement>(null);
  // A candidate chosen lower on the page opens the form up here.
  useEffect(() => {
    if (vulnerabilityId) panel.current?.scrollIntoView?.({ block: 'nearest' });
  }, [vulnerabilityId]);

  const choose = (k: CraCaseKind) => {
    setKind(k);
    setError(null);
    // The KEV catalogue lists vulnerabilities, so it is no source for an incident.
    if (k === 'severe_incident' && source === 'kev_catalogue') setSource('internal_monitoring');
  };

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client
      .openCraCase(tenant.tenantId, {
        kind,
        ...(incident
          ? { title: title.trim(), criterion: criterion || undefined, maliciousSuspected: malicious === '' ? null : malicious === 'suspected' }
          : { vulnerabilityId: vulnerability.trim() }),
        productId: productId || null,
        awareAt: new Date(awareAt).toISOString(),
        awarenessSource: source,
        awarenessNote: note.trim() || null,
      })
      .then(onOpened, (err: unknown) => {
        setBusy(false);
        setError(
          err instanceof ApiError && err.status === 409
            ? t(incident ? 'cra.incidentAlreadyOpen' : 'cra.alreadyOpen')
            : err instanceof ApiError && err.errors
              ? Object.values(err.errors).flat().join(' ')
              : t('cra.failed'),
        );
      });
  };

  return (
    <section className="panel" aria-labelledby="cra-new" ref={panel}>
      <h2 id="cra-new" className="visually-hidden">
        {t('cra.new')}
      </h2>
      <AddForm label={t('cra.new')} defaultOpen={vulnerabilityId !== ''}>
        <div className="segmented" role="group" aria-label={t('cra.kind')}>
          {caseKinds.map((k) => (
            <button key={k} type="button" className="segmented__option" aria-pressed={kind === k} onClick={() => choose(k)}>
              {t(`cra.kind.${k}`)}
            </button>
          ))}
        </div>
        <p className="hint">{t(incident ? 'cra.newIncidentHint' : 'cra.newHint')}</p>
        <form className="form" onSubmit={submit}>
          {incident ? (
            <>
              <label className="field">
                <span>{t('cra.incidentTitle')}</span>
                <input value={title} required maxLength={200} placeholder={t('cra.incidentTitleHint')} onChange={(e) => setTitle(e.target.value)} />
              </label>
              <label className="field">
                <span>{t('cra.criterion')}</span>
                <select value={criterion} required onChange={(e) => setCriterion(e.target.value as IncidentCriterion | '')}>
                  <option value="">{t('cra.choose')}</option>
                  {incidentCriteria.map((c) => (
                    <option key={c} value={c}>
                      {t(`cra.criterion.${c}`)}
                    </option>
                  ))}
                </select>
              </label>
              <label className="field">
                <span>{t('cra.malicious')}</span>
                <select value={malicious} onChange={(e) => setMalicious(e.target.value as typeof malicious)}>
                  <option value="">{t('cra.malicious.unknown')}</option>
                  <option value="suspected">{t('cra.malicious.suspected')}</option>
                  <option value="not_suspected">{t('cra.malicious.not_suspected')}</option>
                </select>
              </label>
            </>
          ) : (
            <label className="field">
              <span>{t('cra.vulnerability')}</span>
              <input value={vulnerability} required maxLength={100} placeholder="CVE-2026-12345" onChange={(e) => setVulnerability(e.target.value)} />
            </label>
          )}
          <label className="field">
            <span>{t('cra.product')}</span>
            <select value={productId} onChange={(e) => setProductId(e.target.value)}>
              <option value="">{t('cra.anyProduct')}</option>
              {products.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
          </label>
          <label className="field">
            <span>{t('cra.awareAt')}</span>
            <input type="datetime-local" value={awareAt} required onChange={(e) => setAwareAt(e.target.value)} />
          </label>
          <label className="field">
            <span>{t('cra.source')}</span>
            <select value={source} onChange={(e) => setSource(e.target.value as AwarenessSource)}>
              {awarenessSources
                .filter((s) => !incident || s !== 'kev_catalogue')
                .map((s) => (
                  <option key={s} value={s}>
                    {t(`cra.source.${s}` as MessageKey)}
                  </option>
                ))}
            </select>
          </label>
          <label className="field">
            <span>{t('cra.note')}</span>
            <input value={note} maxLength={2000} onChange={(e) => setNote(e.target.value)} />
          </label>
          {error && (
            <p className="notice" role="alert">
              {error}
            </p>
          )}
          <button
            type="submit"
            className="button-primary"
            disabled={busy || (incident ? title.trim() === '' || !criterion : vulnerability.trim() === '') || !awareAt}
          >
            {t('cra.openCase')}
          </button>
        </form>
      </AddForm>
    </section>
  );
}

const caseTabs = ['deadlines', 'material', 'history'] as const;

/** One CRA case: the three clocks, what is known and the whole trail (PSCP-085). */
export function CraCaseDetail({
  tenant,
  caseId,
  client = craApi,
  releasesClient = productsApi,
  reporting,
  aiClient,
}: {
  tenant: Membership;
  caseId: string;
  client?: CraClient;
  releasesClient?: CraReleasesClient;
  reporting?: CraMaterialClient;
  aiClient?: AiAssistClient;
}) {
  const { t, formatDateTime, formatDate } = useI18n();
  const asked = useSearchParam('tab');
  const tab = caseTabs.find((x) => x === asked) ?? 'deadlines';
  const [load, setLoad] = useState<Load<CraCase>>({ kind: 'loading' });
  const releases = useReleases(tenant, load.kind === 'ready' ? load.value.productId : null, releasesClient);

  useEffect(() => {
    const controller = new AbortController();
    client.getCraCase(tenant.tenantId, caseId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      (err: unknown) => !controller.signal.aborted && setLoad({ kind: err instanceof ApiError && err.status === 404 ? 'missing' : 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, caseId]);

  if (load.kind === 'loading') return <p className="hint">{t('products.loading')}</p>;
  if (load.kind !== 'ready')
    return (
      <p className="notice" role="alert">
        {t(load.kind === 'missing' ? 'cra.missing' : 'product.failed')}
      </p>
    );

  const c = load.value;
  const incident = c.kind === 'severe_incident';
  const time = (v: string | null) => (v ? <time dateTime={v}>{formatDateTime(new Date(v))}</time> : t('cra.notYet'));
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/cra">{t('cra.title')}</Link>
        </nav>
        <h1 className={incident ? undefined : 'mono-title'}>{caseName(c)}</h1>
        <p className="lead">{t(incident ? 'cra.incidentLead' : 'cra.caseLead')}</p>
        <dl className="facts">
          <div>
            <dt>{t('cra.kind')}</dt>
            <dd>{t(`cra.kind.${c.kind}`)}</dd>
          </div>
          {c.criterion && (
            <div>
              <dt>{t('cra.criterion')}</dt>
              <dd>{t(`cra.criterion.${c.criterion}`)}</dd>
            </div>
          )}
          {incident && (
            <div>
              <dt>{t('cra.malicious')}</dt>
              <dd>
                {t(c.maliciousSuspected === null ? 'cra.malicious.unknown' : c.maliciousSuspected ? 'cra.malicious.suspected' : 'cra.malicious.not_suspected')}
              </dd>
            </div>
          )}
          <div>
            <dt>{t('cra.product')}</dt>
            <dd>{c.productName ?? t('cra.anyProduct')}</dd>
          </div>
          <div>
            <dt>{t('cra.awareAt')}</dt>
            <dd>{time(c.clock.awareAt)}</dd>
          </div>
          <div>
            <dt>{t('cra.source')}</dt>
            <dd>{t(`cra.source.${c.awarenessSource}` as MessageKey)}</dd>
          </div>
          <div>
            <dt>{t('cra.status')}</dt>
            <dd>{c.clock.closure ? t(`cra.closure.${c.clock.closure}` as MessageKey) : t('cra.statusOpen')}</dd>
          </div>
          {c.exploitation?.kev && (
            <div>
              <dt>KEV</dt>
              <dd>
                {t('cra.kevAdded')
                  .replace('{cve}', c.exploitation.cve)
                  .replace('{date}', formatDate(new Date(c.exploitation.kev.dateAdded)))}
              </dd>
            </div>
          )}
        </dl>
        {c.awarenessNote && <p className="hint">{c.awarenessNote}</p>}
      </header>

      <Tabs
        label={caseName(c)}
        items={caseTabs.map((x) => ({
          href: x === 'deadlines' ? `/cra/${c.id}` : `/cra/${c.id}?tab=${x}`,
          label: t(`cra.tab.${x}`),
          current: x === tab,
        }))}
      />

      {/* Stays in the page behind the other tabs, so a step being written survives a look at the material. */}
      <div className="tab-panel" hidden={tab !== 'deadlines'}>
        <section className="panel" aria-labelledby="cra-clocks">
          <h2 id="cra-clocks">{t('cra.clocks')}</h2>
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('cra.stage')}</th>
                  <th scope="col">{t('cra.deadline')}</th>
                  <th scope="col">{t('cra.state')}</th>
                  <th scope="col">{t('cra.done')}</th>
                </tr>
              </thead>
              <tbody>
                {(
                  [
                    ['earlyWarning', 'cra.earlyWarningRule'],
                    ['notification', 'cra.notificationRule'],
                    ['finalReport', incident ? 'cra.incidentFinalReportRule' : 'cra.finalReportRule'],
                  ] as const
                ).map(([key, rule]) => {
                  const s = c.clock[key];
                  return (
                    <tr key={key}>
                      <td data-label={t('cra.stage')}>
                        {t(`cra.${key}` as MessageKey)}
                        <span className="observation__sub">{t(rule)}</span>
                      </td>
                      <td data-label={t('cra.deadline')}>{s.dueAt ? time(s.dueAt) : '—'}</td>
                      <td data-label={t('cra.state')}>
                        <span className={`${stageTag(s)} tag--flush`}>{t(`cra.state.${s.state}` as MessageKey)}</span>
                      </td>
                      <td data-label={t('cra.done')}>{time(s.doneAt)}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          <p className="hint">
            {t('cra.usersInformed')}: {time(c.clock.usersInformedAt)}
          </p>
        </section>

        {canRecordCra(tenant) && c.clock.status === 'open' && (
          <RecordStep
            key={c.steps?.length ?? 0}
            tenant={tenant}
            client={client}
            item={c}
            releases={releases}
            onRecorded={(value) => setLoad({ kind: 'ready', value })}
          />
        )}
      </div>

      {tab === 'material' && <CraMaterialPanel tenant={tenant} caseId={c.id} version={c.steps?.length ?? 0} client={reporting} aiClient={aiClient} />}

      {tab === 'history' && (
        <section className="panel" aria-labelledby="cra-trail">
          <h2 id="cra-trail">{t('cra.trail')}</h2>
          <ol className="catalog">
            {(c.steps ?? []).map((s) => (
              <li key={s.id} className="catalog__item">
                <span className="catalog__head">
                  <time dateTime={s.occurredAt}>{formatDateTime(new Date(s.occurredAt))}</time>
                  <span className="tag">{t(`cra.step.${s.type}` as MessageKey)}</span>
                </span>
                {s.reference && <span className="observation__sub mono">{s.reference}</span>}
                {s.releaseId && (
                  <span className="observation__sub">
                    {t('cra.fixedRelease')}:{' '}
                    <Link href={`/releases/${s.releaseId}`}>{releases.find((r) => r.id === s.releaseId)?.name ?? t('cra.openRelease')}</Link>
                  </span>
                )}
                {s.memberStates.length > 0 && <span className="observation__sub">{s.memberStates.join(', ')}</span>}
                {s.closure && <span className="observation__sub">{t(`cra.closure.${s.closure}` as MessageKey)}</span>}
                {s.note && <span className="observation__sub">{s.note}</span>}
                <span className="observation__sub">{t('cra.recordedAt').replace('{time}', formatDateTime(new Date(s.recordedAt)))}</span>
              </li>
            ))}
          </ol>
          {(c.steps ?? []).length === 0 && <p className="hint">{t('cra.noSteps')}</p>}
        </section>
      )}
    </>
  );
}

interface ReleaseName {
  id: string;
  name: string;
}

/** The product's releases, newest first, named so that two builds with one version label can be told apart. */
function useReleases(tenant: Membership, productId: string | null, client: CraReleasesClient): ReleaseName[] {
  const [releases, setReleases] = useState<ReleaseName[]>([]);
  useEffect(() => {
    if (!productId) return;
    const controller = new AbortController();
    const read = async () => {
      const all: Release[] = [];
      for (let cursor: string | null = null, page = 0; page < 10; page++) {
        const next: Page<Release> = await client.listReleases(tenant.tenantId, productId, cursor, controller.signal);
        all.push(...next.items);
        cursor = next.page.nextCursor;
        if (!cursor) break;
      }
      all.sort((a, b) => b.registeredAt.localeCompare(a.registeredAt));
      setReleases(all.map((r) => ({ id: r.id, name: `${r.versionLabel} (${r.releaseExternalId})` })));
    };
    // Without the list a step can still be recorded; only the release cannot be named.
    read().catch(() => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId, productId]);
  return releases;
}

/** The step a person most likely records next; every other one stays in the list. */
function nextStep(c: CraCase): CraStepType {
  if (!c.clock.earlyWarning.doneAt) return 'early_warning_sent';
  if (!c.clock.notification.doneAt) return 'notification_sent';
  if (c.kind !== 'severe_incident' && !c.clock.correctiveAt) return 'corrective_measure_available';
  if (!c.clock.usersInformedAt) return 'users_informed';
  return c.clock.finalReport.doneAt ? 'closed' : 'final_report_sent';
}

function RecordStep({
  tenant,
  client,
  item,
  releases,
  onRecorded,
}: {
  tenant: Membership;
  client: CraClient;
  item: CraCase;
  releases: ReleaseName[];
  onRecorded: (c: CraCase) => void;
}) {
  const { t } = useI18n();
  const incident = item.kind === 'severe_incident';
  const [type, setType] = useState<CraStepType>(() => nextStep(item));
  const [releaseId, setReleaseId] = useState('');
  const [when, setWhen] = useState(localInput(new Date()));
  const [reference, setReference] = useState('');
  const [states, setStates] = useState('');
  const [closure, setClosure] = useState<CraClosure>('completed');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    client
      .recordCraStep(tenant.tenantId, item.id, {
        type,
        occurredAt: new Date(when).toISOString(),
        reference: reference.trim() || null,
        memberStates: type === 'early_warning_sent' ? states.split(/[\s,;]+/).filter(Boolean) : [],
        releaseId: type === 'corrective_measure_available' && releaseId ? releaseId : null,
        closure: type === 'closed' ? closure : null,
        note: note.trim() || null,
      })
      .then(
        (value) => {
          setBusy(false);
          // The case with its new step mounts a fresh form: the next step, the current time and empty fields.
          onRecorded(value);
        },
        (err: unknown) => {
          setBusy(false);
          setError(err instanceof ApiError ? (err.errors ? Object.values(err.errors).flat().join(' ') : (err.detail ?? t('cra.failed'))) : t('cra.failed'));
        },
      );
  };

  return (
    <section className="panel" aria-labelledby="cra-record">
      <h2 id="cra-record">{t('cra.record')}</h2>
      <p className="hint">{t('cra.recordHint')}</p>
      <form className="form" onSubmit={submit}>
        <label className="field">
          <span>{t('cra.stepType')}</span>
          <select value={type} onChange={(e) => setType(e.target.value as CraStepType)}>
            {stepTypes.map((s) => (
              <option key={s} value={s}>
                {t(`cra.step.${s}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
        <label className="field">
          <span>{t('cra.when')}</span>
          <input type="datetime-local" value={when} required onChange={(e) => setWhen(e.target.value)} />
        </label>
        <label className="field">
          <span>{t('cra.reference')}</span>
          <input value={reference} maxLength={200} placeholder={t('cra.referenceHint')} onChange={(e) => setReference(e.target.value)} />
        </label>
        {type === 'corrective_measure_available' && releases.length > 0 && (
          <label className="field">
            <span>{t('cra.fixedRelease')}</span>
            <select value={releaseId} onChange={(e) => setReleaseId(e.target.value)}>
              <option value="">{t('cra.fixedRelease.none')}</option>
              {releases.map((r) => (
                <option key={r.id} value={r.id}>
                  {r.name}
                </option>
              ))}
            </select>
          </label>
        )}
        {type === 'early_warning_sent' && (
          <label className="field">
            <span>{t('cra.memberStates')}</span>
            <input value={states} placeholder="PL, DE" onChange={(e) => setStates(e.target.value)} />
          </label>
        )}
        {type === 'closed' && (
          <label className="field">
            <span>{t('cra.closure')}</span>
            <select value={closure} onChange={(e) => setClosure(e.target.value as CraClosure)}>
              <option value="completed">{t('cra.closure.completed')}</option>
              {incident ? (
                <option value="not_severe">{t('cra.closure.not_severe')}</option>
              ) : (
                <option value="not_actively_exploited">{t('cra.closure.not_actively_exploited')}</option>
              )}
            </select>
          </label>
        )}
        <label className="field">
          <span>{t('cra.note')}</span>
          <input value={note} maxLength={2000} onChange={(e) => setNote(e.target.value)} />
        </label>
        {error && (
          <p className="notice" role="alert">
            {error}
          </p>
        )}
        <button type="submit" className="button-primary" disabled={busy || !when}>
          {t('cra.recordButton')}
        </button>
      </form>
    </section>
  );
}
