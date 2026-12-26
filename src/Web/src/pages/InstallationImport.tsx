// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as baseApi from '../api/installedBase';
import { importFiles, type ImportFile, type InstallationImport as Import } from '../api/installedBase';
import { useI18n } from '../i18n/I18nProvider';
import { messages, type MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { canEditRegistry } from './Products';

type Api = Pick<typeof baseApi, 'previewImport' | 'getImport' | 'listImports' | 'commitImport' | 'downloadTemplate'>;

const POLL_MS = 1500;
const POLL_LIMIT = 40;

const statusClass: Record<Import['status'], string> = {
  previewed: 'status status-review',
  expired: 'status status-unknown',
  committing: 'status status-review',
  committed: 'status status-ok',
  failed: 'status status-unknown',
};

const codeKeys = new Set(
  Object.keys(messages.en)
    .filter((k) => k.startsWith('import.code.'))
    .map((k) => k.slice('import.code.'.length)),
);

const changeText = (value: unknown) => (value === null || value === undefined || value === '' ? '—' : String(value));

/**
 * Excel or CSV import of the installed base (FR-023): upload, preview with every row error, then commit.
 * Rows are matched by identifier only; the same files twice change nothing.
 */
export function InstallationImport({ tenant, client = baseApi, pollMs = POLL_MS }: { tenant: Membership; client?: Api; pollMs?: number }) {
  const { t, locale } = useI18n();
  const editable = canEditRegistry(tenant);
  const [files, setFiles] = useState<Partial<Record<ImportFile, File>>>({});
  const [current, setCurrent] = useState<Import | null>(null);
  const [recent, setRecent] = useState<Import[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [formKey, setFormKey] = useState(0);

  const loadRecent = useCallback(
    (signal?: AbortSignal) =>
      client.listImports(tenant.tenantId, signal).then(
        (p) => setRecent(p.items),
        () => undefined,
      ),
    [client, tenant.tenantId],
  );

  useEffect(() => {
    const controller = new AbortController();
    void loadRecent(controller.signal);
    return () => controller.abort();
  }, [loadRecent]);

  // While the commit job runs, follow the import until it is written or refused.
  useEffect(() => {
    if (current?.status !== 'committing') return;
    let polls = 0;
    const id = current.id;
    const timer = window.setInterval(() => {
      polls += 1;
      client.getImport(tenant.tenantId, id).then(
        (next) => {
          if (next.status !== 'committing' || polls >= POLL_LIMIT) {
            window.clearInterval(timer);
            void loadRecent();
          }
          setCurrent(next);
        },
        () => undefined,
      );
    }, pollMs);
    return () => window.clearInterval(timer);
  }, [client, tenant.tenantId, current?.id, current?.status, pollMs, loadRecent]);

  const preview = async (e: FormEvent) => {
    e.preventDefault();
    setError(null);
    setBusy(true);
    try {
      setCurrent(await client.previewImport(tenant.tenantId, files));
      void loadRecent();
    } catch (err) {
      setError(err instanceof ApiError && err.status === 413 ? t('import.tooLarge') : t('products.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  const commit = async () => {
    if (!current) return;
    setError(null);
    setBusy(true);
    try {
      setCurrent((await client.commitImport(tenant.tenantId, current.id)).import);
    } catch (err) {
      setError(err instanceof ApiError && err.status === 409 ? (err.detail ?? t('products.actionFailed')) : t('products.actionFailed'));
    } finally {
      setBusy(false);
    }
  };

  const open = (importId: string) =>
    client.getImport(tenant.tenantId, importId).then(
      (next) => setCurrent(next),
      () => setError(t('product.failed')),
    );

  const download = (name: ImportFile, format: 'xlsx' | 'csv') =>
    void client.downloadTemplate(tenant.tenantId, name, format, locale).catch(() => setError(t('products.actionFailed')));

  const chosen = importFiles.filter((f) => files[f]);
  return (
    <>
      <header className="page-header">
        <nav aria-label={t('product.breadcrumb')} className="breadcrumb">
          <Link href="/installations">{t('base.title')}</Link>
        </nav>
        <h1>{t('import.title')}</h1>
        <p className="lead">{t('import.lead')}</p>
      </header>

      {editable && (
        <section className="panel" aria-labelledby="import-upload-title">
          <div>
            <h2 id="import-upload-title">{t('import.upload')}</h2>
            <p className="hint">{t('import.uploadLead')}</p>
          </div>
          <form key={formKey} className="form" onSubmit={(e) => void preview(e)}>
            <div className="import-files">
              {importFiles.map((name) => (
                <div key={name} className="import-file">
                  <label className="field">
                    <span>{t(`import.file.${name}` as MessageKey)}</span>
                    <input type="file" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet,.csv,text/csv" onChange={(e) => setFiles({ ...files, [name]: e.target.files?.[0] })} />
                  </label>
                  <div className="import-templates">
                    <button type="button" className="button-quiet" onClick={() => download(name, 'xlsx')}>
                      {t('import.template')}
                      <span className="visually-hidden"> {t(`import.file.${name}` as MessageKey)}</span>
                    </button>
                    <button type="button" className="link-button" onClick={() => download(name, 'csv')}>
                      CSV
                      <span className="visually-hidden"> {t(`import.file.${name}` as MessageKey)}</span>
                    </button>
                  </div>
                </div>
              ))}
            </div>
            <p className="hint">{t('import.rules')}</p>
            {error && (
              <p className="notice" role="alert">
                {error}
              </p>
            )}
            <div>
              <button type="submit" className="button-primary" disabled={busy || chosen.length === 0}>
                {t('import.preview')}
              </button>
            </div>
          </form>
        </section>
      )}

      {current && (
        <ImportResult
          value={current}
          editable={editable}
          busy={busy}
          onCommit={() => void commit()}
          onReset={() => {
            setCurrent(null);
            setFiles({});
            setFormKey((k) => k + 1);
          }}
        />
      )}

      <section className="panel" aria-labelledby="import-recent-title">
        <h2 id="import-recent-title">{t('import.recent')}</h2>
        {recent.length === 0 && <p className="hint">{t('import.noRecent')}</p>}
        {recent.length > 0 && <RecentImports items={recent} onOpen={(id) => void open(id)} />}
      </section>
    </>
  );
}

function ImportResult({
  value,
  editable,
  busy,
  onCommit,
  onReset,
}: {
  value: Import;
  editable: boolean;
  busy: boolean;
  onCommit: () => void;
  onReset: () => void;
}) {
  const { t, formatDateTime } = useI18n();
  const blocked = value.errorCount > 0;
  const noteText = (note: string) =>
    note.startsWith('withdrawal') ? t('import.note.withdrawal') : t('import.note.topology').replace('{n}', /\d+/.exec(note)?.[0] ?? '?');
  const nothingToDo = value.rows.new === 0 && value.rows.changed === 0;
  return (
    <section className="panel" aria-labelledby="import-result-title" aria-live="polite">
      <div className="panel-head">
        <h2 id="import-result-title">{t(value.status === 'committed' || value.status === 'failed' ? 'import.report' : 'import.previewTitle')}</h2>
        <span className={statusClass[value.status]}>{t(`import.status.${value.status}` as MessageKey)}</span>
      </div>
      <dl className="tiles">
        {(['new', 'changed', 'unchanged', 'rejected'] as const).map((k) => (
          <div key={k} className={k === 'rejected' && value.rows.rejected > 0 ? 'tile tile--alert' : 'tile'}>
            <dt>{t(`import.rows.${k}` as MessageKey)}</dt>
            <dd>{value.rows[k]}</dd>
          </div>
        ))}
      </dl>

      {value.status === 'previewed' && blocked && <p className="notice">{t('import.blocked')}</p>}
      {value.status === 'previewed' && !blocked && <p className="hint">{t('import.ready').replace('{time}', formatDateTime(new Date(value.expiresAt)))}</p>}
      {value.status === 'committing' && <p className="hint">{t('import.committing')}</p>}
      {value.status === 'failed' && <p className="notice">{t('import.failedLead')}</p>}
      {value.status === 'committed' && <p className="hint">{t(nothingToDo ? 'import.committedNothing' : 'import.committedLead')}</p>}
      {value.status === 'expired' && <p className="notice">{t('import.expiredLead')}</p>}

      {value.errors.length > 0 && (
        <div className="subsection">
          <h3>
            {t('import.errors')}
            <span className="count">{value.errorCount}</span>
          </h3>
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('import.col.file')}</th>
                  <th scope="col">{t('import.col.row')}</th>
                  <th scope="col">{t('import.col.column')}</th>
                  <th scope="col">{t('import.col.problem')}</th>
                </tr>
              </thead>
              <tbody>
                {value.errors.map((e, n) => (
                  <tr key={`${e.file}:${e.row}:${e.column}:${e.code}:${n}`}>
                    <td data-label={t('import.col.file')}>{t(`import.file.${e.file}` as MessageKey)}</td>
                    <td data-label={t('import.col.row')}>{e.row > 0 ? e.row : '—'}</td>
                    <td data-label={t('import.col.column')} className="mono">
                      {e.column}
                    </td>
                    <td data-label={t('import.col.problem')}>{codeKeys.has(e.code) ? t(`import.code.${e.code}` as MessageKey) : e.message}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {value.errorCount > value.errors.length && <p className="hint">{t('import.moreErrors')}</p>}
        </div>
      )}

      {value.changes.length > 0 && (
        <div className="subsection">
          <h3>{t(value.status === 'committed' ? 'import.applied' : 'import.planned')}</h3>
          <ul className="change-list">
            {value.changes.map((c) => (
              <li key={`${c.file}:${c.row}`}>
                <span className={c.kind === 'new' ? 'tag tag--info' : 'tag'}>{t(`import.kind.${c.kind}` as MessageKey)}</span>
                <span className="mono">{c.externalId}</span>
                {c.fields &&
                  Object.entries(c.fields).map(([field, change]) => (
                    <span key={field} className="hint">
                      {' '}
                      <span className="mono">{field}</span>: {changeText(change.from)} → {changeText(change.to)}
                    </span>
                  ))}
                {c.note && <span className="hint"> · {noteText(c.note)}</span>}
              </li>
            ))}
          </ul>
        </div>
      )}

      <div className="cell-actions">
        {editable && value.status === 'previewed' && (
          <button type="button" className="button-primary" disabled={busy || blocked} onClick={onCommit}>
            {t(nothingToDo ? 'import.commitNothing' : 'import.commit')}
          </button>
        )}
        {editable && value.status !== 'committing' && (
          <button type="button" className="button-quiet" onClick={onReset}>
            {t('import.again')}
          </button>
        )}
      </div>
    </section>
  );
}

function RecentImports({ items, onOpen }: { items: Import[]; onOpen: (id: string) => void }) {
  const { t, formatDateTime } = useI18n();
  return (
    <div className="table-wrap">
      <table className="table table--stack">
        <thead>
          <tr>
            <th scope="col">{t('import.col.when')}</th>
            <th scope="col">{t('import.col.files')}</th>
            <th scope="col">{t('import.col.result')}</th>
            <th scope="col">{t('products.status')}</th>
          </tr>
        </thead>
        <tbody>
          {items.map((i) => (
            <tr key={i.id}>
              <td data-label={t('import.col.when')}>
                <button type="button" className="link-button" onClick={() => onOpen(i.id)}>
                  {formatDateTime(new Date(i.createdAt))}
                </button>
                {i.sourceId && <span className="hint block">{t('import.fromSource')}</span>}
              </td>
              <td data-label={t('import.col.files')}>
                {importFiles
                  .filter((f) => i.files[f])
                  .map((f) => t(`import.file.${f}` as MessageKey))
                  .join(', ')}
              </td>
              <td data-label={t('import.col.result')}>
                {t('import.summary')
                  .replace('{new}', String(i.rows.new))
                  .replace('{changed}', String(i.rows.changed))
                  .replace('{rejected}', String(i.rows.rejected))}
              </td>
              <td data-label={t('products.status')}>
                <span className={statusClass[i.status]}>{t(`import.status.${i.status}` as MessageKey)}</span>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
