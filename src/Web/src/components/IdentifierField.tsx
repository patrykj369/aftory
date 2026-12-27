// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useI18n } from '../i18n/I18nProvider';
import { identifierPattern } from './identifier';

/** An identifier, filled in from the name until the person types their own (null: not typed yet). */
export function IdentifierField({
  label,
  suggested,
  typed,
  onChange,
}: {
  label: string;
  suggested: string;
  typed: string | null;
  onChange: (typed: string) => void;
}) {
  const { t } = useI18n();
  return (
    <label className="field">
      <span>{label}</span>
      <input
        className="mono"
        value={typed ?? suggested}
        onChange={(e) => onChange(e.target.value)}
        maxLength={128}
        pattern={identifierPattern}
        title={t('products.externalIdHint')}
        autoComplete="off"
        spellCheck={false}
        required
      />
      <span className="hint">{t('add.identifierHint')}</span>
    </label>
  );
}
