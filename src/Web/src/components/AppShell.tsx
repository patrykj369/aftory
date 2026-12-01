// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import type { ReactNode } from 'react';
import { useI18n } from '../i18n/I18nProvider';
import { locales, type MessageKey } from '../i18n/messages';
import { Aftermark } from './Aftermark';

// Section order follows docs/11 "Ekrany i hierarchia". Sections without an implementation stay
// visible but disabled, so the structure is honest about what exists today.
const sections: { key: MessageKey; available: boolean }[] = [
  { key: 'nav.overview', available: true },
  { key: 'nav.products', available: false },
  { key: 'nav.installations', available: false },
  { key: 'nav.vulnerabilities', available: false },
  { key: 'nav.evidence', available: false },
  { key: 'nav.planner', available: false },
  { key: 'nav.campaigns', available: false },
  { key: 'nav.integrations', available: false },
  { key: 'nav.administration', available: false },
];

export function AppShell({ children }: { children: ReactNode }) {
  const { t, locale, setLocale } = useI18n();

  return (
    <div className="shell">
      <a className="skip-link" href="#main">
        {t('app.skip')}
      </a>
      <aside className="sidebar">
        <div className="brand">
          <Aftermark />
          <span className="brand-name">aftory</span>
        </div>
        <nav aria-label={t('nav.label')}>
          <ul className="nav-list">
            {sections.map(({ key, available }) => (
              <li key={key}>
                {available ? (
                  <a className="nav-item is-current" href="/" aria-current="page">
                    {t(key)}
                  </a>
                ) : (
                  <span className="nav-item is-disabled" aria-disabled="true" title={t('nav.unavailable')}>
                    {t(key)}
                    <span className="visually-hidden">, {t('nav.unavailable')}</span>
                  </span>
                )}
              </li>
            ))}
          </ul>
        </nav>
      </aside>
      <div className="workspace">
        <header className="topbar">
          <span className="environment">{t('topbar.environment')}</span>
          <div className="lang" role="group" aria-label={t('topbar.language')}>
            {locales.map((l) => (
              <button
                key={l}
                type="button"
                className="lang-option"
                aria-pressed={locale === l}
                onClick={() => setLocale(l)}
              >
                {l.toUpperCase()}
              </button>
            ))}
          </div>
        </header>
        <main id="main" className="main" tabIndex={-1}>
          {children}
        </main>
      </div>
    </div>
  );
}
