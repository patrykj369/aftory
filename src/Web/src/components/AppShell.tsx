// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState, type ReactNode } from 'react';
import type { Me, Membership } from '../api/identity';
import { useI18n } from '../i18n/I18nProvider';
import { locales, type MessageKey } from '../i18n/messages';
import { Link } from '../router';
import { hasAnyRole } from '../session/SessionProvider';
import { Wordmark } from './Brand';

interface Section {
  key: MessageKey;
  href: string;
  /** Deeper pages that belong to the section, such as a product's releases. */
  prefixes?: string[];
  visible?: (tenant: Membership | null) => boolean;
}

interface Group {
  /** No label for the first group: the overview stands on its own. */
  key?: MessageKey;
  sections: Section[];
}

const admins = (t: Membership | null) => hasAnyRole(t, 'administrator', 'security-manager');

// Groups follow the work (docs/11 "Ekrany i hierarchia", PSCP-071): what is shipped and where it runs, what to do about
// vulnerabilities, where the data comes from, and the organisation. Visibility is only a convenience: the API enforces
// every role.
const groups: Group[] = [
  { sections: [{ key: 'nav.overview', href: '/' }] },
  {
    key: 'nav.group.estate',
    sections: [
      { key: 'nav.products', href: '/products', prefixes: ['/products/', '/releases/'] },
      { key: 'nav.installations', href: '/installations', prefixes: ['/installations/', '/customers/'] },
      { key: 'nav.fleet', href: '/fleet', prefixes: ['/fleet/'] },
    ],
  },
  {
    key: 'nav.group.security',
    sections: [
      { key: 'nav.vulnerabilities', href: '/vulnerabilities', prefixes: ['/evidence/'] },
      { key: 'nav.planner', href: '/planner' },
      { key: 'nav.campaigns', href: '/campaigns', prefixes: ['/campaigns/'] },
      { key: 'nav.cra', href: '/cra', prefixes: ['/cra/'] },
      { key: 'nav.exploitData', href: '/exploit-data' },
    ],
  },
  {
    key: 'nav.group.sources',
    sections: [
      { key: 'nav.integrations', href: '/integrations', prefixes: ['/integrations/'], visible: admins },
      { key: 'nav.offlineReports', href: '/offline-reports', visible: (t) => hasAnyRole(t, 'administrator', 'security-manager', 'operator') },
    ],
  },
  {
    key: 'nav.group.organisation',
    sections: [
      { key: 'nav.members', href: '/administration/members', visible: admins },
      { key: 'nav.notifications', href: '/administration/notifications', visible: (t) => hasAnyRole(t, 'administrator') },
      { key: 'nav.audit', href: '/administration/audit', visible: admins },
      { key: 'nav.apiTokens', href: '/api-tokens' },
      { key: 'nav.about', href: '/about' },
    ],
  },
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
  // On a phone the navigation and the account controls fold behind one button; any navigation closes it again.
  const [menuOpen, setMenuOpen] = useState(false);
  const [openedAt, setOpenedAt] = useState(path);
  const toggle = useRef<HTMLButtonElement>(null);
  if (openedAt !== path) {
    setOpenedAt(path);
    setMenuOpen(false);
  }
  useEffect(() => {
    if (!menuOpen) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      setMenuOpen(false);
      toggle.current?.focus();
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [menuOpen]);
  const userLabel = me.user.displayName ?? me.user.email ?? me.user.id;

  return (
    <div className={`shell${menuOpen ? ' is-menu-open' : ''}`}>
      <a className="skip-link" href="#main">
        {t('app.skip')}
      </a>
      <aside className="sidebar">
        <div className="sidebar__head">
          <Link className="brand" href="/">
            <Wordmark />
          </Link>
          <button ref={toggle} type="button" className="menu-toggle" aria-expanded={menuOpen} aria-controls="app-menu" onClick={() => setMenuOpen((o) => !o)}>
            <span className="menu-toggle__icon" aria-hidden="true" />
            {t(menuOpen ? 'nav.close' : 'nav.menu')}
          </button>
        </div>
        <nav id="app-menu" className="sidebar__nav" aria-label={t('nav.label')}>
          {groups.map((g, i) => {
            const visible = g.sections.filter((s) => !s.visible || s.visible(tenant));
            if (visible.length === 0) return null;
            const labelId = g.key ? `nav-group-${i}` : undefined;
            return (
              <div key={g.key ?? 'home'} className="nav-group">
                {g.key && (
                  <h2 id={labelId} className="nav-group__label">
                    {t(g.key)}
                  </h2>
                )}
                <ul className="nav-list" aria-labelledby={labelId}>
                  {visible.map(({ key, href, prefixes }) => {
                    const current = path === href || (prefixes ?? []).some((p) => path.startsWith(p));
                    return (
                      <li key={key}>
                        <Link
                          className={`nav-item${current ? ' is-current' : ''}`}
                          href={href}
                          aria-current={path === href ? 'page' : current ? 'location' : undefined}
                        >
                          {t(key)}
                        </Link>
                      </li>
                    );
                  })}
                </ul>
              </div>
            );
          })}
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
