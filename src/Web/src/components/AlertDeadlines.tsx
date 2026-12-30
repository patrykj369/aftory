// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// When an alert has to be acknowledged, assessed and closed (PSCP-148, docs/102). Times and states come from the server.
import type { AlertDeadline, SecurityAlert } from '../api/alerts';
import { useI18n } from '../i18n/I18nProvider';
import type { MessageKey } from '../i18n/messages';

const tag: Record<AlertDeadline['state'], string> = { on_time: 'tag--info', near: 'tag--review', missed: 'tag--affected', done: 'tag--verified' };

/** The deadline that matters now: the first one missed, or else the next one to come. */
export function nextDeadline(alert: Pick<SecurityAlert, 'deadlines'>): AlertDeadline | undefined {
  const waiting = alert.deadlines.filter((d) => d.state !== 'done');
  return waiting.find((d) => d.state === 'missed') ?? waiting[0];
}

/** One line for a list: what is due and when, with a colour only when it is close or past. */
export function DeadlineNote({ alert }: { alert: Pick<SecurityAlert, 'deadlines'> }) {
  const { t, formatDateTime } = useI18n();
  const next = nextDeadline(alert);
  if (!next) return <>—</>;
  return (
    <>
      <time dateTime={next.dueAt}>{formatDateTime(new Date(next.dueAt))}</time>
      <span className="hint block">{t(`deadlines.${next.step}` as MessageKey)}</span>
      {(next.state === 'missed' || next.state === 'near') && (
        <span className={next.state === 'missed' ? 'late' : `tag tag--flush ${tag[next.state]}`}>{t(`deadlines.state.${next.state}`)}</span>
      )}
    </>
  );
}

/** All steps of one alert side by side, in the order they happen. */
export function DeadlineTrack({ deadlines }: { deadlines: AlertDeadline[] }) {
  const { t, formatDateTime } = useI18n();
  return (
    <ol className="deadlines" aria-label={t('deadlines.title')}>
      {deadlines.map((d) => (
        <li key={d.step} className={`deadlines__step deadlines__step--${d.state}`}>
          <strong>{t(`deadlines.${d.step}` as MessageKey)}</strong>
          <time dateTime={d.dueAt}>{t('deadlines.by').replace('{time}', formatDateTime(new Date(d.dueAt)))}</time>
          <span className={`tag tag--flush ${tag[d.state]}`}>{t(`deadlines.state.${d.state}` as MessageKey)}</span>
        </li>
      ))}
    </ol>
  );
}
