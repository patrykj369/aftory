// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import * as reportsApi from '../api/reports';
import { reportFormats, type CampaignReport, type ReportFormat } from '../api/reports';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { hasAnyRole } from '../session/SessionProvider';
import { campaignStatusTag } from './Campaigns';

export type ReportsClient = Pick<typeof reportsApi, 'listReports' | 'createReport' | 'downloadReport'>;

/** Taking customer data out of the platform is limited to the roles that work the campaign (T-SEC-04). */
export const canExport = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');

/**
 * Reports of a campaign (FR-065): each one freezes what the evidence showed at one moment, with the policy revision
 * and a SHA-256 of the stored document. CSV, HTML and JSON of one report are rendered from the same bytes.
 */
export function ReportsPanel({ tenant, campaignId, client = reportsApi }: { tenant: Membership; campaignId: string; client?: ReportsClient }) {
  const { t, formatDateTime } = useI18n();
  const [items, setItems] = useState<CampaignReport[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState<MessageKey | null>(null);
  const mayExport = canExport(tenant);

  useEffect(() => {
    const controller = new AbortController();
    client.listReports(tenant.tenantId, campaignId, controller.signal).then(
      (r) => setItems(r.items),
      () => !controller.signal.aborted && setItems([]),
    );
    return () => controller.abort();
  }, [client, tenant.tenantId, campaignId]);

  const create = () => {
    setBusy(true);
    setFailed(null);
    client
      .createReport(tenant.tenantId, campaignId)
      .then(
        (r) => setItems((list) => [r, ...(list ?? [])]),
        () => setFailed('reports.failed'),
      )
      .finally(() => setBusy(false));
  };

  const download = (report: CampaignReport, format: ReportFormat) => {
    setFailed(null);
    client.downloadReport(tenant.tenantId, report, format).catch(() => setFailed('reports.downloadFailed'));
  };

  return (
    <section className="panel" aria-labelledby="campaign-reports">
      <h2 id="campaign-reports">{t('reports.title')}</h2>
      <p className="hint">{t('reports.lead')}</p>
      {mayExport && (
        <div className="report-actions">
          <button type="button" className="button-primary" onClick={create} disabled={busy}>
            {t(busy ? 'reports.creating' : 'reports.create')}
          </button>
        </div>
      )}
      {!mayExport && <p className="hint">{t('reports.viewerHint')}</p>}
      {failed && (
        <p className="notice" role="alert">
          {t(failed)}
        </p>
      )}
      {items && items.length === 0 && <p className="hint">{t('reports.none')}</p>}
      {items && items.length > 0 && (
        <ul className="catalog">
          {items.map((r) => (
            <li key={r.id} className="catalog__item">
              <span className="catalog__head">
                <time dateTime={r.createdAt}>{formatDateTime(new Date(r.createdAt))}</time>
                <span className={campaignStatusTag(r.campaignStatus)}>{t(`campaign.status.${r.campaignStatus}` as MessageKey)}</span>
              </span>
              <span className="observation__sub">
                {t('reports.basis')
                  .replace('{count}', String(r.installations))
                  .replace('{evaluated}', formatDateTime(new Date(r.evaluatedAt)))
                  .replace('{policy}', String(r.policyRevision))
                  .replace('{scope}', String(r.scopeRevision))}
              </span>
              <span className="observation__sub">
                SHA-256 <span className="mono" title={r.sha256}>{r.sha256.slice(0, 16)}…</span>
              </span>
              {mayExport && (
                <span className="report-formats" role="group" aria-label={t('reports.download')}>
                  {reportFormats.map((f) => (
                    <button key={f} type="button" className="button-quiet" onClick={() => download(r, f)}>
                      {t(`reports.format.${f}` as MessageKey)}
                    </button>
                  ))}
                </span>
              )}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
