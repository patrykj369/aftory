// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useI18n } from '../i18n/I18nProvider';
import { Link } from '../router';

export interface MetricItem {
  /** Stable key and the visible label. */
  key: string;
  label: string;
  value: number;
  /** What the value is out of; shown as "of N" so a count never reads as a share of something unstated. */
  of?: number;
  /** Opens the list behind the count. */
  href?: string;
  /** A non-zero count of this kind needs someone: it gets the affected or review marker. */
  attention?: 'affected' | 'review';
}

/**
 * The one metric card of the design system (docs/11 §Metric card, docs/63 §6): a strip of counts, each with its label,
 * its denominator where there is one, and the time the numbers were computed. Zero reads quieter than a count that
 * needs someone. No percentages and no "secure" score.
 */
export function MetricStrip({ items, asOf, label }: { items: MetricItem[]; asOf?: string; label?: string }) {
  const { t, formatDateTime } = useI18n();
  return (
    <div className="metric-strip">
      <dl className="metric-strip__items" aria-label={label}>
        {items.map((m) => {
          const tone = m.value === 0 ? 'metric--zero' : m.attention ? `metric--${m.attention}` : '';
          return (
            <div key={m.key} className={`metric ${tone}`.trim()}>
              <dt className="metric__label">{m.label}</dt>
              <dd className="metric__value">
                {m.href ? <Link href={m.href}>{m.value}</Link> : m.value}
                {m.of !== undefined && <span className="metric__of">{t('overview.of').replace('{n}', String(m.of))}</span>}
              </dd>
            </div>
          );
        })}
      </dl>
      {asOf && (
        <p className="metric-strip__time">
          <time dateTime={asOf}>{t('overview.evaluatedAt').replace('{time}', formatDateTime(new Date(asOf)))}</time>
        </p>
      )}
    </div>
  );
}
