// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { locales, type Locale } from '../i18n/core';
import { useI18n } from '../i18n/I18nProvider';

/** The language of a printed report: the reader's, which need not be the language of the application. */
export function PrintLanguage({ value, onChange, label }: { value: Locale; onChange: (language: Locale) => void; label?: string }) {
  const { t } = useI18n();
  const name = label ?? t('reports.printLanguage');
  return (
    <div className="print-language">
      <span className="hint">{name}</span>
      <div className="segmented" role="group" aria-label={name}>
        {locales.map((l) => (
          <button key={l} type="button" className="segmented__option" aria-pressed={value === l} onClick={() => onChange(l)}>
            {t(`reports.language.${l}`)}
          </button>
        ))}
      </div>
    </div>
  );
}
