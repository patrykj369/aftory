// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState, type ReactNode } from 'react';
import type { Me, Membership } from '../api/identity';
import { GuidePanel, GuideToggle } from '../guide/GuidePanel';
import { useGuide } from '../guide/GuideProvider';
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

// Groups follow the work (docs/11 "Ekrany i hierarchia", docs/63 §8): what is shipped and where it runs, what is
// vulnerable, what to do about it, whom to tell, where the data comes from, and the organisation. At most six entries a
// group: a longer one is as hard to search as no groups at all. What belongs to the person or the instance is in the
// account menu. Visibility is only a convenience: the API enforces every role.
const groups: Group[] = [
  {
    sections: [
      { key: 'nav.overview', href: '/' },
      { key: 'nav.questions', href: '/questions' },
    ],
  },
  {
    key: 'nav.group.estate',
    sections: [
      { key: 'nav.products', href: '/products', prefixes: ['/products/', '/releases/'] },
      { key: 'nav.installations', href: '/installations', prefixes: ['/installations/', '/customers/'] },
      { key: 'nav.fleet', href: '/fleet', prefixes: ['/fleet/'] },
    ],
  },
  {
    key: 'nav.group.vulnerabilities',
    sections: [
      { key: 'nav.vulnerabilities', href: '/vulnerabilities', prefixes: ['/evidence/'] },
      { key: 'nav.securityAlerts', href: '/security-alerts', prefixes: ['/security-alerts/'] },
      { key: 'nav.monitoring', href: '/vulnerability-monitoring' },
      { key: 'nav.exploitData', href: '/exploit-data' },
    ],
  },
  {
    key: 'nav.group.planning',
    sections: [
      { key: 'nav.planner', href: '/planner' },
      { key: 'nav.campaigns', href: '/campaigns', prefixes: ['/campaigns/'] },
    ],
  },
  {
    key: 'nav.group.communication',
    sections: [
      { key: 'nav.customerNotices', href: '/customer-notices', prefixes: ['/customer-notices/'] },
      { key: 'nav.publicAdvisories', href: '/public-advisories', prefixes: ['/public-advisories/'] },
      { key: 'nav.reports', href: '/vulnerability-reports', prefixes: ['/vulnerability-reports/'], visible: admins },
      { key: 'nav.cra', href: '/cra', prefixes: ['/cra/'] },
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
      { key: 'nav.ai', href: '/administration/ai', visible: (t) => hasAnyRole(t, 'administrator') },
      { key: 'nav.alertRules', href: '/administration/alert-rules', visible: admins },
      { key: 'nav.audit', href: '/administration/audit', visible: admins },
      { key: 'nav.apiTokens', href: '/api-tokens' },
    ],
  },
];

const accountLinks: Section[] = [
  { key: 'nav.myAlerts', href: '/account/alerts' },
  { key: 'nav.license', href: '/administration/license', visible: (t) => hasAnyRole(t, 'administrator') },
  { key: 'nav.about', href: '/about' },
];

const isAt = (path: string, { href, prefixes }: Section) => path === href || (prefixes ?? []).some((p) => path.startsWith(p));

/** The group the page belongs to is the only one open when you arrive there; the rest wait behind their names. */
const groupsAt = (path: string) => groups.flatMap((g) => (g.key && g.sections.some((s) => isAt(path, s)) ? [g.key] : []));

function NavLink({ section, path }: { section: Section; path: string }) {
  const { t } = useI18n();
  const current = isAt(path, section);
  return (
    <li>
      <Link
        className={`nav-item${current ? ' is-current' : ''}`}
        href={section.href}
        aria-current={path === section.href ? 'page' : current ? 'location' : undefined}
      >
        {t(section.key)}
      </Link>
    </li>
  );
}

/** Up to two letters for the avatar: first letters of the first two words, or the first two characters. */
export const initials = (name: string) => {
  const words = name
    .trim()
    .split(/[\s@._-]+/)
    .filter(Boolean);
  const letters =
    words.length > 1
      ? words
          .slice(0, 2)
          .map((w) => w.charAt(0))
          .join('')
      : name.trim().slice(0, 2);
  return letters.toUpperCase();
};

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
  const guided = useGuide()?.open ?? false;
  const [signingOut, setSigningOut] = useState(false);
  // On a phone the navigation and the account controls fold behind one button; any navigation closes it again.
  const [menuOpen, setMenuOpen] = useState(false);
  const [openedAt, setOpenedAt] = useState(path);
  const [openGroups, setOpenGroups] = useState(() => groupsAt(path));
  const toggle = useRef<HTMLButtonElement>(null);
  // Account menu: name, language and sign-out behind the avatar; Escape or a click elsewhere closes it.
  const [accountOpen, setAccountOpen] = useState(false);
  if (openedAt !== path) {
    setOpenedAt(path);
    setMenuOpen(false);
    setAccountOpen(false);
    setOpenGroups(groupsAt(path));
  }
  const accountButton = useRef<HTMLButtonElement>(null);
  const accountMenu = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!accountOpen) return;
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return;
      setAccountOpen(false);
      accountButton.current?.focus();
    };
    const onPointer = (e: PointerEvent) => {
      const target = e.target as Node;
      if (!accountMenu.current?.contains(target) && !accountButton.current?.contains(target)) setAccountOpen(false);
    };
    window.addEventListener('keydown', onKey);
    window.addEventListener('pointerdown', onPointer);
    return () => {
      window.removeEventListener('keydown', onKey);
      window.removeEventListener('pointerdown', onPointer);
    };
  }, [accountOpen]);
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
    <div className={`shell${menuOpen ? ' is-menu-open' : ''}${guided ? ' is-guided' : ''}`}>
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
            const { key } = g;
            const visible = g.sections.filter((s) => !s.visible || s.visible(tenant));
            if (visible.length === 0) return null;
            const links = visible.map((s) => <NavLink key={s.key} section={s} path={path} />);
            // One entry needs no group around it: a name to open would only add a click.
            if (!key || visible.length === 1) {
              return (
                <ul key={key ?? 'home'} className="nav-list">
                  {links}
                </ul>
              );
            }
            const open = openGroups.includes(key);
            const holdsCurrent = !open && visible.some((s) => isAt(path, s));
            return (
              <div key={key} className="nav-group">
                <h2 className="nav-group__head">
                  <button
                    id={`nav-group-${i}`}
                    type="button"
                    className={`nav-group__toggle${holdsCurrent ? ' is-current' : ''}`}
                    aria-expanded={open}
                    aria-controls={`nav-list-${i}`}
                    aria-current={holdsCurrent ? 'true' : undefined}
                    onClick={() => setOpenGroups((now) => (open ? now.filter((k) => k !== key) : [...now, key]))}
                  >
                    {t(key)}
                    <span className="nav-group__chevron" aria-hidden="true" />
                  </button>
                </h2>
                <ul id={`nav-list-${i}`} className="nav-list nav-list--group" aria-labelledby={`nav-group-${i}`} hidden={!open}>
                  {links}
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
          </div>
          <div className="topbar__group">
            <GuideToggle />
            <div className="account">
              <button
                ref={accountButton}
                type="button"
                className="account__button"
                aria-label={`${t('topbar.signedInAs')} ${userLabel}`}
                aria-expanded={accountOpen}
                aria-controls="account-menu"
                onClick={() => setAccountOpen((o) => !o)}
              >
                <span className="account__avatar" aria-hidden="true">
                  {initials(userLabel)}
                </span>
                <span className="account__name">{userLabel}</span>
                <span className="account__chevron" aria-hidden="true" />
              </button>
              {accountOpen && (
                <div id="account-menu" ref={accountMenu} className="account__menu">
                  <p className="account__who">
                    <span className="account__label">{t('topbar.signedInAs')}</span>
                    <span className="account__full">{userLabel}</span>
                    {me.user.email && <span className="account__email">{me.user.email}</span>}
                  </p>
                  <div className="account__row">
                    <span className="account__label">{t('topbar.language')}</span>
                    <div className="lang" role="group" aria-label={t('topbar.language')}>
                      {locales.map((l) => (
                        <button key={l} type="button" className="lang-option" aria-pressed={locale === l} onClick={() => setLocale(l)}>
                          {l.toUpperCase()}
                        </button>
                      ))}
                    </div>
                  </div>
                  <ul className="nav-list account__links" aria-label={t('topbar.accountLinks')}>
                    {accountLinks
                      .filter((s) => !s.visible || s.visible(tenant))
                      .map((s) => (
                        <NavLink key={s.key} section={s} path={path} />
                      ))}
                  </ul>
                  <button
                    type="button"
                    className="account__signout"
                    disabled={signingOut}
                    onClick={() => {
                      setSigningOut(true);
                      onSignOut().finally(() => setSigningOut(false));
                    }}
                  >
                    {t('topbar.signOut')}
                  </button>
                </div>
              )}
            </div>
          </div>
        </header>
        <main id="main" className="main" tabIndex={-1}>
          {children}
        </main>
      </div>
      <GuidePanel />
    </div>
  );
}
