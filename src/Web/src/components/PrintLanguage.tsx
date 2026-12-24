// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { locales, type Locale } from '../i18n/core';
import { useI18n } from '../i18n/I18nProvider';

/** The language of a printed report: the reader's, which need not be the language of the application. */
export function PrintLanguage({ value, onChange }: { value: Locale; onChange: (language: Locale) => void }) {
  const { t } = useI18n();
  return (
    <div className="print-language">
      <span className="hint">{t('reports.printLanguage')}</span>
      <div className="segmented" role="group" aria-label={t('reports.printLanguage')}>
        {locales.map((l) => (
          <button key={l} type="button" className="segmented__option" aria-pressed={value === l} onClick={() => onChange(l)}>
            {t(`reports.language.${l}`)}
          </button>
        ))}
      </div>
    </div>
  );
}
