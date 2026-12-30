// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The header of every page: logo, sections of the front page, blog, language
// switch, GitHub and the install button; a full-screen menu on phones. Away from
// the front page the section links lead back to it.
import { useEffect, useRef, useState, type MouseEvent as ReactMouseEvent } from 'react';
import { createPortal } from 'react-dom';
import { Download, Moon, Sun, Terminal } from 'lucide-react';
import type { Copy, Lang } from '../i18n';
import { HAS_RELEASE, RELEASES_URL, REPO_URL } from '../links';
import { saveLang, usePage } from '../page';
import { orderIn } from '../shop';
import { socials } from '../socials';
import { switchTheme, useLight } from '../theme';
import Wordmark from './Wordmark';

const GH_PATH = socials.find((s) => s.id === 'github')!.path;

/** The same page in the other language, at the section being read. */
function useOtherLanguage() {
  const { root, other, lang } = usePage();
  const code: Lang = lang === 'en' ? 'pl' : 'en';
  const onClick = (e: ReactMouseEvent<HTMLAnchorElement>) => {
    saveLang(code);
    const here = Array.from(document.querySelectorAll<HTMLElement>('main [id]')).filter((el) => el.matches('section') && el.getBoundingClientRect().top < window.innerHeight * 0.4).pop();
    // an order stays open in the other language (docs/110)
    if (orderIn(window.location.hash)) e.currentTarget.href = `${root}${other}${window.location.hash}`;
    else if (here && window.scrollY > 200) e.currentTarget.href = `${root}${other}#${here.id}`;
  };
  return { href: `${root}${other}`, hrefLang: code, lang: code, onClick };
}

/** Sun or moon: one press between the light and the dark theme. The label says what it will do. */
function ThemeButton({ t }: { t: Copy }) {
  const light = useLight(), label = light ? t.nav.toDark : t.nav.toLight;
  return <button type="button" className="theme" aria-label={label} title={label} onClick={switchTheme}>{light ? <Moon size={18} aria-hidden="true" /> : <Sun size={18} aria-hidden="true" />}</button>;
}

function useLinks(t: Copy): [string, string][] {
  const { to } = usePage();
  const n = t.nav;
  return [[to('home', '#story'), n.story], [to('product'), n.features], [to('functions'), n.functions], [to('home', '#planner'), n.planner], [to('home', '#install'), n.install], [to('home', '#pricing'), n.pricing], [to('home', '#license'), n.license], [to('home', '#faq'), n.faq], [to('blog'), n.blog]];
}

/* Phones and small tablets: the links live behind a menu button in the header. */
function MobileMenu({ t }: { t: Copy }) {
  const [open, setOpen] = useState(false);
  const [mounted, setMounted] = useState(false);
  const btn = useRef<HTMLButtonElement | null>(null);
  const panel = useRef<HTMLDivElement | null>(null);
  const other = useOtherLanguage();
  const links: [string, string][] = [...useLinks(t), [REPO_URL, 'GitHub']];
  useEffect(() => setMounted(true), []);
  useEffect(() => {
    if (!open) return;
    document.documentElement.classList.add('menu-open');
    panel.current?.querySelector('a')?.focus({ preventScroll: true });
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') { setOpen(false); btn.current?.focus(); } };
    const wide = window.matchMedia('(min-width: 1080px)');
    const onWide = () => { if (wide.matches) setOpen(false); };
    window.addEventListener('keydown', key);
    wide.addEventListener('change', onWide);
    return () => { document.documentElement.classList.remove('menu-open'); window.removeEventListener('keydown', key); wide.removeEventListener('change', onWide); };
  }, [open]);
  return (
    <>
      <button ref={btn} type="button" className={`burger${open ? ' is-open' : ''}`} aria-expanded={open} aria-controls="mnav" aria-label={open ? t.nav.close : t.nav.open} onClick={() => {
        // the panel opens as a circle from the button itself
        const r = btn.current?.getBoundingClientRect();
        if (r && panel.current) { panel.current.style.setProperty('--ox', `${Math.round(r.left + r.width / 2)}px`); panel.current.style.setProperty('--oy', `${Math.round(r.top + r.height / 2)}px`); }
        setOpen((o) => !o);
      }}>
        <i aria-hidden="true" /><i aria-hidden="true" />
      </button>
      {/* outside the header: its backdrop blur would make it the box a fixed panel is sized in */}
      {mounted && createPortal(<div ref={panel} id="mnav" className={`mnav${open ? ' is-open' : ''}`} inert={!open} onClick={(e) => {
        const a = (e.target as HTMLElement).closest('a');
        const h = a?.getAttribute('href') ?? '';
        if (h.startsWith('#')) {
          // the page is scroll-locked while the menu is open: unlock first, then go to the section
          e.preventDefault();
          document.documentElement.classList.remove('menu-open');
          setOpen(false);
          requestAnimationFrame(() => { document.querySelector(h)?.scrollIntoView(); history.replaceState(null, '', h); });
        } else if (a || e.target === e.currentTarget) setOpen(false);
      }}>
        <i className="mnav__wave" aria-hidden="true" />
        <i className="mnav__bg" aria-hidden="true" />
        <nav aria-label={t.nav.label} className="mnav__in">
          {links.map(([h, l], i) => (
            <a key={h} href={h} className="mnav__a" style={{ '--i': i } as React.CSSProperties}>
              <span className="mnav__mask"><span className="mnav__t">{l}</span></span>
            </a>
          ))}
        </nav>
        <p className="mnav__foot"><a {...other}>{t.langSwitch.other}</a></p>
      </div>, document.body)}
    </>
  );
}

export default function Topbar({ t }: { t: Copy }) {
  const { page, to } = usePage();
  const home = page === 'home';
  const [scrolled, setScrolled] = useState(!home);
  const other = useOtherLanguage();
  const links = useLinks(t);
  useEffect(() => {
    if (!home) return;
    const on = () => setScrolled(window.scrollY > 24);
    on();
    window.addEventListener('scroll', on, { passive: true });
    return () => window.removeEventListener('scroll', on);
  }, [home]);
  const current = page === 'blog' || page.startsWith('post:') ? to('blog') : page === 'product' || page === 'functions' ? to(page) : '';
  return (
    <header className={`topbar${scrolled ? ' is-scrolled' : ''}`}>
      <div className="topbar__inner">
        <a className="brand" href={home ? '#top' : to('home')} aria-label="Aftory">
          <Wordmark shadeId="brandShade" />
        </a>
        <nav aria-label={t.nav.label} className="nav">
          {links.map(([h, l]) => <a key={h} href={h} aria-current={h === current ? (page.startsWith('post:') ? 'true' : 'page') : undefined}>{l}</a>)}
        </nav>
        <div className="topbar__end">
          <a className="lang" {...other} aria-label={`${t.langSwitch.otherShort}, ${t.langSwitch.label}: ${t.langSwitch.other}`}>{t.langSwitch.otherShort}</a>
          <ThemeButton t={t} />
          <a className="gh" href={REPO_URL} aria-label={t.nav.github} title={t.nav.github}>
            <svg viewBox="0 0 24 24" width="19" height="19" aria-hidden="true"><path d={GH_PATH} fill="currentColor" /></svg>
          </a>
          <a className="btn btn--primary btn--sm" href={HAS_RELEASE ? RELEASES_URL : to('home', '#install')}>{HAS_RELEASE ? <Download size={15} aria-hidden="true" /> : <Terminal size={15} aria-hidden="true" />} {HAS_RELEASE ? t.nav.download : t.nav.cta}</a>
          <MobileMenu t={t} />
        </div>
      </div>
    </header>
  );
}
