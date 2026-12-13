// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState, type ChangeEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as vexApi from '../api/vex';
import type { VexFormat, VexImport, VexItem, VexPreview } from '../api/vex';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

export type VexClient = Pick<typeof vexApi, 'previewVex' | 'importVex' | 'listVexImports' | 'downloadVex' | 'downloadVexImport'>;

type Load<T> = { kind: 'loading' } | { kind: 'ready'; value: T } | { kind: 'failed' };

type Step =
  | { kind: 'idle' }
  | { kind: 'reading' }
  | { kind: 'preview'; file: File; preview: VexPreview }
  | { kind: 'importing'; file: File; preview: VexPreview }
  | { kind: 'imported'; result: VexImport }
  | { kind: 'refused'; issues: string[] };

const resultTag = (r: VexItem['result']) => (r === 'draft_created' ? 'tag tag--strong' : 'tag');

/**
 * VEX for the release (PSCP-061, FR-035). Export carries approved decisions only. An imported statement becomes a draft
 * that a Security Manager has to approve, so the preview says, per vulnerability, what would be written.
 */
export function VexPanel({
  tenant,
  releaseId,
  canImport,
  onImported,
  client = vexApi,
}: {
  tenant: Membership;
  releaseId: string;
  canImport: boolean;
  onImported?: () => void;
  client?: VexClient;
}) {
  const { t, formatDateTime } = useI18n();
  const [history, setHistory] = useState<Load<VexImport[]>>({ kind: 'loading' });
  const [version, setVersion] = useState(0);
  const [step, setStep] = useState<Step>({ kind: 'idle' });
  const [downloadFailed, setDownloadFailed] = useState(false);

  useEffect(() => {
    const controller = new AbortController();
    client.listVexImports(tenant.tenantId, releaseId, controller.signal).then(
      (value) => setHistory({ kind: 'ready', value }),
      () => !controller.signal.aborted && setHistory({ kind: 'failed' }),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, releaseId, version]);

  const issuesOf = (err: unknown) =>
    err instanceof ApiError && err.errors
      ? Object.entries(err.errors).flatMap(([path, msgs]) => msgs.map((m) => (path && path !== '$' ? `${path}: ${m}` : m)))
      : [err instanceof ApiError && err.status === 413 ? t('vex.tooLarge') : t('vex.failed')];

  const choose = (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file) return;
    setStep({ kind: 'reading' });
    client.previewVex(tenant.tenantId, releaseId, file).then(
      (preview) => setStep({ kind: 'preview', file, preview }),
      (err: unknown) => setStep({ kind: 'refused', issues: issuesOf(err) }),
    );
  };

  const confirm = () => {
    if (step.kind !== 'preview') return;
    setStep({ ...step, kind: 'importing' });
    client.importVex(tenant.tenantId, releaseId, step.file).then(
      (result) => {
        setStep({ kind: 'imported', result });
        setVersion((v) => v + 1);
        onImported?.();
      },
      (err: unknown) => setStep({ kind: 'refused', issues: issuesOf(err) }),
    );
  };

  const download = (run: () => Promise<void>) => {
    setDownloadFailed(false);
    run().catch(() => setDownloadFailed(true));
  };

  const shown = step.kind === 'preview' || step.kind === 'importing' ? step.preview : step.kind === 'imported' ? step.result : null;
  const drafts = shown ? shown.items.filter((i) => i.result === 'draft_created').length : 0;

  return (
    <section className="panel" aria-labelledby="vex-title">
      <div className="panel-head">
        <div>
          <h2 id="vex-title">{t('vex.title')}</h2>
          <p className="hint">{t('vex.lead')}</p>
        </div>
      </div>

      <div className="sort-toggle" role="group" aria-label={t('vex.export')}>
        <span className="hint">{t('vex.export')}</span>
        {(['openvex', 'cyclonedx'] as VexFormat[]).map((f) => (
          <button key={f} type="button" className="button-secondary" onClick={() => download(() => client.downloadVex(tenant.tenantId, releaseId, f))}>
            {t(f === 'openvex' ? 'vex.format.openvex' : 'vex.format.cyclonedx')}
          </button>
        ))}
      </div>
      <p className="hint">{t('vex.exportHint')}</p>

      {canImport && (
        <div className="vex-import">
          <label className="field">
            <span>{t('vex.import')}</span>
            <input
              type="file"
              accept="application/json,.json"
              disabled={step.kind === 'reading' || step.kind === 'importing'}
              onChange={choose}
            />
          </label>
          <p className="hint">{t('vex.importHint')}</p>
        </div>
      )}

      {step.kind === 'reading' && <p className="hint">{t('vex.reading')}</p>}
      {step.kind === 'refused' && (
        <div className="notice" role="alert">
          <p>{t('vex.refused')}</p>
          <ul>
            {step.issues.map((issue) => (
              <li key={issue}>{issue}</li>
            ))}
          </ul>
        </div>
      )}
      {shown && (
        <div className="vex-result">
          <p role="status">
            {step.kind === 'imported'
              ? t('vex.imported').replace('{drafts}', String(drafts))
              : t('vex.previewSummary')
                  .replace('{statements}', String(shown.statements))
                  .replace('{drafts}', String(drafts))}
            {shown.author && <> · {t('vex.author').replace('{author}', shown.author)}</>}
          </p>
          <div className="table-wrap">
            <table className="table table--stack">
              <thead>
                <tr>
                  <th scope="col">{t('findings.vulnerability')}</th>
                  <th scope="col">{t('vex.statement')}</th>
                  <th scope="col">{t('vex.result')}</th>
                </tr>
              </thead>
              <tbody>
                {shown.items.map((i) => (
                  <tr key={i.index}>
                    <td data-label={t('findings.vulnerability')}>
                      <span className="mono">{i.vulnerabilityId ?? '—'}</span>
                    </td>
                    <td data-label={t('vex.statement')}>
                      <span className="mono">{i.status ?? '—'}</span>
                      {i.outcome && <span className="hint block">→ {t(`assessments.outcome.${i.outcome}` as MessageKey)}</span>}
                    </td>
                    <td data-label={t('vex.result')}>
                      <span className={`${resultTag(i.result)} tag--flush`}>{t(`vex.result.${i.result}` as MessageKey)}</span>
                      {i.problem && <span className="hint block">{i.problem}</span>}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {step.kind !== 'imported' && (
            <div className="actions-row">
              <button type="button" className="button-primary" onClick={confirm} disabled={step.kind === 'importing' || drafts === 0}>
                {t('vex.confirm').replace('{drafts}', String(drafts))}
              </button>
              <button type="button" className="button-quiet" onClick={() => setStep({ kind: 'idle' })} disabled={step.kind === 'importing'}>
                {t('vex.cancel')}
              </button>
            </div>
          )}
        </div>
      )}

      <h3>{t('vex.history')}</h3>
      {history.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('product.failed')}
        </p>
      )}
      {history.kind === 'ready' && history.value.length === 0 && <p className="hint">{t('vex.noHistory')}</p>}
      {history.kind === 'ready' && history.value.length > 0 && (
        <div className="table-wrap">
          <table className="table table--stack">
            <thead>
              <tr>
                <th scope="col">{t('vex.importedAt')}</th>
                <th scope="col">{t('vex.file')}</th>
                <th scope="col">{t('vex.statements')}</th>
                <th scope="col">
                  <span className="visually-hidden">{t('vex.original')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {history.value.map((i) => (
                <tr key={i.id}>
                  <td data-label={t('vex.importedAt')}>
                    <time dateTime={i.importedAt}>{formatDateTime(new Date(i.importedAt))}</time>
                  </td>
                  <td data-label={t('vex.file')}>
                    <span className="mono">{i.fileName}</span>
                    <span className="hint block">
                      {t(i.format === 'openvex' ? 'vex.format.openvex' : 'vex.format.cyclonedx')}
                      {i.author && <> · {i.author}</>}
                    </span>
                  </td>
                  <td data-label={t('vex.statements')}>
                    {t('vex.counts').replace('{statements}', String(i.statements)).replace('{drafts}', String(i.draftsCreated))}
                  </td>
                  <td className="cell-actions">
                    <button type="button" className="button-quiet" onClick={() => download(() => client.downloadVexImport(tenant.tenantId, i))}>
                      {t('vex.original')}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {downloadFailed && (
        <p className="notice" role="alert">
          {t('vex.downloadFailed')}
        </p>
      )}
    </section>
  );
}
