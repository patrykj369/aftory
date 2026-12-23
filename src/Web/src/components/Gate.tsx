// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { ReactNode } from 'react';
import { locales, useI18n } from '../i18n/core';
import { AfiFigure, Wordmark } from './Brand';

/** Logo and language, on pages outside the application frame. */
export function GateTop() {
  const { t, locale, setLocale } = useI18n();
  return (
    <div className="gate__top">
      <Wordmark />
      <div className="lang" role="group" aria-label={t('topbar.language')}>
        {locales.map((l) => (
          <button key={l} type="button" className="lang-option" aria-pressed={locale === l} onClick={() => setLocale(l)}>
            {l.toUpperCase()}
          </button>
        ))}
      </div>
    </div>
  );
}

/** Full-page card used before there is a session: sign-in, session errors, invitation acceptance; wide for a form (PSCP-099). */
export function Gate({ title, children, wide = false }: { title: string; children: ReactNode; wide?: boolean }) {
  return (
    <div className="gate">
      <GateTop />
      <main id="main" className={wide ? 'gate__card gate__card--wide' : 'gate__card'}>
        {!wide && (
          <span className="gate__afi">
            <AfiFigure />
          </span>
        )}
        <h1>{title}</h1>
        {children}
      </main>
    </div>
  );
}
