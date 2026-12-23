// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { ReactNode } from 'react';
import { AfiFigure, Wordmark } from '../components/Brand';
import { useI18n } from '../i18n/I18nProvider';
import { locales } from '../i18n/messages';

/** Full-page card used before there is a session: sign-in, session errors, invitation acceptance; wide for a form (PSCP-099). */
export function Gate({ title, children, wide = false }: { title: string; children: ReactNode; wide?: boolean }) {
  const { t, locale, setLocale } = useI18n();
  return (
    <div className="gate">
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

export function SignIn({ failed, onSignIn }: { failed: boolean; onSignIn: () => void }) {
  const { t } = useI18n();
  return (
    <Gate title={t('signin.title')}>
      <p className="lead">{t('signin.body')}</p>
      {failed && (
        <p className="notice" role="alert">
          {t('signin.failed')}
        </p>
      )}
      <button type="button" className="button-primary" onClick={onSignIn}>
        {t('signin.button')}
      </button>
    </Gate>
  );
}

export function SessionProblem({ onRetry }: { onRetry: () => void }) {
  const { t } = useI18n();
  return (
    <Gate title="Aftory">
      <p className="notice" role="alert">
        {t('session.error')}
      </p>
      <button type="button" className="button-secondary" onClick={onRetry}>
        {t('session.retry')}
      </button>
    </Gate>
  );
}

export function NoOrganisation() {
  const { t } = useI18n();
  return (
    <section className="empty" aria-labelledby="noorg-title">
      <span className="empty__afi">
        <AfiFigure />
      </span>
      <div>
        <h1 id="noorg-title" className="h2">
          {t('noorg.title')}
        </h1>
        <p>{t('noorg.body')}</p>
      </div>
    </section>
  );
}
