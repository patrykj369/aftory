// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Version and changes (PSCP-081): the running version, the instance's upgrade history and the release notes compiled
// into this build. Items are plain text from CHANGELOG.md, rendered as text.
import { useEffect, useState } from 'react';
import * as systemApi from '../api/system';
import type { ReleaseNotes } from '../api/system';
import { useI18n } from '../i18n/I18nProvider';

/** The newest changes in sight; the rest and older versions open on request. */
const FIRST = 8;

type Load = { kind: 'loading' } | { kind: 'ready'; value: ReleaseNotes } | { kind: 'failed' };

export function About({ client = systemApi }: { client?: Pick<typeof systemApi, 'fetchReleaseNotes'> }) {
  const { t, tn, locale, formatDateTime } = useI18n();
  const [state, setState] = useState<Load>({ kind: 'loading' });

  useEffect(() => {
    const controller = new AbortController();
    client.fetchReleaseNotes(locale, controller.signal).then(
      (value) => setState({ kind: 'ready', value }),
      () => {
        if (!controller.signal.aborted) setState({ kind: 'failed' });
      },
    );
    return () => controller.abort();
  }, [client, locale]);

  return (
    <>
      <header className="page-header">
        <h1>{t('about.title')}</h1>
        <p className="lead">{t('about.lead')}</p>
      </header>
      {state.kind === 'loading' && <p className="hint">{t('about.loading')}</p>}
      {state.kind === 'failed' && (
        <p className="notice" role="alert">
          {t('about.failed')}
        </p>
      )}
      {state.kind === 'ready' && (
        <>
          <section className="panel" aria-labelledby="about-version">
            <h2 id="about-version">{t('about.running')}</h2>
            <dl className="facts">
              <div>
                <dt>{t('about.version')}</dt>
                <dd className="mono">{state.value.version}</dd>
              </div>
              {state.value.revision && (
                <div>
                  <dt>{t('about.revision')}</dt>
                  <dd className="mono">{state.value.revision}</dd>
                </div>
              )}
            </dl>
            {state.value.installed.length > 0 && (
              <>
                <h3>{t('about.history')}</h3>
                <ul className="plain-list">
                  {state.value.installed.map((i) => (
                    <li key={i.version}>
                      <span className="mono">{i.version}</span>
                      <span className="hint">
                        {' '}
                        · {t('about.installedAt')} <time dateTime={i.installedAt}>{formatDateTime(new Date(i.installedAt))}</time>
                      </span>
                    </li>
                  ))}
                </ul>
              </>
            )}
          </section>
          {state.value.releases.map((r, index) => (
            <section key={r.version ?? 'unreleased'} className="panel" aria-labelledby={`release-${r.version ?? 'unreleased'}`}>
              <h2 id={`release-${r.version ?? 'unreleased'}`}>
                {r.version ?? t('about.unreleased')}
                {r.current && <span className="tag tag--info">{t('about.current')}</span>}
                {r.date && (
                  <span className="hint">
                    {' '}
                    · <time dateTime={r.date}>{r.date}</time>
                  </span>
                )}
              </h2>
              {r.version === null && <p className="hint">{t('about.unreleasedHint')}</p>}
              {index === 0 && <Changes items={r.items.slice(0, FIRST)} language={r.language} />}
              {r.items.length > (index === 0 ? FIRST : 0) && (
                <details className="details">
                  <summary>{tn(index === 0 ? 'about.more' : 'about.show', r.items.length - (index === 0 ? FIRST : 0))}</summary>
                  <Changes items={index === 0 ? r.items.slice(FIRST) : r.items} language={r.language} />
                </details>
              )}
            </section>
          ))}
        </>
      )}
    </>
  );
}

/** A question at the start, or what comes before the first colon, says what the change is about, when it is short enough. */
function Changes({ items, language }: { items: string[]; language: string }) {
  return (
    <ul className="change-items" lang={language}>
      {items.map((item) => {
        const [, topic, , , text] = /^([^:?]{1,90}(\?|(?=:)))(: | )(.+)$/s.exec(item) ?? [];
        if (!topic || !text) return <li key={item}>{item}</li>;
        return (
          <li key={item}>
            <strong className="block">{topic}</strong>
            {text.charAt(0).toUpperCase() + text.slice(1)}
          </li>
        );
      })}
    </ul>
  );
}
