// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import * as findingsApi from '../api/findings';
import { findingReportFormats } from '../api/findings';
import type { Finding, FindingFilter, FindingImport, FindingReportFormat, FindingSummary, Severity } from '../api/findings';
import type { Membership } from '../api/identity';
import { questionHref } from '../api/questions';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

export type FindingsClient = Pick<typeof findingsApi, 'listFindings' | 'listFindingImports' | 'importFindings' | 'downloadFindingImport'>;

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

/** Tiles in order of urgency; "none" is rare and stays in the filter list only. */
const tileSeverities: Severity[] = ['critical', 'high', 'medium', 'low', 'unknown'];

const importStatus: Record<FindingImport['status'], string> = {
  queued: 'status status-review',
  accepted: 'status status-ok',
  rejected: 'status status-unknown',
};

const POLL_MS = 2000;
const POLL_LIMIT = 30;

/**
 * SCA findings of a release (FR-030): what scanners report, with the reports they came from. Nothing here is an
 * assessment, so the panel never shows "affected" or "not affected", and an empty list never reads as "safe".
 */
export function FindingsPanel({
  tenant,
  releaseId,
  canImport,
  onImported,
  client = findingsApi,
  pollMs = POLL_MS,
}: {
  tenant: Membership;
  releaseId: string;
  canImport: boolean;
  /** Called when a processed upload was accepted. Keep it stable. */
  onImported?: () => void;
  client?: FindingsClient;
  pollMs?: number;
}) {
  const { t } = useI18n();
  const [filter, setFilter] = useState<FindingFilter>({});
  const [query, setQuery] = useState('');
  const [page, setPage] = useState<Load<{ items: Finding[]; summary: FindingSummary; total: number; next: string | null }>>({ kind: 'loading' });
  const [imports, setImports] = useState<FindingImport[]>([]);
  const [version, setVersion] = useState(0);
  const [polls, setPolls] = useState(0);
  const known = useRef<number | null>(null);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    client.listFindings(tenant.tenantId, releaseId, filter, null, controller.signal).then(
      (p) => setPage({ kind: 'ready', value: { items: p.items, summary: p.summary, total: p.page.total, next: p.page.nextCursor } }),
      () => !controller.signal.aborted && setPage({ kind: 'failed' }),
    );
    client.listFindingImports(tenant.tenantId, releaseId, controller.signal).then(
      (list) => {
        const accepted = list.filter((i) => i.status === 'accepted').length;
        // What waits for an assessment changed; the panels next to this one only learn it from here.
        if (known.current !== null && known.current !== accepted) onImported?.();
        known.current = accepted;
        setImports(list);
      },
      () => undefined,
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, releaseId, filter, version, onImported]);

  // Validation runs in the worker: refresh while a report is still queued.
  const pending = imports.some((i) => i.status === 'queued' && i.jobState !== 'dead_lettered');
  useEffect(() => {
    if (!pending || polls >= POLL_LIMIT) return;
    const timer = window.setTimeout(() => {
      setPolls((p) => p + 1);
      reload();
    }, pollMs);
    return () => window.clearTimeout(timer);
  }, [pending, polls, reload, pollMs]);

  const more = () => {
    if (page.kind !== 'ready' || !page.value.next) return;
    const current = page.value;
    client.listFindings(tenant.tenantId, releaseId, filter, current.next).then(
      (p) => setPage({ kind: 'ready', value: { ...current, items: [...current.items, ...p.items], next: p.page.nextCursor } }),
      () => undefined,
    );
  };

  const toggle = (next: FindingFilter) => {
    const same = next.severity === filter.severity && next.state === filter.state;
    setFilter(same ? { q: filter.q } : { ...next, q: filter.q });
  };

  const summary = page.kind === 'ready' ? page.value.summary : null;
  const filtered = Boolean(filter.severity || filter.state || filter.q);
  return (
    <>
      <section className="panel" aria-labelledby="findings-title" aria-busy={page.kind === 'loading'}>
        <div>
          <h2 id="findings-title">
            {t('findings.title')}
            {summary && <span className="count">{summary.total}</span>}
          </h2>
          <p className="hint">{t('findings.lead')}</p>
        </div>

        {summary && summary.total > 0 && (
          <div className="tiles tiles--filter" role="group" aria-label={t('findings.filterBySeverity')}>
            {tileSeverities.map((s) => (
              <button
                key={s}
                type="button"
                className={`tile tile--${s}`}
                aria-pressed={filter.severity === s && filter.state === 'reported'}
                onClick={() => toggle({ severity: s, state: 'reported' })}
              >
                <span className="tile__label">{t(`severity.${s}` as MessageKey)}</span>
                <span className="tile__value">{summary[s]}</span>
              </button>
            ))}
            <button
              type="button"
              className="tile tile--muted"
              aria-pressed={!filter.severity && filter.state === 'not_reported'}
              onClick={() => toggle({ state: 'not_reported' })}
            >
              <span className="tile__label">{t('findings.notReportedTile')}</span>
              <span className="tile__value">{summary.notReported}</span>
            </button>
          </div>
        )}

        {summary && summary.total > 0 && (
          <form
            className="form-inline"
            role="search"
            onSubmit={(e) => {
              e.preventDefault();
              setFilter({ ...filter, q: query.trim() || undefined });
            }}
          >
            <label className="field">
              <span>{t('findings.search')}</span>
              <input type="search" value={query} onChange={(e) => setQuery(e.target.value)} maxLength={200} />
            </label>
            <button type="submit" className="button-secondary">
              {t('sbom.searchSubmit')}
            </button>
            {filtered && (
              <button
                type="button"
                className="button-quiet"
                onClick={() => {
                  setQuery('');
                  setFilter({});
                }}
              >
                {t('findings.clear')}
              </button>
            )}
          </form>
        )}

        {page.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {page.kind === 'ready' && page.value.summary.total === 0 && <p className="hint">{t('findings.none')}</p>}
        {page.kind === 'ready' && page.value.summary.total > 0 && page.value.items.length === 0 && <p className="hint">{t('findings.noMatch')}</p>}
        {page.kind === 'ready' && page.value.items.length > 0 && <FindingTable items={page.value.items} />}
        {page.kind === 'ready' && page.value.next && (
          <div>
            <button type="button" className="button-secondary" onClick={more}>
              {t('products.more')}
            </button>
          </div>
        )}
      </section>

      {(canImport || imports.length > 0) && (
        <section className="panel" aria-labelledby="finding-imports-title">
          <div>
            <h2 id="finding-imports-title">{t('findings.imports')}</h2>
            <p className="hint">{t('findings.importsLead')}</p>
          </div>
          {canImport && (
            <Upload
              tenant={tenant}
              releaseId={releaseId}
              client={client}
              onDone={() => {
                setPolls(0);
                reload();
              }}
            />
          )}
          {imports.length > 0 && <ImportList tenant={tenant} items={imports} client={client} />}
        </section>
      )}
    </>
  );
}

function FindingTable({ items }: { items: Finding[] }) {
  const { t, formatDateTime } = useI18n();
  return (
    <div className="table-wrap">
      <table className="table table--stack">
        <thead>
          <tr>
            <th scope="col">{t('findings.vulnerability')}</th>
            <th scope="col">{t('findings.severity')}</th>
            <th scope="col">{t('sbom.component')}</th>
            <th scope="col">{t('findings.inSbom')}</th>
            <th scope="col">{t('findings.lastReport')}</th>
          </tr>
        </thead>
        <tbody>
          {items.map((f) => (
            <tr key={f.id} className={f.notReportedSince ? 'row--muted' : undefined}>
              <td data-label={t('findings.vulnerability')}>
                {f.advisoryUrl ? (
                  <a className="mono" href={f.advisoryUrl} target="_blank" rel="noopener noreferrer">
                    {f.vulnerabilityId}
                  </a>
                ) : (
                  <span className="mono">{f.vulnerabilityId}</span>
                )}
                {f.aliases.length > 0 && (
                  <span className="hint block">
                    {t('findings.aliases')} <span className="mono">{f.aliases.join(', ')}</span>
                  </span>
                )}
              </td>
              <td data-label={t('findings.severity')}>
                <span className={`sev sev--${f.severity}`}>{t(`severity.${f.severity}` as MessageKey)}</span>
              </td>
              <td data-label={t('sbom.component')}>
                {f.component.name} <span className="mono">{f.component.version}</span>
                {f.component.purl && <span className="hint mono break block">{f.component.purl}</span>}
              </td>
              <td data-label={t('findings.inSbom')}>
                {t(f.inCurrentSbom === null ? 'findings.sbomUnknown' : f.inCurrentSbom ? 'findings.sbomYes' : 'findings.sbomNo')}
              </td>
              <td data-label={t('findings.lastReport')}>
                <time dateTime={f.lastSeenAt}>{formatDateTime(new Date(f.lastSeenAt))}</time>
                <span className="hint block">
                  {f.scanner}
                  {f.observations > 1 && ` · ${t('findings.reports').replace('{n}', String(f.observations))}`}
                </span>
                {f.notReportedSince && (
                  <span className="tag tag--review block-tag">
                    {t('findings.notReportedSince').replace('{time}', formatDateTime(new Date(f.notReportedSince)))}
                  </span>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function ImportList({ tenant, items, client }: { tenant: Membership; items: FindingImport[]; client: FindingsClient }) {
  const { t, formatDateTime } = useI18n();
  return (
    <ul className="import-list">
      {items.map((i) => (
        <li key={i.id}>
          <div className="import-list__row">
            <span className={importStatus[i.status]}>{t(`findings.status.${i.status}` as MessageKey)}</span>
            <span className="mono">{i.sourceImportId}</span>
            {i.scanner && <span>{i.scanner.name}</span>}
            {i.format && i.format !== 'aftory' && <span className="hint">{t(`findings.format.${i.format}` as MessageKey)}</span>}
            <time className="hint" dateTime={i.createdAt}>
              {formatDateTime(new Date(i.createdAt))}
            </time>
            <button type="button" className="button-quiet" onClick={() => void client.downloadFindingImport(tenant.tenantId, i).catch(() => undefined)}>
              {t('sbom.download')}
            </button>
            {i.status === 'accepted' && (
              <Link href={questionHref('report_review', { reportKind: 'finding_import', reportId: i.id })}>{t('questions.linkReport')}</Link>
            )}
          </div>
          {i.counts && (
            <p className="hint">
              {t('findings.counts')
                .replace('{reported}', String(i.counts.reported))
                .replace('{new}', String(i.counts.new))
                .replace('{seen}', String(i.counts.seenAgain))
                .replace('{missing}', String(i.counts.noLongerReported))}
              {i.counts.ignored ? ` ${t('findings.ignored').replace('{ignored}', String(i.counts.ignored))}` : ''}
            </p>
          )}
          {i.status === 'queued' && (i.jobState === 'failed' || i.jobState === 'dead_lettered') && <p className="hint">{t('sbom.jobProblem')}</p>}
          {i.errors.length > 0 && (
            <ul className="field-errors">
              {i.errors.map((e, n) => (
                <li key={n}>
                  <span className="mono">{e.path}</span>: {e.message}
                </li>
              ))}
            </ul>
          )}
        </li>
      ))}
    </ul>
  );
}

function Upload({ tenant, releaseId, client, onDone }: { tenant: Membership; releaseId: string; client: FindingsClient; onDone: () => void }) {
  const { t } = useI18n();
  const [file, setFile] = useState<File | null>(null);
  const [format, setFormat] = useState<FindingReportFormat>('aftory');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ error: boolean; text: string; fields: [string, string[]][] } | null>(null);

  const submit = async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    if (!file) return;
    const form = e.currentTarget;
    setBusy(true);
    setMessage(null);
    try {
      await client.importFindings(tenant.tenantId, releaseId, file, format);
      setMessage({ error: false, text: t('findings.sent'), fields: [] });
      setFile(null);
      form.reset();
      onDone();
    } catch (err) {
      const text =
        err instanceof ApiError && err.status === 413
          ? t('sbom.tooLarge')
          : err instanceof ApiError && err.status === 409
            ? t('findings.conflict')
            : err instanceof ApiError && err.status === 400
              ? t('findings.invalid')
              : t('products.actionFailed');
      setMessage({ error: true, text, fields: err instanceof ApiError ? Object.entries(err.errors ?? {}) : [] });
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className="form-inline" onSubmit={(e) => void submit(e)}>
      <label className="field">
        <span>{t('findings.formatLabel')}</span>
        <select value={format} onChange={(e) => setFormat(e.target.value as FindingReportFormat)}>
          {findingReportFormats.map((f) => (
            <option key={f} value={f}>
              {t(`findings.format.${f}` as MessageKey)}
            </option>
          ))}
        </select>
      </label>
      <label className="field">
        <span>{t('findings.file')}</span>
        <input type="file" accept="application/json,.json,.sarif" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
      </label>
      <button type="submit" className="button-primary" disabled={busy || !file}>
        {t('findings.upload')}
      </button>
      {message && (
        <div className={message.error ? 'notice form-inline__full' : 'hint form-inline__full'} role={message.error ? 'alert' : 'status'}>
          <p>{message.text}</p>
          {message.fields.length > 0 && (
            <ul className="field-errors">
              {message.fields.map(([field, messages]) => (
                <li key={field}>
                  <span className="mono">{field}</span>: {messages.join(' ')}
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </form>
  );
}
