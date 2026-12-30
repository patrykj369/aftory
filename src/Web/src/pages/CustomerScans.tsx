// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useState, type CSSProperties, type DragEvent, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as scanApi from '../api/customerScans';
import { answerKinds, type AnswerKind, type CustomerScan, type Named, type ReplyFormat, type ScanListItem, type ScanRow } from '../api/customerScans';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import * as productsApi from '../api/products';
import { AddForm } from '../components/AddForm';
import { FilterNote, FilterToggle, ListTools, SearchField, ShortListSearch } from '../components/ListTools';
import { holds } from '../components/listOrder';
import { PrintLanguage } from '../components/PrintLanguage';
import type { Locale } from '../i18n/core';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link, navigate, useFilters } from '../router';
import { hasAnyRole } from '../session/SessionProvider';

export type ScansClient = Pick<
  typeof scanApi,
  'listScans' | 'listScanChanges' | 'addScan' | 'getScan' | 'deleteScan' | 'setScanNote' | 'replyToScan' | 'downloadReply'
> &
  Pick<typeof baseApi, 'listCustomers'> &
  Pick<typeof productsApi, 'listProducts'>;

const defaultClient: ScansClient = { ...scanApi, listCustomers: baseApi.listCustomers, listProducts: productsApi.listProducts };

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'missing' } | { kind: 'ready'; value: T };

const canWrite = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');
const maxNote = 1000;
const pageRows = 50;

export const answerTag: Record<AnswerKind, string> = {
  update_available: 'tag tag--affected',
  affected: 'tag tag--affected',
  checking: 'tag tag--review',
  fixed: 'tag tag--verified',
  not_affected: 'tag tag--verified',
  not_included: 'tag tag--info',
};

const fileErrors = ['unreadable', 'invalid_workbook', 'no_identifiers', 'too_many_rows'];

/** Customers and products come in pages; a select needs them all. */
async function all<T>(page: (cursor: string | null) => Promise<{ items: T[]; page: { nextCursor: string | null } }>): Promise<T[]> {
  const items: T[] = [];
  let cursor: string | null = null;
  for (let i = 0; i < 20; i++) {
    const next: { items: T[]; page: { nextCursor: string | null } } = await page(cursor);
    items.push(...next.items);
    cursor = next.page.nextCursor;
    if (!cursor) break;
  }
  return items;
}

/**
 * Lists of vulnerabilities that customers found with their own scanners (PSCP-169, docs/112): hand one over, and every row
 * comes back with an answer from what the organisation already knows.
 */
export function CustomerScans({ tenant, client = defaultClient }: { tenant: Membership; client?: ScansClient }) {
  const { t, formatDateTime } = useI18n();
  const [{ q = '', customerId = '' }, setFilters] = useFilters(['q', 'customerId']);
  const [load, setLoad] = useState<{ of: string; state: Load<ScanListItem[]> }>({ of: customerId, state: { kind: 'loading' } });
  const [changes, setChanges] = useState<Map<string, number>>(new Map());

  useEffect(() => {
    const controller = new AbortController();
    client.listScans(tenant.tenantId, customerId || null, controller.signal).then(
      (p) => {
        setLoad({ of: customerId, state: { kind: 'ready', value: p.items } });
        // Comparing with the replies takes longer than the list, so it follows.
        if (p.items.some((i) => i.replies > 0))
          client.listScanChanges(tenant.tenantId, controller.signal).then(
            (c) => setChanges(new Map(c.items.map((x) => [x.scanId, x.changed]))),
            () => undefined,
          );
      },
      () => !controller.signal.aborted && setLoad({ of: customerId, state: { kind: 'failed' } }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, customerId]);

  const state: Load<ScanListItem[]> = load.of === customerId ? load.state : { kind: 'loading' };
  const items = state.kind === 'ready' ? state.value : [];
  const found = items.filter((i) => holds(q, i.title, i.customer.name, i.productName ?? ''));
  return (
    <>
      <header className="page-header">
        <h1>{t('nav.customerScans')}</h1>
        <p className="lead">{t('scans.lead')}</p>
        {canWrite(tenant) && state.kind === 'ready' && (
          <div id="scan-form" className="page-add">
            <AddForm key={`${customerId}:${items.length === 0}`} label={t('scans.add')} defaultOpen={items.length === 0 || customerId !== ''}>
              <NewScan tenant={tenant} client={client} customerId={customerId} />
            </AddForm>
          </div>
        )}
      </header>

      <section className="panel" aria-labelledby="scans-title" aria-busy={state.kind === 'loading'}>
        <h2 id="scans-title">
          {t('scans.list')}
          {items.length > 0 && <span className="count">{items.length}</span>}
        </h2>
        {state.kind === 'loading' && <p className="hint">{t('products.loading')}</p>}
        {state.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {state.kind === 'ready' && items.length === 0 && <p className="hint">{t(customerId ? 'scans.noneOfCustomer' : 'scans.none')}</p>}
        <ShortListSearch label={t('scans.search')} value={q} rows={items.length} onChange={(v) => setFilters({ q: v })} />
        <FilterNote
          shown={found.length}
          all={items.length}
          active={(q !== '' || customerId !== '') && state.kind === 'ready'}
          onClear={() => setFilters({ q: '', customerId: '' })}
        />
        {found.length > 0 && (
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('scans.col.list')}</th>
                  <th scope="col">{t('scans.col.customer')}</th>
                  <th scope="col">{t('scans.col.rows')}</th>
                  <th scope="col">{t('scans.col.received')}</th>
                  <th scope="col">{t('scans.col.reply')}</th>
                </tr>
              </thead>
              <tbody>
                {found.map((s) => {
                  const changed = changes.get(s.id) ?? 0;
                  return (
                    <tr key={s.id}>
                      <td data-label={t('scans.col.list')}>
                        <Link href={`/customer-scans/${s.id}`}>{s.title}</Link>
                        {s.productName && <span className="hint block">{s.productName}</span>}
                      </td>
                      <td data-label={t('scans.col.customer')}>{s.customer.name}</td>
                      <td data-label={t('scans.col.rows')}>{s.rows}</td>
                      <td data-label={t('scans.col.received')}>
                        <time dateTime={s.createdAt}>{formatDateTime(new Date(s.createdAt))}</time>
                      </td>
                      <td data-label={t('scans.col.reply')}>
                        {s.repliedAt === null ? (
                          <span className="tag tag--flush tag--review">{t('scans.noReply')}</span>
                        ) : changed > 0 ? (
                          <span className="tag tag--flush tag--affected">{t('scans.changed').replace('{n}', String(changed))}</span>
                        ) : (
                          <span className="tag tag--flush tag--verified">{t('scans.replied')}</span>
                        )}
                        {s.repliedAt !== null && (
                          <time className="hint block" dateTime={s.repliedAt}>
                            {formatDateTime(new Date(s.repliedAt))}
                          </time>
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </>
  );
}

function NewScan({ tenant, client, customerId }: { tenant: Membership; client: ScansClient; customerId: string }) {
  const { t, formatDateTime } = useI18n();
  const [customers, setCustomers] = useState<Named[] | null>(null);
  const [products, setProducts] = useState<Named[]>([]);
  const [customer, setCustomer] = useState(customerId);
  const [product, setProduct] = useState('');
  const [mode, setMode] = useState<'file' | 'text'>('file');
  const [file, setFile] = useState<File | null>(null);
  const [text, setText] = useState('');
  const [over, setOver] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    const { signal } = controller;
    all((c) => client.listCustomers(tenant.tenantId, false, c, signal)).then(setCustomers, () => !signal.aborted && setError(t('product.failed')));
    all((c) => client.listProducts(tenant.tenantId, false, c, signal)).then(setProducts, () => undefined);
    return () => controller.abort();
  }, [client, tenant.tenantId, t]);

  const drop = (e: DragEvent) => {
    e.preventDefault();
    setOver(false);
    const dropped = e.dataTransfer.files[0];
    if (dropped) {
      setFile(dropped);
      setError(null);
    }
  };

  const submit = async (e: FormEvent) => {
    e.preventDefault();
    const body = mode === 'file' ? file : text;
    if (!body || !customer) return;
    setBusy(true);
    setError(null);
    try {
      const title = mode === 'file' && file ? file.name : t('scans.pastedTitle').replace('{date}', formatDateTime(new Date()));
      const { id } = await client.addScan(tenant.tenantId, { customerId: customer, productId: product || undefined, title }, body);
      navigate(`/customer-scans/${id}`);
    } catch (err) {
      const code = err instanceof ApiError ? err.errors?.file?.[0] : undefined;
      setError(
        t(
          code && fileErrors.includes(code)
            ? (`scans.error.${code}` as MessageKey)
            : err instanceof ApiError && err.status === 413
              ? 'scans.error.too_large'
              : 'products.actionFailed',
        ),
      );
      setBusy(false);
    }
  };

  if (customers !== null && customers.length === 0)
    return (
      <p className="hint">
        {t('scans.noCustomers')} <Link href="/installations/new">{t('base.addInstallation')}</Link>
      </p>
    );
  return (
    <form className="form scan-form" onSubmit={(e) => void submit(e)}>
      <div className="scan-form__who">
        <label className="field">
          <span>{t('scans.customer')}</span>
          <select value={customer} onChange={(e) => setCustomer(e.target.value)} required>
            <option value="">{t('scans.chooseCustomer')}</option>
            {(customers ?? []).map((c) => (
              <option key={c.id} value={c.id}>
                {c.name}
              </option>
            ))}
          </select>
        </label>
        {products.length > 1 && (
          <label className="field">
            <span>{t('scans.product')}</span>
            <select value={product} onChange={(e) => setProduct(e.target.value)}>
              <option value="">{t('scans.allProducts')}</option>
              {products.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
          </label>
        )}
      </div>
      <div className="segmented" role="group" aria-label={t('scans.how')}>
        {(['file', 'text'] as const).map((m) => (
          <button key={m} type="button" className="segmented__option" aria-pressed={mode === m} onClick={() => setMode(m)}>
            {t(`scans.mode.${m}`)}
          </button>
        ))}
      </div>
      {mode === 'file' ? (
        <label
          className={`scan-drop${over ? ' is-over' : ''}${file ? ' is-set' : ''}`}
          onDragOver={(e) => {
            e.preventDefault();
            setOver(true);
          }}
          onDragLeave={() => setOver(false)}
          onDrop={drop}
        >
          <strong>{file ? file.name : t('scans.drop')}</strong>
          <span className="hint">{t(file ? 'scans.dropOther' : 'scans.formats')}</span>
          <input
            type="file"
            className="visually-hidden"
            aria-label={t('scans.mode.file')}
            onChange={(e) => {
              setFile(e.target.files?.[0] ?? null);
              setError(null);
            }}
          />
        </label>
      ) : (
        <label className="field">
          <span>{t('scans.pasted')}</span>
          <textarea rows={7} value={text} onChange={(e) => setText(e.target.value)} placeholder={t('scans.pastedHint')} />
        </label>
      )}
      {error && (
        <p className="notice" role="alert">
          {error}
        </p>
      )}
      <div>
        <button type="submit" className="button-primary" disabled={busy || !customer || (mode === 'file' ? !file : text.trim() === '')}>
          {t(busy ? 'scans.reading' : 'scans.submit')}
        </button>
      </div>
      <p className="hint">{t('scans.kept')}</p>
    </form>
  );
}

/** One list with an answer to every row, the reply to download, and what changed since the last one. */
export function CustomerScanDetail({ tenant, scanId, client = defaultClient }: { tenant: Membership; scanId: string; client?: ScansClient }) {
  const { t, formatDateTime } = useI18n();
  const [load, setLoad] = useState<Load<CustomerScan>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    client.getScan(tenant.tenantId, scanId, controller.signal).then(
      (value) => setLoad({ kind: 'ready', value }),
      (e: unknown) => !controller.signal.aborted && setLoad({ kind: e instanceof ApiError && e.status === 404 ? 'missing' : 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, scanId, version]);

  if (load.kind === 'loading')
    return (
      <p className="hint" role="status">
        {t('scans.answering')}
      </p>
    );
  if (load.kind !== 'ready')
    return (
      <section className="panel">
        <p className={load.kind === 'failed' ? 'notice' : undefined} role={load.kind === 'failed' ? 'alert' : undefined}>
          {t(load.kind === 'missing' ? 'scans.missing' : 'product.failed')}
        </p>
        <Link href="/customer-scans">{t('scans.back')}</Link>
      </section>
    );

  const scan = load.value;
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/customer-scans">{t('nav.customerScans')}</Link>
        </nav>
        <h1>{scan.title}</h1>
        <p className="lead">
          <Link href={`/customers/${scan.customer.id}`}>{scan.customer.name}</Link>
          {scan.product && ` · ${scan.product.name}`}
          {scan.scanner && ` · ${scan.scanner}`}
          {' · '}
          <time dateTime={scan.createdAt}>{formatDateTime(new Date(scan.createdAt))}</time>
        </p>
      </header>
      <Answers tenant={tenant} client={client} scan={scan} onChanged={reload} />
    </>
  );
}

function Answers({ tenant, client, scan, onChanged }: { tenant: Membership; client: ScansClient; scan: CustomerScan; onChanged: () => void }) {
  const { t, locale } = useI18n();
  const [filters, setFilters] = useFilters(['q', 'kind', 'changed']);
  const [language, setLanguage] = useState<Locale>(locale);
  const [shown, setShown] = useState(pageRows);
  const { q = '', kind = '', changed = '' } = filters;
  const counts = new Map(answerKinds.map((k) => [k, scan.rows.filter((r) => r.kind === k).length]));
  const changedRows = scan.rows.filter((r) => r.before !== null).length;
  const rows = scan.rows
    .filter(
      (r) =>
        (kind === '' || r.kind === kind) &&
        (changed === '' || r.before !== null) &&
        holds(q, ...r.ids, r.component ?? '', r.version ?? '', r.vulnerabilityId ?? ''),
    )
    .sort((a, b) => answerKinds.indexOf(a.kind) - answerKinds.indexOf(b.kind) || a.number - b.number);
  const open = counts.get('checking') ?? 0;
  const ready = scan.rows.length - open;
  const editable = canWrite(tenant);

  return (
    <>
      <section className="panel scan" aria-labelledby="scan-answers-title">
        <div className="scan__head">
          <h2 id="scan-answers-title" className="scan__sum">
            <strong>{ready}</strong> {t('scans.ready').replace('{all}', String(scan.rows.length))}
          </h2>
          <Reply tenant={tenant} client={client} scan={scan} open={open} language={language} onLanguage={setLanguage} onReplied={onChanged} />
        </div>
        <div className="scan__bar" aria-hidden="true">
          {answerKinds.map((k, i) => {
            const n = counts.get(k) ?? 0;
            return n > 0 ? <span key={k} className={`is-${k}`} style={{ '--n': n, '--i': i } as CSSProperties} /> : null;
          })}
        </div>
        <ul className="scan__kinds" aria-label={t('scans.byAnswer')}>
          {answerKinds
            .filter((k) => (counts.get(k) ?? 0) > 0)
            .map((k) => (
              <li key={k}>
                <button type="button" className={`is-${k}`} aria-pressed={kind === k} onClick={() => setFilters({ kind: kind === k ? '' : k })}>
                  <strong>{counts.get(k)}</strong> {t(`scans.kind.${k}`)}
                </button>
              </li>
            ))}
        </ul>
        {scan.updates.map((u) => (
          <p key={u.release.id} className="scan__update">
            {t('scans.update').split('{release}')[0]}
            <Link href={`/releases/${u.release.id}`}>{u.release.name}</Link>
            {(t('scans.update').split('{release}')[1] ?? '').replace('{closes}', String(u.closes)).replace('{affected}', String(u.affected))}
          </p>
        ))}
        {changedRows > 0 && (
          <p className="notice" role="status">
            {t('scans.changedSince').replace('{n}', String(changedRows))}{' '}
            <button type="button" className="text-button" onClick={() => setFilters({ changed: '1', kind: '', q: '' })}>
              {t('scans.showChanged')}
            </button>
          </p>
        )}
        {scan.installations === 0 && (
          <p className="notice" role="status">
            {t('scans.noInstallation')} {editable && <Link href={`/installations/new?customerId=${scan.customer.id}`}>{t('base.addInstallation')}</Link>}
          </p>
        )}
      </section>

      <section className="panel" aria-labelledby="scan-rows-title">
        <div>
          <h2 id="scan-rows-title">{t('scans.rows')}</h2>
          <p className="hint">
            {t('scans.rowsLead')}
            {scan.skippedRows > 0 && ` ${t('scans.skipped').replace('{n}', String(scan.skippedRows))}`}
          </p>
        </div>
        {(scan.rows.length > 5 || q !== '') && (
          <ListTools>
            <SearchField label={t('scans.searchRows')} value={q} onChange={(v) => setFilters({ q: v })} />
            {changedRows > 0 && (
              <FilterToggle
                label={t('scans.onlyChanged')}
                count={changedRows}
                pressed={changed !== ''}
                onChange={(on) => setFilters({ changed: on ? '1' : '' })}
              />
            )}
          </ListTools>
        )}
        <FilterNote
          shown={rows.length}
          all={scan.rows.length}
          active={q !== '' || kind !== '' || changed !== ''}
          onClear={() => setFilters({ q: '', kind: '', changed: '' })}
        />
        <div className="table-wrap">
          <table className="table table--stack scan-table">
            <thead>
              <tr>
                <th scope="col">{t('scans.row.vulnerability')}</th>
                <th scope="col">{t('scans.row.library')}</th>
                <th scope="col">{t('scans.row.answer')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.slice(0, shown).map((r) => (
                <Row key={r.number} tenant={tenant} client={client} scan={scan} row={r} language={language} editable={editable} onChanged={onChanged} />
              ))}
            </tbody>
          </table>
        </div>
        {rows.length > shown && (
          <div>
            <button type="button" className="button-secondary" onClick={() => setShown(shown + 200)}>
              {t('scans.more').replace('{n}', String(rows.length - shown))}
            </button>
          </div>
        )}
      </section>

      <Replies tenant={tenant} client={client} scan={scan} language={language} editable={editable} />
    </>
  );
}

/** Makes the reply of what the screen shows and saves it as a file. Aftory sends it to nobody. */
function Reply({
  tenant,
  client,
  scan,
  open,
  language,
  onLanguage,
  onReplied,
}: {
  tenant: Membership;
  client: ScansClient;
  scan: CustomerScan;
  open: number;
  language: Locale;
  onLanguage: (language: Locale) => void;
  onReplied: () => void;
}) {
  const { t } = useI18n();
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const get = async (format: ReplyFormat) => {
    setBusy(true);
    setFailed(false);
    try {
      const reply = await client.replyToScan(tenant.tenantId, scan.id);
      await client.downloadReply(tenant.tenantId, reply.id, format, language);
      onReplied();
    } catch {
      setFailed(true);
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="scan__reply" id="scan-reply">
      <PrintLanguage value={language} onChange={onLanguage} label={t('scans.language')} />
      {canWrite(tenant) && (
        <div className="scan__buttons">
          <button type="button" className="button-primary" disabled={busy} onClick={() => void get('xlsx')}>
            {t('scans.downloadXlsx')}
          </button>
          <button type="button" className="button-secondary" disabled={busy} onClick={() => void get('html')}>
            {t('scans.downloadHtml')}
          </button>
        </div>
      )}
      {canWrite(tenant) && open > 0 && <p className="hint">{t('scans.openInReply').replace('{n}', String(open))}</p>}
      {failed && (
        <p className="notice" role="alert">
          {t('products.actionFailed')}
        </p>
      )}
    </div>
  );
}

/** Where a person gets what is missing for an answer. */
function nextStep(row: ScanRow, scan: CustomerScan): { href: string; label: MessageKey } | null {
  switch (row.reason) {
    case 'version_unknown':
    case 'measurement_unclear':
      return row.installations[0] ? { href: `/installations/${row.installations[0].id}`, label: 'scans.next.installation' } : null;
    case 'not_assessed':
    case 'review_required':
    case 'assessment_unknown':
    case 'other_library_version':
      return row.releases[0]
        ? { href: `/releases/${row.releases[0].id}?assess=${encodeURIComponent(row.vulnerabilityId ?? row.ids[0] ?? '')}`, label: 'scans.next.assess' }
        : null;
    case 'no_installation':
      return { href: `/installations/new?customerId=${scan.customer.id}`, label: 'base.addInstallation' };
    default:
      return null;
  }
}

function Row({
  tenant,
  client,
  scan,
  row,
  language,
  editable,
  onChanged,
}: {
  tenant: Membership;
  client: ScansClient;
  scan: CustomerScan;
  row: ScanRow;
  language: Locale;
  editable: boolean;
  onChanged: () => void;
}) {
  const { t } = useI18n();
  const [writing, setWriting] = useState(false);
  const next = editable ? nextStep(row, scan) : null;
  const id = row.vulnerabilityId ?? row.ids[0] ?? '';
  return (
    <tr>
      <td data-label={t('scans.row.vulnerability')}>
        {row.vulnerabilityId ? (
          <Link href={`/vulnerabilities?vulnerabilityId=${encodeURIComponent(id)}`} className="mono">
            {row.ids[0]}
          </Link>
        ) : (
          <span className="mono">{row.ids[0]}</span>
        )}
        {row.ids.slice(1).map((other) => (
          <span key={other} className="hint mono block">
            {other}
          </span>
        ))}
        {row.severity !== 'unknown' && <span className={`sev sev--${row.severity} scan__sev`}>{t(`severity.${row.severity}` as MessageKey)}</span>}
      </td>
      <td data-label={t('scans.row.library')} className={row.component ? undefined : 'cell-none'}>
        {row.component ?? '—'}
        {row.version && <span className="hint mono block">{row.version}</span>}
        {row.count > 1 && <span className="hint block">{t('scans.times').replace('{n}', String(row.count))}</span>}
      </td>
      <td data-label={t('scans.row.answer')}>
        <div className="scan__answer">
          <span className="scan__state">
            <span className={`${answerTag[row.kind]} tag--flush`}>{t(`scans.kind.${row.kind}`)}</span>
            {row.before !== null && (
              <span className="hint">
                {row.before === row.kind ? t('scans.beforeSame') : t('scans.before').replace('{kind}', t(`scans.kind.${row.before}`).toLowerCase())}
              </span>
            )}
          </span>
          <p lang={language}>{row.text[language]}</p>
          {row.note && !writing && (
            <p className="scan__note">
              <span className="hint">{t('scans.note')}</span> {row.note}
            </p>
          )}
          {(row.reason || row.assessmentReason) && (
            <p className="scan__inside">
              <span className="scan__inside-mark">{t('scans.onlyYou')}</span>{' '}
              {row.reason ? t(`scans.reason.${row.reason}`).replace('{id}', row.knownAs ?? '') : row.assessmentReason}
              {next && (
                <>
                  {' '}
                  <Link href={next.href}>{t(next.label)}</Link>
                </>
              )}
            </p>
          )}
          {editable && !writing && (
            <button type="button" className="text-button" onClick={() => setWriting(true)}>
              {t(row.note ? 'scans.changeNote' : 'scans.addNote')} <span className="visually-hidden">{id}</span>
            </button>
          )}
          {writing && <Note tenant={tenant} client={client} scan={scan} row={row} onClose={() => setWriting(false)} onSaved={onChanged} />}
        </div>
      </td>
    </tr>
  );
}

function Note({
  tenant,
  client,
  scan,
  row,
  onClose,
  onSaved,
}: {
  tenant: Membership;
  client: ScansClient;
  scan: CustomerScan;
  row: ScanRow;
  onClose: () => void;
  onSaved: () => void;
}) {
  const { t } = useI18n();
  const [text, setText] = useState(row.note ?? '');
  const [failed, setFailed] = useState(false);
  const save = async (e: FormEvent) => {
    e.preventDefault();
    setFailed(false);
    try {
      await client.setScanNote(tenant.tenantId, scan.id, row.number, text.trim());
      onSaved();
      onClose();
    } catch {
      setFailed(true);
    }
  };
  return (
    <form className="form" onSubmit={(e) => void save(e)}>
      <label className="field">
        <span>{t('scans.noteLabel')}</span>
        <textarea rows={3} value={text} maxLength={maxNote} onChange={(e) => setText(e.target.value)} />
      </label>
      {row.assessmentReason && (
        <button
          type="button"
          className="text-button"
          onClick={() => setText(`${text.trim()}${text.trim() ? '\n' : ''}${row.assessmentReason}`.slice(0, maxNote))}
        >
          {t('scans.copyReason')}
        </button>
      )}
      {failed && (
        <p className="notice" role="alert">
          {t('products.actionFailed')}
        </p>
      )}
      <div className="scan__buttons">
        <button type="submit" className="button-secondary">
          {t('base.save')}
        </button>
        <button type="button" className="button-quiet" onClick={onClose}>
          {t('scans.cancel')}
        </button>
      </div>
    </form>
  );
}

function Replies({
  tenant,
  client,
  scan,
  language,
  editable,
}: {
  tenant: Membership;
  client: ScansClient;
  scan: CustomerScan;
  language: Locale;
  editable: boolean;
}) {
  const { t, formatDateTime } = useI18n();
  const [failed, setFailed] = useState(false);
  const [removing, setRemoving] = useState(false);
  const get = (id: string, format: ReplyFormat) => {
    setFailed(false);
    client.downloadReply(tenant.tenantId, id, format, language).catch(() => setFailed(true));
  };
  const remove = async () => {
    setFailed(false);
    try {
      await client.deleteScan(tenant.tenantId, scan.id);
      navigate('/customer-scans');
    } catch {
      setFailed(true);
    }
  };
  return (
    <section className="panel" aria-labelledby="scan-replies-title">
      <h2 id="scan-replies-title">{t('scans.replies')}</h2>
      {scan.replies.length === 0 ? (
        <p className="hint">{t('scans.noReplies')}</p>
      ) : (
        <ul className="scan__replies">
          {scan.replies.map((r) => (
            <li key={r.id}>
              <span>
                <strong>{t('scans.replyNo').replace('{n}', String(r.number))}</strong>{' '}
                <span className="hint">
                  <time dateTime={r.createdAt}>{formatDateTime(new Date(r.createdAt))}</time>
                  {r.createdByName && ` · ${r.createdByName}`}
                </span>
              </span>
              <span className="scan__buttons">
                {(['xlsx', 'html'] as const).map((f) => (
                  <button key={f} type="button" className="button-quiet" onClick={() => get(r.id, f)}>
                    {t(f === 'xlsx' ? 'scans.excel' : 'scans.page')}{' '}
                    <span className="visually-hidden">{t('scans.replyNo').replace('{n}', String(r.number))}</span>
                  </button>
                ))}
              </span>
            </li>
          ))}
        </ul>
      )}
      {failed && (
        <p className="notice" role="alert">
          {t('products.actionFailed')}
        </p>
      )}
      {editable && scan.replies.length === 0 && (
        <div className="panel-footer">
          <p className="hint">{t(removing ? 'scans.removeSure' : 'scans.removeLead')}</p>
          {removing ? (
            <span className="scan__buttons">
              <button type="button" className="button-danger" onClick={() => void remove()}>
                {t('scans.remove')}
              </button>
              <button type="button" className="button-quiet" onClick={() => setRemoving(false)}>
                {t('scans.cancel')}
              </button>
            </span>
          ) : (
            <button type="button" className="button-quiet" onClick={() => setRemoving(true)}>
              {t('scans.remove')}
            </button>
          )}
        </div>
      )}
    </section>
  );
}
