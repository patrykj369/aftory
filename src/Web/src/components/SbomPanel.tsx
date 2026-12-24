// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as sbomApi from '../api/sbom';
import { sbomFormatLabel, sbomFormatOf, sbomFormats } from '../api/sbom';
import type { SbomComponent, SbomFormat, SbomImport, SbomRevision } from '../api/sbom';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { shortDigest } from '../pages/ProductDetail';

export type SbomClient = Pick<typeof sbomApi, 'listSbomImports' | 'listSbomRevisions' | 'listSbomComponents' | 'importSbom' | 'downloadSbom'>;

type Load<T> = { kind: 'loading' } | { kind: 'failed' } | { kind: 'ready'; value: T };

const statusClass: Record<SbomImport['status'], string> = {
  queued: 'status-review',
  accepted: 'status-ok',
  unchanged: 'status-ok',
  rejected: 'status-unknown',
};

/** How long the panel keeps checking a queued import before leaving it to a manual refresh. */
const POLL_MS = 2000;
const POLL_LIMIT = 30;

/** SBOM of a release (FR-012/013): current revision, its components, history and uploads with their outcome. */
export function SbomPanel({
  tenant,
  releaseId,
  canImport,
  onImported,
  client = sbomApi,
}: {
  tenant: Membership;
  releaseId: string;
  canImport: boolean;
  /** Called when a processed upload was accepted. Keep it stable. */
  onImported?: () => void;
  client?: SbomClient;
}) {
  const { t, formatDateTime } = useI18n();
  const [revisions, setRevisions] = useState<Load<SbomRevision[]>>({ kind: 'loading' });
  const [imports, setImports] = useState<SbomImport[]>([]);
  const [version, setVersion] = useState(0);
  const [polls, setPolls] = useState(0);
  const known = useRef<number | null>(null);
  const reload = useCallback(() => setVersion((v) => v + 1), []);

  useEffect(() => {
    const controller = new AbortController();
    client.listSbomRevisions(tenant.tenantId, releaseId, controller.signal).then(
      (value) => setRevisions({ kind: 'ready', value }),
      () => !controller.signal.aborted && setRevisions({ kind: 'failed' }),
    );
    client.listSbomImports(tenant.tenantId, releaseId, controller.signal).then(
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
  }, [client, tenant.tenantId, releaseId, version, onImported]);

  // Validation runs in the worker: refresh while an upload is still queued.
  const pending = imports.some((i) => i.status === 'queued' && i.jobState !== 'dead_lettered');
  useEffect(() => {
    if (!pending || polls >= POLL_LIMIT) return;
    const timer = window.setTimeout(() => {
      setPolls((p) => p + 1);
      reload();
    }, POLL_MS);
    return () => window.clearTimeout(timer);
  }, [pending, polls, reload]);

  const current = revisions.kind === 'ready' ? revisions.value.find((r) => r.current) : undefined;

  return (
    <>
      <section className="panel" aria-labelledby="sbom-title" aria-busy={revisions.kind === 'loading'}>
        <div className="panel-head">
          <div>
            <h2 id="sbom-title">{t('sbom.title')}</h2>
            <p className="hint">{t('sbom.lead')}</p>
          </div>
          {current && (
            <button type="button" className="button-quiet" onClick={() => void client.downloadSbom(tenant.tenantId, current)}>
              {t('sbom.download')}
            </button>
          )}
        </div>
        {revisions.kind === 'failed' && (
          <p className="notice" role="alert">
            {t('product.failed')}
          </p>
        )}
        {revisions.kind === 'ready' && !current && <p className="hint">{t('sbom.none')}</p>}
        {current && (
          <dl className="facts">
            <div>
              <dt>{t('sbom.revision')}</dt>
              <dd>
                {current.revision}
                {revisions.kind === 'ready' && revisions.value.length > 1 && (
                  <span className="hint">
                    {' '}
                    · {t('sbom.earlier')} {revisions.value.length - 1}
                  </span>
                )}
              </dd>
            </div>
            <div>
              <dt>{t('sbom.format')}</dt>
              <dd>{sbomFormatLabel(current.format, current.specVersion)}</dd>
            </div>
            <div>
              <dt>{t('sbom.components')}</dt>
              <dd>{current.componentCount}</dd>
            </div>
            <div>
              <dt>{t('sbom.imported')}</dt>
              <dd>
                <time dateTime={current.importedAt}>{formatDateTime(new Date(current.importedAt))}</time>
              </dd>
            </div>
            <div className="facts__wide">
              <dt>{t('sbom.documentDigest')}</dt>
              <dd className="mono break">{current.documentSha256}</dd>
            </div>
          </dl>
        )}
        {current && <Components key={current.id} tenant={tenant} revision={current} client={client} />}
      </section>

      {(canImport || imports.length > 0) && (
        <section className="panel" aria-labelledby="sbom-imports-title">
          <div>
            <h2 id="sbom-imports-title">{t('sbom.imports')}</h2>
            <p className="hint">{t('sbom.importsLead')}</p>
          </div>
          {canImport && <Upload tenant={tenant} releaseId={releaseId} client={client} onDone={() => (setPolls(0), reload())} />}
          {imports.length > 0 && (
            <ul className="import-list">
              {imports.map((i) => (
                <li key={i.id}>
                  <div className="import-list__row">
                    <span className={`status ${statusClass[i.status]}`}>{t(`sbom.status.${i.status}` as MessageKey)}</span>
                    {i.revision !== null && (
                      <span>
                        {t('sbom.revision')} {i.revision}
                      </span>
                    )}
                    <span>{sbomFormatLabel(i.format)}</span>
                    <span className="mono" title={i.documentSha256}>
                      {shortDigest(i.documentSha256)}
                    </span>
                    <time className="hint" dateTime={i.createdAt}>
                      {formatDateTime(new Date(i.createdAt))}
                    </time>
                  </div>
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
          )}
        </section>
      )}
    </>
  );
}

function Upload({ tenant, releaseId, client, onDone }: { tenant: Membership; releaseId: string; client: SbomClient; onDone: () => void }) {
  const { t } = useI18n();
  const [file, setFile] = useState<File | null>(null);
  const [format, setFormat] = useState<SbomFormat>('cyclonedx-json');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ error: boolean; text: string; fields: [string, string[]][] } | null>(null);

  const submit = async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    if (!file) return;
    const form = e.currentTarget;
    setBusy(true);
    setMessage(null);
    try {
      await client.importSbom(tenant.tenantId, releaseId, file, format);
      setMessage({ error: false, text: t('sbom.sent'), fields: [] });
      setFile(null);
      form.reset();
      onDone();
    } catch (err) {
      const text =
        err instanceof ApiError && err.status === 413
          ? t('sbom.tooLarge')
          : err instanceof ApiError && err.status === 400
            ? t('sbom.notSupported')
            : t('products.actionFailed');
      setMessage({ error: true, text, fields: err instanceof ApiError ? Object.entries(err.errors ?? {}) : [] });
    } finally {
      setBusy(false);
    }
  };

  return (
    <form className="form-inline" onSubmit={(e) => void submit(e)}>
      <label className="field">
        <span>{t('sbom.file')}</span>
        <input
          type="file"
          accept="application/vnd.cyclonedx+json,application/json,application/vnd.cyclonedx+xml,application/spdx+json,text/spdx,.json,.xml,.spdx"
          onChange={(e) => {
            const chosen = e.target.files?.[0] ?? null;
            setFile(chosen);
            if (chosen) setFormat(sbomFormatOf(chosen.name));
          }}
        />
      </label>
      <label className="field">
        <span>{t('sbom.formatField')}</span>
        <select value={format} onChange={(e) => setFormat(e.target.value as SbomFormat)}>
          {sbomFormats.map((f) => (
            <option key={f} value={f}>
              {sbomFormatLabel(f)}
            </option>
          ))}
        </select>
      </label>
      <button type="submit" className="button-primary" disabled={busy || !file}>
        {t('sbom.upload')}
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

function Components({ tenant, revision, client }: { tenant: Membership; revision: SbomRevision; client: SbomClient }) {
  const { t } = useI18n();
  const [query, setQuery] = useState('');
  const [applied, setApplied] = useState('');
  const [state, setState] = useState<Load<{ items: SbomComponent[]; total: number; next: string | null }>>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.listSbomComponents(tenant.tenantId, revision.id, applied, null, controller.signal).then(
      (p) => setState({ kind: 'ready', value: { items: p.items, total: p.page.total, next: p.page.nextCursor } }),
      () => !controller.signal.aborted && setState({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, revision.id, applied]);

  const more = () => {
    if (state.kind !== 'ready' || !state.value.next) return;
    const current = state.value;
    client.listSbomComponents(tenant.tenantId, revision.id, applied, current.next).then(
      (p) => setState({ kind: 'ready', value: { items: [...current.items, ...p.items], total: p.page.total, next: p.page.nextCursor } }),
      () => undefined,
    );
  };

  return (
    <div className="subsection">
      <form
        className="form-inline"
        role="search"
        onSubmit={(e) => {
          e.preventDefault();
          setState({ kind: 'loading' });
          setApplied(query.trim());
        }}
      >
        <label className="field">
          <span>{t('sbom.search')}</span>
          <input type="search" value={query} onChange={(e) => setQuery(e.target.value)} maxLength={200} />
        </label>
        <button type="submit" className="button-secondary">
          {t('sbom.searchSubmit')}
        </button>
      </form>
      {state.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {state.kind === 'ready' && state.value.items.length === 0 && <p className="hint">{t('sbom.noComponents')}</p>}
      {state.kind === 'ready' && state.value.items.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('sbom.component')}</th>
                <th scope="col">{t('sbom.version')}</th>
                <th scope="col">{t('sbom.type')}</th>
                <th scope="col">Package URL</th>
              </tr>
            </thead>
            <tbody>
              {state.value.items.map((c) => (
                <tr key={c.ordinal}>
                  <td data-label={t('sbom.component')}>
                    {c.group && <span className="hint">{c.group} / </span>}
                    {c.name}
                  </td>
                  <td className="mono" data-label={t('sbom.version')}>
                    {c.version ?? '—'}
                  </td>
                  <td data-label={t('sbom.type')}>{c.type}</td>
                  <td className="mono break" data-label="Package URL">
                    {c.purl ?? '—'}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {state.kind === 'ready' && state.value.next && (
        <div>
          <button type="button" className="button-secondary" onClick={more}>
            {t('products.more')}
          </button>
        </div>
      )}
    </div>
  );
}
