// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import type { Membership } from '../api/identity';
import * as reportsApi from '../api/reports';
import { reportFormats, type CampaignReport, type ReportFormat } from '../api/reports';
import { questionHref } from '../api/questions';
import { summaryHref } from '../api/reporting';
import { PrintLanguage } from '../components/PrintLanguage';
import type { Locale } from '../i18n/core';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { campaignStatusTag } from './Campaigns';

export type ReportsClient = Pick<typeof reportsApi, 'listReports' | 'createReport' | 'downloadReport'>;

/** Making a report freezes a snapshot, so it is for the roles that work the campaign. Every member may download one (docs/47 §6). */
export const canCreateReports = (tenant: Membership) => hasAnyRole(tenant, 'administrator', 'security-manager', 'operator');

/**
 * Reports of a campaign (FR-065): each one freezes what the evidence showed at one moment, with the policy revision
 * and a SHA-256 of the stored document. CSV, HTML and JSON of one report are rendered from the same bytes.
 */
export function ReportsPanel({ tenant, campaignId, client = reportsApi }: { tenant: Membership; campaignId: string; client?: ReportsClient }) {
  const { t, locale, formatDateTime } = useI18n();
  const [printed, setPrinted] = useState<Locale | null>(null);
  const language = printed ?? locale;
  const [items, setItems] = useState<CampaignReport[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState<MessageKey | null>(null);
  const mayCreate = canCreateReports(tenant);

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
    client.downloadReport(tenant.tenantId, report, format, language).catch(() => setFailed('reports.downloadFailed'));
  };

  return (
    <section className="panel" aria-labelledby="campaign-reports">
      <h2 id="campaign-reports">{t('reports.title')}</h2>
      <p className="hint">{t('reports.lead')}</p>
      {mayCreate && (
        <div className="report-actions">
          <button type="button" className="button-primary" onClick={create} disabled={busy}>
            {t(busy ? 'reports.creating' : 'reports.create')}
          </button>
        </div>
      )}
      {!mayCreate && <p className="hint">{t('reports.viewerHint')}</p>}
      {failed && (
        <p className="notice" role="alert">
          {t(failed)}
        </p>
      )}
      {items && items.length === 0 && <p className="hint">{t('reports.none')}</p>}
      {items && items.length > 0 && <PrintLanguage value={language} onChange={setPrinted} />}
      {items && items.length > 0 && (
        <ul className="catalog">
          {items.map((r) => (
            <li key={r.id} className="catalog__item">
              <span className="catalog__head">
                <time dateTime={r.createdAt}>{formatDateTime(new Date(r.createdAt))}</time>
                <span className={`${campaignStatusTag(r.campaignStatus)} tag--flush`}>{t(`campaign.status.${r.campaignStatus}` as MessageKey)}</span>
              </span>
              <span className="observation__sub">
                {t('reports.basis')
                  .replace('{count}', String(r.installations))
                  .replace('{evaluated}', formatDateTime(new Date(r.evaluatedAt)))
                  .replace('{policy}', String(r.policyRevision))
                  .replace('{scope}', String(r.scopeRevision))}
              </span>
              <span className="observation__sub">
                SHA-256{' '}
                <span className="mono" title={r.sha256}>
                  {r.sha256.slice(0, 16)}…
                </span>
              </span>
              <span className="report-formats" role="group" aria-label={t('reports.download')}>
                {reportFormats.map((f) => (
                  <button key={f} type="button" className="button-quiet" onClick={() => download(r, f)}>
                    {t(`reports.format.${f}` as MessageKey)}
                  </button>
                ))}
                <Link href={summaryHref({ subject: 'campaign_report', reportId: r.id })}>{t('summary.link')}</Link>
                <Link href={questionHref('report_review', { reportKind: 'campaign_report', reportId: r.id })}>{t('questions.linkReport')}</Link>
              </span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
