// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as reportsApi from '../api/fleetReports';
import { cadences, type Cadence, type FleetReport, type FleetReportSchedule, type ScheduleInput } from '../api/fleetReports';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import type { Customer } from '../api/installedBase';
import * as productsApi from '../api/products';
import type { Product } from '../api/products';
import { reportFormats, type ReportFormat } from '../api/reports';
import { questionHref } from '../api/questions';
import { summaryHref } from '../api/reporting';
import { PrintLanguage } from '../components/PrintLanguage';
import type { Locale } from '../i18n/core';
import { TechnicalDetails } from '../components/TechnicalDetails';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { isLimited } from '../session/SessionProvider';
import { canCreateReports } from './CampaignReports';

export type FleetReportsClient = Pick<
  typeof reportsApi,
  'listSchedules' | 'createSchedule' | 'updateSchedule' | 'listFleetReports' | 'createFleetReport' | 'downloadFleetReport'
> &
  Pick<typeof productsApi, 'listProducts'> &
  Pick<typeof baseApi, 'listCustomers'>;

const defaultClient: FleetReportsClient = { ...reportsApi, listProducts: productsApi.listProducts, listCustomers: baseApi.listCustomers };

const days = [1, 2, 3, 4, 5, 6, 7];

const browserZone = () => {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
  } catch {
    return 'UTC';
  }
};

type Draft = {
  name: string;
  productId: string;
  customerId: string;
  cadence: Cadence;
  timeOfDay: string;
  dayOfWeek: string;
  dayOfMonth: string;
  timeZone: string;
};

const emptyDraft = (): Draft => ({
  name: '',
  productId: '',
  customerId: '',
  cadence: 'weekly',
  timeOfDay: '07:00',
  dayOfWeek: '1',
  dayOfMonth: '1',
  timeZone: browserZone(),
});

const draftOf = (s: FleetReportSchedule): Draft => ({
  name: s.name,
  productId: s.product?.id ?? '',
  customerId: s.customer?.id ?? '',
  cadence: s.cadence,
  timeOfDay: s.timeOfDay,
  dayOfWeek: String(s.dayOfWeek ?? 1),
  dayOfMonth: String(s.dayOfMonth ?? 1),
  timeZone: s.timeZone,
});

const inputOf = (d: Draft, active: boolean): ScheduleInput => ({
  name: d.name.trim(),
  productId: d.productId || null,
  customerId: d.customerId || null,
  cadence: d.cadence,
  timeOfDay: d.timeOfDay,
  dayOfWeek: d.cadence === 'weekly' ? Number(d.dayOfWeek) : null,
  dayOfMonth: d.cadence === 'monthly' ? Number(d.dayOfMonth) : null,
  timeZone: d.timeZone.trim(),
  active,
});

/**
 * Periodic fleet reports (FR-029, PSCP-049, docs/45): schedules that the local worker runs, a report made now, and the
 * history of snapshots. Each snapshot keeps its time, denominator and unknown states; downloads are made from its stored bytes.
 */
/** What the report found, without the lines that are zero: a row of zeros hides the one number that matters. */
const findings = (r: FleetReport) =>
  (
    [
      ['overview.fleetOverdue', r.updateOverdue],
      ['support.update.update_due', r.updateDue],
      ['overview.fleetEol', r.supportEol],
      ['overview.fleetNotFresh', r.notFresh],
      ['overview.fleetUnknown', r.updateUnknown],
      ['overview.fleetDivergent', r.divergent],
    ] satisfies [MessageKey, number][]
  ).filter(([, n]) => n > 0) as [MessageKey, number][];

export function FleetReports({ tenant, client = defaultClient }: { tenant: Membership; client?: FleetReportsClient }) {
  const { t, locale, formatDateTime } = useI18n();
  const [printed, setPrinted] = useState<Locale | null>(null);
  const language = printed ?? locale;
  const [schedules, setSchedules] = useState<FleetReportSchedule[] | null>(null);
  const [reports, setReports] = useState<FleetReport[] | null>(null);
  const [products, setProducts] = useState<Product[]>([]);
  const [customers, setCustomers] = useState<Customer[]>([]);
  const [scope, setScope] = useState({ productId: '', customerId: '' });
  const [editing, setEditing] = useState<FleetReportSchedule | 'new' | null>(null);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<MessageKey | null>(null);
  const may = canCreateReports(tenant);
  // A stored report covers one of the person's products, never "all": that would read as the whole organisation (PSCP-149).
  const limited = isLimited(tenant);

  useEffect(() => {
    const controller = new AbortController();
    const s = controller.signal;
    client.listSchedules(tenant.tenantId, s).then(
      (r) => setSchedules(r.items),
      () => !s.aborted && setSchedules([]),
    );
    client.listFleetReports(tenant.tenantId, s).then(
      (r) => setReports(r.items),
      () => !s.aborted && setReports([]),
    );
    client.listProducts(tenant.tenantId, false, null, s).then(
      (p) => setProducts(p.items),
      () => undefined,
    );
    client.listCustomers(tenant.tenantId, false, null, s).then(
      (p) => setCustomers(p.items),
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId]);

  const create = () => {
    setBusy(true);
    setNotice(null);
    client
      .createFleetReport(tenant.tenantId, { productId: scope.productId || undefined, customerId: scope.customerId || undefined })
      .then(
        (r) => setReports((list) => [r, ...(list ?? [])]),
        () => setNotice('freports.failed'),
      )
      .finally(() => setBusy(false));
  };

  const download = (r: FleetReport, f: ReportFormat) => {
    setNotice(null);
    client.downloadFleetReport(tenant.tenantId, r, f, language).catch(() => setNotice('reports.downloadFailed'));
  };

  const saved = (s: FleetReportSchedule) => {
    setSchedules((list) => {
      const rest = (list ?? []).filter((x) => x.id !== s.id);
      return [...rest, s].sort((a, b) => a.name.localeCompare(b.name));
    });
    setEditing(null);
  };

  const toggle = (s: FleetReportSchedule) => {
    setNotice(null);
    client
      .updateSchedule(tenant.tenantId, s, inputOf(draftOf(s), !s.active))
      .then(saved, (err: unknown) => setNotice(err instanceof ApiError && err.status === 412 ? 'freports.conflict' : 'products.actionFailed'));
  };

  const cadenceText = (s: FleetReportSchedule) =>
    t(`freports.every.${s.cadence}` as MessageKey)
      .replace('{day}', s.cadence === 'weekly' ? t(`freports.day.${s.dayOfWeek ?? 1}` as MessageKey) : String(s.dayOfMonth ?? ''))
      .replace('{time}', s.timeOfDay)
      .replace('{zone}', s.timeZone);
  const scopeText = (p: { name: string } | null, c: { name: string } | null) => `${p?.name ?? t('dash.allProducts')} · ${c?.name ?? t('dash.allCustomers')}`;

  return (
    <>
      <header className="page-header">
        <h1>{t('freports.title')}</h1>
        <p className="lead">{t('freports.lead')}</p>
      </header>

      {notice && (
        <p className="notice" role="alert">
          {t(notice)}
        </p>
      )}

      {may && (
        <section className="panel" aria-labelledby="freports-now">
          <h2 id="freports-now">{t('freports.now')}</h2>
          <div className="form-row form-row--even">
            <ScopeSelect
              label={t('base.product')}
              all={t(limited ? 'base.chooseProduct' : 'dash.allProducts')}
              items={products}
              value={scope.productId}
              onChange={(v) => setScope((s) => ({ ...s, productId: v }))}
            />
            <ScopeSelect
              label={t('base.customer')}
              all={t('dash.allCustomers')}
              items={customers}
              value={scope.customerId}
              onChange={(v) => setScope((s) => ({ ...s, customerId: v }))}
            />
          </div>
          <div className="report-actions">
            <button type="button" className="button-primary" onClick={create} disabled={busy || (limited && scope.productId === '')}>
              {t(busy ? 'reports.creating' : 'reports.create')}
            </button>
          </div>
        </section>
      )}

      <section className="panel" aria-labelledby="freports-schedules" aria-busy={schedules === null}>
        <div className="panel-head">
          <h2 id="freports-schedules">{t('freports.schedules')}</h2>
          {may && editing === null && (
            <button type="button" className="button-secondary" onClick={() => setEditing('new')}>
              {t('freports.newSchedule')}
            </button>
          )}
        </div>
        <p className="hint">{t('freports.schedulesLead')}</p>
        {editing !== null && (
          <ScheduleForm
            key={editing === 'new' ? 'new' : editing.id}
            schedule={editing === 'new' ? null : editing}
            limited={limited}
            products={products}
            customers={customers}
            onSave={(input) => (editing === 'new' ? client.createSchedule(tenant.tenantId, input) : client.updateSchedule(tenant.tenantId, editing, input))}
            onSaved={saved}
            onCancel={() => setEditing(null)}
          />
        )}
        {schedules && schedules.length === 0 && editing === null && <p className="hint">{t('freports.noSchedules')}</p>}
        {schedules && schedules.length > 0 && (
          <ul className="catalog">
            {schedules.map((s) => (
              <li key={s.id} className="catalog__item">
                <span className="catalog__head">
                  <strong>{s.name}</strong>
                  <span className={s.active ? 'tag tag--flush tag--info' : 'tag tag--flush'}>{t(s.active ? 'freports.active' : 'freports.off')}</span>
                </span>
                <span className="observation__sub">
                  {cadenceText(s)} · {scopeText(s.product, s.customer)}
                </span>
                <span className="observation__sub hint">
                  {s.nextRunAt ? t('freports.next').replace('{time}', formatDateTime(new Date(s.nextRunAt))) : t('freports.noNext')}
                  {' · '}
                  {s.lastReportAt ? t('freports.last').replace('{time}', formatDateTime(new Date(s.lastReportAt))) : t('freports.noLast')}
                </span>
                {may && (
                  <span className="report-formats">
                    <button type="button" className="button-quiet" onClick={() => setEditing(s)}>
                      {t('freports.edit')}
                    </button>
                    <button type="button" className="button-quiet" onClick={() => toggle(s)}>
                      {t(s.active ? 'freports.turnOff' : 'freports.turnOn')}
                    </button>
                  </span>
                )}
              </li>
            ))}
          </ul>
        )}
      </section>

      <section className="panel" aria-labelledby="freports-history" aria-busy={reports === null}>
        <h2 id="freports-history">{t('freports.history')}</h2>
        <p className="hint">{t('freports.historyLead')}</p>
        {!may && <p className="hint">{t('reports.viewerHint')}</p>}
        {reports && reports.length === 0 && <p className="hint">{t('reports.none')}</p>}
        {reports && reports.length > 0 && <PrintLanguage value={language} onChange={setPrinted} />}
        {reports && reports.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('freports.made')}</th>
                  <th scope="col">{t('freports.installations')}</th>
                  <th scope="col">{t('freports.toCheck')}</th>
                  <th scope="col">{t('reports.download')}</th>
                </tr>
              </thead>
              <tbody>
                {reports.map((r) => (
                  <tr key={r.id}>
                    <td>
                      <time dateTime={r.createdAt}>{formatDateTime(new Date(r.createdAt))}</time>
                      <span className="hint observation__sub">
                        {r.trigger === 'schedule' ? (r.scheduleName ?? t('freports.schedule')) : t('freports.manual')} · {scopeText(r.product, r.customer)}
                      </span>
                      {r.scheduledFor && new Date(r.createdAt).getTime() - new Date(r.scheduledFor).getTime() > 15 * 60_000 && (
                        <span className="hint observation__sub">{t('freports.late').replace('{time}', formatDateTime(new Date(r.scheduledFor)))}</span>
                      )}
                    </td>
                    <td data-label={t('freports.installations')}>
                      {r.installations}
                      <span className="hint observation__sub">
                        {t('fleet.coverageValue').replace('{fresh}', String(r.nodesFresh)).replace('{total}', String(r.nodesInScope))}
                      </span>
                      {r.truncated && <span className="hint observation__sub">{t('freports.truncated')}</span>}
                    </td>
                    <td data-label={t('freports.toCheck')}>
                      <ul className="plain-list">
                        {findings(r).map(([key, n]) => (
                          <li key={key}>
                            {t(key)}: {n}
                          </li>
                        ))}
                      </ul>
                      {findings(r).length === 0 && t('freports.nothingToCheck')}
                    </td>
                    <td data-label={t('reports.download')}>
                      <span className="report-formats" role="group" aria-label={t('reports.download')}>
                        {reportFormats.map((f) => (
                          <button
                            key={f}
                            type="button"
                            className="button-quiet"
                            aria-label={t(`reports.format.${f}` as MessageKey)}
                            onClick={() => download(r, f)}
                          >
                            {f.toUpperCase()}
                          </button>
                        ))}
                        <Link href={summaryHref({ subject: 'fleet_report', reportId: r.id })}>{t('summary.link')}</Link>
                        <Link href={questionHref('report_review', { reportKind: 'fleet_report', reportId: r.id })}>{t('questions.linkReport')}</Link>
                      </span>
                      <TechnicalDetails items={[{ label: 'SHA-256', value: <span className="mono break">{r.sha256}</span> }]} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </>
  );
}

function ScopeSelect({
  label,
  all,
  items,
  value,
  required,
  onChange,
}: {
  label: string;
  all: string;
  items: { id: string; name: string }[];
  value: string;
  required?: boolean;
  onChange: (v: string) => void;
}) {
  return (
    <label className="field">
      <span>{label}</span>
      <select value={value} required={required} onChange={(e) => onChange(e.target.value)}>
        <option value="">{all}</option>
        {items.map((i) => (
          <option key={i.id} value={i.id}>
            {i.name}
          </option>
        ))}
      </select>
    </label>
  );
}

function ScheduleForm({
  schedule,
  limited,
  products,
  customers,
  onSave,
  onSaved,
  onCancel,
}: {
  schedule: FleetReportSchedule | null;
  limited: boolean;
  products: Product[];
  customers: Customer[];
  onSave: (input: ScheduleInput) => Promise<FleetReportSchedule>;
  onSaved: (s: FleetReportSchedule) => void;
  onCancel: () => void;
}) {
  const { t } = useI18n();
  const [d, setD] = useState<Draft>(() => (schedule ? draftOf(schedule) : emptyDraft()));
  const [error, setError] = useState<{ message: string; fields: [string, string[]][] } | null>(null);
  const [busy, setBusy] = useState(false);
  const set = (change: Partial<Draft>) => setD((x) => ({ ...x, ...change }));

  const submit = (e: FormEvent) => {
    e.preventDefault();
    setBusy(true);
    setError(null);
    onSave(inputOf(d, schedule?.active ?? true))
      .then(onSaved, (err: unknown) => {
        if (err instanceof ApiError && err.status === 400) setError({ message: t('freports.invalid'), fields: Object.entries(err.errors ?? {}) });
        else if (err instanceof ApiError && err.status === 412) setError({ message: t('freports.conflict'), fields: [] });
        else setError({ message: t('products.actionFailed'), fields: [] });
      })
      .finally(() => setBusy(false));
  };

  return (
    <form className="form schedule-form" onSubmit={submit} aria-label={t(schedule ? 'freports.edit' : 'freports.newSchedule')}>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('freports.name')}</span>
          <input value={d.name} required maxLength={100} onChange={(e) => set({ name: e.target.value })} />
        </label>
        <label className="field">
          <span>{t('freports.cadence')}</span>
          <select value={d.cadence} onChange={(e) => set({ cadence: e.target.value as Cadence })}>
            {cadences.map((c) => (
              <option key={c} value={c}>
                {t(`freports.cadence.${c}` as MessageKey)}
              </option>
            ))}
          </select>
        </label>
        {d.cadence === 'weekly' && (
          <label className="field">
            <span>{t('freports.dayOfWeek')}</span>
            <select value={d.dayOfWeek} onChange={(e) => set({ dayOfWeek: e.target.value })}>
              {days.map((n) => (
                <option key={n} value={n}>
                  {t(`freports.day.${n}` as MessageKey)}
                </option>
              ))}
            </select>
          </label>
        )}
        {d.cadence === 'monthly' && (
          <label className="field">
            <span>{t('freports.dayOfMonth')}</span>
            <input type="number" min={1} max={28} value={d.dayOfMonth} onChange={(e) => set({ dayOfMonth: e.target.value })} />
          </label>
        )}
        <label className="field">
          <span>{t('freports.time')}</span>
          <input type="time" required value={d.timeOfDay} onChange={(e) => set({ timeOfDay: e.target.value })} />
        </label>
        <label className="field">
          <span>{t('freports.zone')}</span>
          <input value={d.timeZone} required onChange={(e) => set({ timeZone: e.target.value })} />
        </label>
      </div>
      <div className="form-row form-row--even">
        <ScopeSelect label={t('base.product')} all={t(limited ? 'base.chooseProduct' : 'dash.allProducts')} required={limited} items={products} value={d.productId} onChange={(v) => set({ productId: v })} />
        <ScopeSelect label={t('base.customer')} all={t('dash.allCustomers')} items={customers} value={d.customerId} onChange={(v) => set({ customerId: v })} />
      </div>
      {error && (
        <div className="notice" role="alert">
          <p>{error.message}</p>
          {error.fields.length > 0 && (
            <ul>
              {error.fields.map(([field, messages]) => (
                <li key={field}>
                  <span className="mono">{field}</span>: {messages.join(' ')}
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
      <div className="report-actions">
        <button type="submit" className="button-primary" disabled={busy}>
          {t('freports.save')}
        </button>{' '}
        <button type="button" className="button-quiet" onClick={onCancel}>
          {t('freports.cancel')}
        </button>
      </div>
    </form>
  );
}
