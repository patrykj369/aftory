// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import * as packsApi from '../api/evidencePacks';
import { packFormats, type EvidencePack, type PackFormat } from '../api/evidencePacks';
import type { Membership } from '../api/identity';
import { PrintLanguage } from './PrintLanguage';
import type { Locale } from '../i18n/core';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';
import { canCreateReports } from '../pages/CampaignReports';

export type EvidencePacksClient = Pick<typeof packsApi, 'listEvidencePacks' | 'createEvidencePack' | 'downloadEvidencePack'>;

/**
 * Evidence packs of one customer (PSCP-084): what was vulnerable, what was verified, when and by what evidence, with
 * the denominator and every unknown. Creating one freezes a snapshot; every member may download it (docs/47 §6).
 */
export function EvidencePackPanel({ tenant, customerId, client = packsApi }: { tenant: Membership; customerId: string; client?: EvidencePacksClient }) {
  const { t, locale, formatDateTime } = useI18n();
  const [printed, setPrinted] = useState<Locale | null>(null);
  const language = printed ?? locale;
  const [items, setItems] = useState<EvidencePack[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState<MessageKey | null>(null);
  const mayCreate = canCreateReports(tenant);

  useEffect(() => {
    const controller = new AbortController();
    client.listEvidencePacks(tenant.tenantId, customerId, controller.signal).then(setItems, () => !controller.signal.aborted && setItems([]));
    return () => controller.abort();
  }, [client, tenant.tenantId, customerId]);

  const create = () => {
    setBusy(true);
    setFailed(null);
    client
      .createEvidencePack(tenant.tenantId, customerId)
      .then(
        (p) => setItems((list) => [p, ...(list ?? [])]),
        () => setFailed('packs.failed'),
      )
      .finally(() => setBusy(false));
  };

  const download = (pack: EvidencePack, format: PackFormat) => {
    setFailed(null);
    client.downloadEvidencePack(tenant.tenantId, pack, format, language).catch(() => setFailed('reports.downloadFailed'));
  };

  return (
    <section className="panel" aria-labelledby="customer-packs-title">
      <h2 id="customer-packs-title">{t('packs.title')}</h2>
      <p className="hint">{t('packs.lead')}</p>
      {mayCreate && (
        <div className="report-actions">
          <button type="button" className="button-primary" onClick={create} disabled={busy}>
            {t(busy ? 'reports.creating' : 'packs.create')}
          </button>
        </div>
      )}
      {!mayCreate && <p className="hint">{t('packs.viewerHint')}</p>}
      {failed && (
        <p className="notice" role="alert">
          {t(failed)}
        </p>
      )}
      {items && items.length === 0 && <p className="hint">{t('packs.none')}</p>}
      {items && items.length > 0 && <PrintLanguage value={language} onChange={setPrinted} />}
      {items && items.length > 0 && (
        <ul className="catalog">
          {items.map((p) => (
            <li key={p.id} className="catalog__item">
              <span className="catalog__head">
                <time dateTime={p.createdAt}>{formatDateTime(new Date(p.createdAt))}</time>
              </span>
              <span className="observation__sub">
                {t('packs.basis').replace('{installations}', String(p.installations)).replace('{campaigns}', String(p.campaigns))}
              </span>
              <span className="observation__sub">
                SHA-256{' '}
                <span className="mono" title={p.sha256}>
                  {p.sha256.slice(0, 16)}…
                </span>
              </span>
              <span className="report-formats" role="group" aria-label={t('reports.download')}>
                {packFormats.map((f) => (
                  <button key={f} type="button" className="button-quiet" onClick={() => download(p, f)}>
                    {t(`packs.format.${f}` as MessageKey)}
                  </button>
                ))}
              </span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
