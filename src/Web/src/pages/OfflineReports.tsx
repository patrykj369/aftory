// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Upload of a signed offline report (FR-047, PSCP-062, docs/60). A server that cannot reach Aftory is measured with
// aftory-measure --sign-key; a member carries the file here. The server checks the signature, the key and the event;
// this page sends the file as it is and shows the answer.
import { useState, type ChangeEvent } from 'react';
import { ApiError } from '../api/client';
import type { Membership } from '../api/identity';
import * as offlineApi from '../api/offlineReports';
import { offlineRefusals, type OfflineRefusal, type OfflineReportReceipt } from '../api/offlineReports';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';

export type OfflineReportsClient = Pick<typeof offlineApi, 'submitOfflineReport'>;

type Outcome =
  | { kind: 'stored'; file: string; receipt: OfflineReportReceipt }
  | { kind: 'refused'; file: string; reason: OfflineRefusal | null; detail: string | null }
  | { kind: 'invalid'; file: string; fields: [string, string[]][]; detail: string | null }
  | { kind: 'conflict'; file: string; detail: string | null };

export function OfflineReports({ tenant, client = offlineApi }: { tenant: Membership; client?: OfflineReportsClient }) {
  const { t, formatDateTime } = useI18n();
  const [busy, setBusy] = useState(false);
  const [outcome, setOutcome] = useState<Outcome | null>(null);

  const upload = async (e: ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0];
    e.target.value = '';
    if (!file) return;
    setBusy(true);
    setOutcome(null);
    try {
      setOutcome({ kind: 'stored', file: file.name, receipt: await client.submitOfflineReport(tenant.tenantId, file) });
    } catch (err) {
      const detail = err instanceof ApiError ? (err.detail ?? null) : null;
      if (err instanceof ApiError && err.status === 403) {
        const reason = offlineRefusals.find((r) => r === err.code) ?? null;
        setOutcome({ kind: 'refused', file: file.name, reason, detail });
      } else if (err instanceof ApiError && err.status === 409) {
        setOutcome({ kind: 'conflict', file: file.name, detail });
      } else {
        setOutcome({ kind: 'invalid', file: file.name, fields: err instanceof ApiError ? Object.entries(err.errors ?? {}) : [], detail });
      }
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <header className="page-header">
        <h1>{t('offline.title')}</h1>
        <p className="lead">{t('offline.lead')}</p>
      </header>

      <section className="panel" aria-labelledby="offline-upload">
        <div>
          <h2 id="offline-upload">{t('offline.upload')}</h2>
          <p className="hint">{t('offline.uploadLead')}</p>
        </div>
        <label className="field">
          <span>{t('offline.file')}</span>
          <input type="file" accept="application/json,.json" disabled={busy} onChange={(e) => void upload(e)} />
        </label>
        {busy && <p className="hint">{t('offline.checking')}</p>}
        {outcome?.kind === 'stored' && (
          <div className="hint" role="status">
            <p>
              {t(outcome.receipt.validation === 'accepted' ? 'offline.accepted' : 'offline.quarantined')
                .replace('{file}', outcome.file)
                .replace('{time}', formatDateTime(new Date(outcome.receipt.receivedAt)))}
            </p>
            {outcome.receipt.validationReasons.length > 0 && (
              <ul className="change-list">
                {outcome.receipt.validationReasons.map((r) => (
                  <li key={r}>{t(`observations.reason.${r}` as MessageKey)}</li>
                ))}
              </ul>
            )}
            <p>
              <span className="mono">{outcome.receipt.eventId}</span> ·{' '}
              <Link href={`/evidence/${outcome.receipt.evidenceId}`}>{t('offline.openEvidence')}</Link>
            </p>
          </div>
        )}
        {outcome?.kind === 'refused' && (
          <p className="notice" role="alert">
            {t('offline.refused').replace('{file}', outcome.file)}{' '}
            {outcome.reason ? t(`offline.refusal.${outcome.reason}` as MessageKey) : (outcome.detail ?? t('products.actionFailed'))}
          </p>
        )}
        {outcome?.kind === 'conflict' && (
          <p className="notice" role="alert">
            {t('offline.conflict').replace('{file}', outcome.file)}
          </p>
        )}
        {outcome?.kind === 'invalid' && (
          <div className="notice" role="alert">
            <p>{t('offline.invalid').replace('{file}', outcome.file)}</p>
            {outcome.fields.length > 0 ? (
              <ul className="field-errors">
                {outcome.fields.map(([f, m]) => (
                  <li key={f}>
                    <span className="mono">{f}</span>: {m.join(' ')}
                  </li>
                ))}
              </ul>
            ) : (
              outcome.detail && <p>{outcome.detail}</p>
            )}
          </div>
        )}
        <ul className="change-list">
          <li>{t('offline.proves')}</li>
          <li>{t('offline.policyHint')}</li>
        </ul>
      </section>
    </>
  );
}
