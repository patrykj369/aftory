// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState, type ReactNode } from 'react';
import type { Me, Membership } from '../api/identity';
import { GuidePanel, GuideToggle } from '../guide/GuidePanel';
import { useGuide } from '../guide/GuideProvider';
import { useI18n } from '../i18n/I18nProvider';
import { locales } from '../i18n/messages';
import type { Waiting } from '../api/reports';
import { inSettings, isWithin, menu, menuGroups, sees, settings, settingsEntry, type MenuEntry } from '../navigation';
import { NavIcon } from './NavIcon';
import { useWaiting } from './useWaiting';
import { Search } from './Search';
import { ThemeButton, ThemeChoice } from './ThemeSwitch';
import { Link } from '../router';
import { Wordmark } from './Brand';
import { Tabs } from './Tabs';

function NavLink({ entry, path, within, waiting }: { entry: MenuEntry; path: string; within: boolean; waiting?: Waiting | null }) {
  const { t } = useI18n();
  return (
    <li>
      <Link
        className={`nav-item${within ? ' is-current' : ''}`}
        href={entry.href}
        aria-current={path === entry.href ? 'page' : within ? 'location' : undefined}
      >
        <NavIcon name={entry.icon} />
        <span className="nav-item__name">{t(entry.key)}</span>{' '}
        {waiting && waiting.count > 0 && (
          <span className={`nav-count${waiting.urgent > 0 ? ' nav-count--urgent' : ''}`}>
            <span aria-hidden="true">{waiting.count > 99 ? '99+' : waiting.count}</span>
            <span className="visually-hidden">
              {t(waiting.urgent > 0 ? 'nav.waitingUrgent' : 'nav.waiting')
                .replace('{n}', String(waiting.count))
                .replace('{urgent}', String(waiting.urgent))}
            </span>
          </span>
        )}
      </Link>
    </li>
  );
}

/** The screens of one subject. Deeper pages name the way back themselves, so the row stands only on the screens it lists. */
function SectionTabs({ entry, path, tenant }: { entry: MenuEntry | undefined; path: string; tenant: Membership | null }) {
  const { t } = useI18n();
  const tabs = (entry?.tabs ?? []).filter((s) => sees(tenant, s));
  if (!entry || tabs.length < 2 || !tabs.some((s) => s.href === path)) return null;
  return <Tabs label={t(entry.key)} items={tabs.map((s) => ({ href: s.href, label: t(s.key), current: s.href === path }))} />;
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
  const toggle = useRef<HTMLButtonElement>(null);
  // Account menu: name, language and sign-out behind the avatar; Escape or a click elsewhere closes it.
  const [accountOpen, setAccountOpen] = useState(false);
  if (openedAt !== path) {
    setOpenedAt(path);
    setMenuOpen(false);
    setAccountOpen(false);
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
  const waiting = useWaiting(tenant?.tenantId, path);
  // Without an organisation every entry would lead to the same message (PSCP-173).
  const belongs = me.memberships.length > 0;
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
          {belongs && (
            <button ref={toggle} type="button" className="menu-toggle" aria-expanded={menuOpen} aria-controls="app-menu" onClick={() => setMenuOpen((o) => !o)}>
              <span className="menu-toggle__icon" aria-hidden="true" />
              {t(menuOpen ? 'nav.close' : 'nav.menu')}
            </button>
          )}
        </div>
        {belongs && (
          <nav id="app-menu" className="sidebar__nav" aria-label={t('nav.label')}>
            {menuGroups.map((g) => (
              <div key={g.key ?? 'first'} className="nav-group">
                {g.key && (
                  <p id={g.key} className="nav-group__name">
                    {t(g.key)}
                  </p>
                )}
                <ul className="nav-list" aria-labelledby={g.key}>
                  {g.entries
                    .filter((e) => sees(tenant, e))
                    .map((e) => (
                      <NavLink key={e.key} entry={e} path={path} within={isWithin(path, e)} waiting={e.waiting && waiting?.[e.waiting]} />
                    ))}
                </ul>
              </div>
            ))}
            <ul className="nav-list nav-list--settings">
              <NavLink entry={settingsEntry} path={path} within={inSettings(path)} />
            </ul>
          </nav>
        )}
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
            {tenant && <Search key={tenant.tenantId} tenant={tenant} />}
            {tenant && (
              <Link className="button-secondary topbar__ask" href="/questions" aria-current={path === '/questions' ? 'page' : undefined}>
                {t('nav.ask')}
              </Link>
            )}
            {belongs && <GuideToggle />}
            <ThemeButton />
            <div className="account">
              <button
                ref={accountButton}
                type="button"
                className="account__button"
                aria-expanded={accountOpen}
                aria-controls="account-menu"
                onClick={() => setAccountOpen((o) => !o)}
              >
                <span className="visually-hidden">{`${t('topbar.signedInAs')} ${userLabel}`}</span>
                <span className="account__avatar" aria-hidden="true">
                  {initials(userLabel)}
                </span>
                <span className="account__name" aria-hidden="true">
                  {userLabel}
                </span>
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
                  <div className="account__row">
                    <span className="account__label">{t('theme.title')}</span>
                    <ThemeChoice />
                  </div>
                  {(me.user.signedInWith === 'password' || me.user.domainAccount) && (
                    <Link href="/account/password" onClick={() => setAccountOpen(false)}>
                      {t('password.mine')}
                    </Link>
                  )}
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
          <SectionTabs entry={menu.find((e) => isWithin(path, e))} path={path} tenant={tenant} />
          {settings.some((g) => g.entries.some((e) => e.href === path)) && (
            <p className="hint crumb">
              <Link href={settingsEntry.href}>{t(settingsEntry.key)}</Link>
            </p>
          )}
          {children}
        </main>
      </div>
      <GuidePanel />
    </div>
  );
}
