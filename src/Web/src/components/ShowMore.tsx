// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState, type ReactNode } from 'react';
import { useI18n } from '../i18n/I18nProvider';

/** Rows shown at once: a phone puts each row on a card, so half as many fill the screen. */
export const pageSize = () => (window.matchMedia?.('(max-width: 760px)').matches ? 10 : 20);

/**
 * The first rows of a list the screen already holds in full, and the button for the next ones (PSCP-173, docs/63 §18).
 * Another filter or order, told by <c>key</c>, starts from the top again.
 */
export function useShown<T>(rows: readonly T[], key: string): { shown: readonly T[]; more: ReactNode } {
  const { t } = useI18n();
  const [step] = useState(pageSize);
  const [asked, setAsked] = useState({ key, count: step });
  const count = asked.key === key ? asked.count : step;
  return {
    shown: rows.slice(0, count),
    more: rows.length > count && (
      <div className="show-more">
        <button type="button" className="button-secondary" onClick={() => setAsked({ key, count: count + step })}>
          {t('dash.more')}
        </button>
        <span className="hint" role="status">
          {t('list.shown').replace('{shown}', String(count)).replace('{all}', String(rows.length))}
        </span>
      </div>
    ),
  };
}
