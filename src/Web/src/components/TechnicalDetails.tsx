// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { ReactNode } from 'react';
import { useI18n } from '../i18n/I18nProvider';

/** Hashes, revisions and rule versions: what an auditor asks for and nobody else, folded under one name everywhere (docs/98 §2). */
export function TechnicalDetails({ items }: { items: { label: string; value: ReactNode }[] }) {
  const { t } = useI18n();
  return (
    <details className="details">
      <summary>{t('details.technical')}</summary>
      <dl className="facts">
        {items.map((i) => (
          <div key={i.label}>
            <dt>{i.label}</dt>
            <dd>{i.value}</dd>
          </div>
        ))}
      </dl>
    </details>
  );
}
