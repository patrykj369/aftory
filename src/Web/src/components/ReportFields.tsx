// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { ReportText } from '../api/intake';
import { useI18n } from '../i18n/I18nProvider';

export interface ReportDraft {
  title: string;
  description: string;
  affectedProduct: string;
  affectedVersion: string;
  exploitationClaimed: boolean;
  publicationPlannedOn: string;
  reporterName: string;
  reporterContact: string;
}

export const emptyReport: ReportDraft = {
  title: '',
  description: '',
  affectedProduct: '',
  affectedVersion: '',
  exploitationClaimed: false,
  publicationPlannedOn: '',
  reporterName: '',
  reporterContact: '',
};

export const toReportText = (d: ReportDraft): ReportText => ({
  title: d.title.trim(),
  description: d.description.trim(),
  affectedProduct: d.affectedProduct.trim() || null,
  affectedVersion: d.affectedVersion.trim() || null,
  exploitationClaimed: d.exploitationClaimed,
  publicationPlannedOn: d.publicationPlannedOn || null,
  reporterName: d.reporterName.trim() || null,
  reporterContact: d.reporterContact.trim() || null,
});

/** What a vulnerability report says: the same fields on the public form and when somebody writes an e-mail down (PSCP-099). */
export function ReportFields({ value, onChange }: { value: ReportDraft; onChange: (next: ReportDraft) => void }) {
  const { t } = useI18n();
  const set = <K extends keyof ReportDraft>(key: K, v: ReportDraft[K]) => onChange({ ...value, [key]: v });
  return (
    <>
      <label className="field">
        <span>{t('intake.field.title')}</span>
        <input value={value.title} required maxLength={200} onChange={(e) => set('title', e.target.value)} />
      </label>
      <label className="field">
        <span>{t('intake.field.description')}</span>
        <textarea rows={8} value={value.description} required maxLength={10000} onChange={(e) => set('description', e.target.value)} />
      </label>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('intake.field.product')}</span>
          <input value={value.affectedProduct} maxLength={200} onChange={(e) => set('affectedProduct', e.target.value)} />
        </label>
        <label className="field">
          <span>{t('intake.field.version')}</span>
          <input value={value.affectedVersion} maxLength={100} onChange={(e) => set('affectedVersion', e.target.value)} />
        </label>
      </div>
      <label className="check">
        <input type="checkbox" checked={value.exploitationClaimed} onChange={(e) => set('exploitationClaimed', e.target.checked)} />
        {t('intake.field.exploited')}
      </label>
      <label className="field">
        <span>{t('intake.field.publication')}</span>
        <input type="date" value={value.publicationPlannedOn} onChange={(e) => set('publicationPlannedOn', e.target.value)} />
      </label>
      <div className="form-row form-row--even">
        <label className="field">
          <span>{t('intake.field.name')}</span>
          <input value={value.reporterName} maxLength={200} autoComplete="name" onChange={(e) => set('reporterName', e.target.value)} />
        </label>
        <label className="field">
          <span>{t('intake.field.contact')}</span>
          <input value={value.reporterContact} maxLength={320} autoComplete="email" onChange={(e) => set('reporterContact', e.target.value)} />
        </label>
      </div>
    </>
  );
}
