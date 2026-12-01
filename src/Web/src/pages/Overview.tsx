// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useCallback, useEffect, useState } from 'react';
import { fetchSystemInfo, type SystemInfo } from '../api/system';
import { AfiFigure } from '../components/Brand';
import { useI18n } from '../i18n/I18nProvider';

type ApiState =
  | { kind: 'checking' }
  | { kind: 'connected'; info: SystemInfo; checkedAt: Date }
  | { kind: 'unavailable'; checkedAt: Date };

export function Overview({ loadInfo = fetchSystemInfo }: { loadInfo?: typeof fetchSystemInfo }) {
  const { t, formatDateTime } = useI18n();
  const [state, setState] = useState<ApiState>({ kind: 'checking' });
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    const controller = new AbortController();
    loadInfo(controller.signal)
      .then((info) => setState({ kind: 'connected', info, checkedAt: new Date() }))
      .catch(() => {
        if (!controller.signal.aborted) setState({ kind: 'unavailable', checkedAt: new Date() });
      });
    return () => controller.abort();
  }, [loadInfo, attempt]);

  const retry = useCallback(() => {
    setState({ kind: 'checking' });
    setAttempt((n) => n + 1);
  }, []);

  return (
    <>
      <header className="page-header">
        <h1>{t('overview.title')}</h1>
        <p className="lead">{t('overview.lead')}</p>
      </header>

      <section className="panel" aria-labelledby="status-title" aria-busy={state.kind === 'checking'}>
        <h2 id="status-title">{t('status.title')}</h2>
        <dl className="facts">
          <div>
            <dt>{t('status.api')}</dt>
            <dd>
              {state.kind === 'checking' && <span className="status status-unknown">{t('status.checking')}</span>}
              {state.kind === 'connected' && <span className="status status-ok">{t('status.connected')}</span>}
              {state.kind === 'unavailable' && (
                <span className="status status-review">{t('status.unavailable')}</span>
              )}
            </dd>
          </div>
          {state.kind === 'connected' && (
            <div>
              <dt>{t('status.version')}</dt>
              <dd className="mono">
                {state.info.version} · {state.info.apiVersion}
              </dd>
            </div>
          )}
          {state.kind !== 'checking' && (
            <div>
              <dt>{t('status.checkedAt')}</dt>
              <dd>
                <time dateTime={state.checkedAt.toISOString()}>{formatDateTime(state.checkedAt)}</time>
              </dd>
            </div>
          )}
        </dl>
        {state.kind === 'unavailable' && (
          <div className="panel-footer">
            <p className="hint">{t('status.unavailableHint')}</p>
            <button type="button" className="button-secondary" onClick={retry}>
              {t('status.retry')}
            </button>
          </div>
        )}
      </section>

      <section className="empty" aria-labelledby="empty-title">
        <span className="empty__afi">
          <AfiFigure />
        </span>
        <div>
          <h2 id="empty-title">{t('empty.title')}</h2>
          <p>{t('empty.body')}</p>
        </div>
      </section>
    </>
  );
}
