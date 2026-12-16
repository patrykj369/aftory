// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useState, type ReactNode } from 'react';
import type { Me, Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import { locales, type MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { Wordmark } from './Brand';

interface Section {
  key: MessageKey;
  href?: string;
  /** Deeper pages that belong to the section, such as a product's releases. */
  prefixes?: string[];
  visible?: (tenant: Membership | null) => boolean;
}

// Section order follows docs/11 "Ekrany i hierarchia". Sections without an implementation stay
// visible but disabled, so the structure is honest about what exists today. Visibility is only a
// convenience: the API enforces every role.
const sections: Section[] = [
  { key: 'nav.overview', href: '/' },
  { key: 'nav.products', href: '/products', prefixes: ['/products/', '/releases/'] },
  { key: 'nav.installations', href: '/installations', prefixes: ['/installations/', '/customers/'] },
  { key: 'nav.fleet', href: '/fleet', prefixes: ['/fleet/'] },
  { key: 'nav.vulnerabilities', href: '/vulnerabilities', prefixes: ['/evidence/'] },
  { key: 'nav.evidence' },
  { key: 'nav.planner', href: '/planner' },
  { key: 'nav.campaigns', href: '/campaigns', prefixes: ['/campaigns/'] },
  { key: 'nav.cra', href: '/cra', prefixes: ['/cra/'] },
  { key: 'nav.exploitData', href: '/exploit-data' },
  {
    key: 'nav.integrations',
    href: '/integrations',
    prefixes: ['/integrations/'],
    visible: (t) => hasAnyRole(t, 'administrator', 'security-manager'),
  },
  {
    key: 'nav.offlineReports',
    href: '/offline-reports',
    visible: (t) => hasAnyRole(t, 'administrator', 'security-manager', 'operator'),
  },
  {
    key: 'nav.members',
    href: '/administration/members',
    visible: (t) => hasAnyRole(t, 'administrator', 'security-manager'),
  },
  {
    key: 'nav.notifications',
    href: '/administration/notifications',
    visible: (t) => hasAnyRole(t, 'administrator'),
  },
  {
    key: 'nav.audit',
    href: '/administration/audit',
    visible: (t) => hasAnyRole(t, 'administrator', 'security-manager'),
  },
  { key: 'nav.apiTokens', href: '/api-tokens' },
  { key: 'nav.about', href: '/about' },
];

export function AppShell({
  children,
  path,
  me,
  tenant,
  onSelectTenant,
  onSignOut,
}: {
  children: ReactNode;
  path: string;
  me: Me;
  tenant: Membership | null;
  onSelectTenant: (tenantId: string) => void;
  onSignOut: () => Promise<void>;
}) {
  const { t, locale, setLocale } = useI18n();
  const [signingOut, setSigningOut] = useState(false);
  const userLabel = me.user.displayName ?? me.user.email ?? me.user.id;

  return (
    <div className="shell">
      <a className="skip-link" href="#main">
        {t('app.skip')}
      </a>
      <aside className="sidebar">
        <Link className="brand" href="/">
          <Wordmark />
        </Link>
        <nav aria-label={t('nav.label')}>
          <ul className="nav-list">
            {sections
              .filter((s) => !s.visible || s.visible(tenant))
              .map(({ key, href, prefixes }) => {
                const current = path === href || (prefixes ?? []).some((p) => path.startsWith(p));
                return (
                  <li key={key}>
                    {href ? (
                      <Link
                        className={`nav-item${current ? ' is-current' : ''}`}
                        href={href}
                        aria-current={path === href ? 'page' : current ? 'location' : undefined}
                      >
                        {t(key)}
                      </Link>
                    ) : (
                      <span className="nav-item is-disabled" aria-disabled="true" title={t('nav.unavailable')}>
                        {t(key)}
                        <span className="visually-hidden">, {t('nav.unavailable')}</span>
                      </span>
                    )}
                  </li>
                );
              })}
          </ul>
        </nav>
      </aside>
      <div className="workspace">
        <header className="topbar">
          <div className="topbar__group">
            {me.memberships.length > 1 ? (
              <label className="tenant-select">
                <span className="visually-hidden">{t('topbar.organisation')}</span>
                <select value={tenant?.tenantId ?? ''} onChange={(e) => onSelectTenant(e.target.value)}>
                  {me.memberships.map((m) => (
                    <option key={m.tenantId} value={m.tenantId}>
                      {m.name}
                    </option>
                  ))}
                </select>
              </label>
            ) : (
              tenant && <span className="tenant-name">{tenant.name}</span>
            )}
            <span className="environment">{t('topbar.environment')}</span>
          </div>
          <div className="topbar__group">
            <span className="user" title={me.user.email ?? undefined}>
              <span className="visually-hidden">{t('topbar.signedInAs')} </span>
              {userLabel}
            </span>
            <div className="lang" role="group" aria-label={t('topbar.language')}>
              {locales.map((l) => (
                <button key={l} type="button" className="lang-option" aria-pressed={locale === l} onClick={() => setLocale(l)}>
                  {l.toUpperCase()}
                </button>
              ))}
            </div>
            <button
              type="button"
              className="button-quiet"
              disabled={signingOut}
              onClick={() => {
                setSigningOut(true);
                onSignOut().finally(() => setSigningOut(false));
              }}
            >
              {t('topbar.signOut')}
            </button>
          </div>
        </header>
        <main id="main" className="main" tabIndex={-1}>
          {children}
        </main>
      </div>
    </div>
  );
}
