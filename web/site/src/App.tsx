// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { copy, detectLang, saveLang, type Lang } from './i18n';
import { Download, Server, Terminal } from 'lucide-react';
import { HAS_RELEASE, INSTALL_URL, REPO_URL } from './links';
import { socials } from './socials';
import { usePauseOffscreen, useRevealAll } from './hooks/motion';
import SplitTitle from './components/SplitTitle';
import Hero from './components/Hero';
import Days from './components/Days';
import Statement from './components/Statement';
import Features from './components/Features';
import Fleet from './components/Fleet';
import Orbit from './components/Orbit';
import Planner from './components/Planner';
import Roles from './components/Roles';
import Install from './components/Install';
import Pricing from './components/Pricing';
import LicenseDoc from './components/LicenseDoc';
import Footer from './components/Footer';
import Wordmark from './components/Wordmark';
import Finale from './components/Finale';
import ContactAfi from './components/ContactAfi';
import CursorDot from './components/CursorDot';

const GH_PATH = socials.find((s) => s.id === 'github')!.path;

function ScrollBar() {
  const bar = useRef<HTMLElement | null>(null);
  useEffect(() => {
    let raf = 0;
    const calc = () => {
      raf = 0;
      const h = document.documentElement.scrollHeight - window.innerHeight;
      if (bar.current) bar.current.style.transform = `scaleX(${h > 0 ? (window.scrollY / h).toFixed(4) : 0})`;
    };
    const on = () => { if (!raf) raf = requestAnimationFrame(calc); };
    calc();
    window.addEventListener('scroll', on, { passive: true });
    return () => { window.removeEventListener('scroll', on); if (raf) cancelAnimationFrame(raf); };
  }, []);
  return <div className="scrollbar" aria-hidden="true"><i ref={bar} /></div>;
}

/* Phones and small tablets: the section links live behind a menu button in the header. */
function MobileMenu({ t, onLang }: { t: (typeof copy)['en']; onLang: () => void }) {
  const [open, setOpen] = useState(false);
  const btn = useRef<HTMLButtonElement | null>(null);
  const panel = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    if (!open) return;
    document.documentElement.classList.add('menu-open');
    panel.current?.querySelector('a')?.focus({ preventScroll: true });
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') { setOpen(false); btn.current?.focus(); } };
    const wide = window.matchMedia('(min-width: 960px)');
    const onWide = () => { if (wide.matches) setOpen(false); };
    window.addEventListener('keydown', key);
    wide.addEventListener('change', onWide);
    return () => { document.documentElement.classList.remove('menu-open'); window.removeEventListener('keydown', key); wide.removeEventListener('change', onWide); };
  }, [open]);
  const links: [string, string][] = [['#story', t.nav.story], ['#features', t.nav.features], ['#planner', t.nav.planner], ['#install', t.nav.install], ['#pricing', t.nav.pricing], ['#faq', t.nav.faq], ['#license', t.nav.license], [REPO_URL, 'GitHub']];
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
      {typeof document !== 'undefined' && createPortal(<div ref={panel} id="mnav" className={`mnav${open ? ' is-open' : ''}`} inert={!open} onClick={(e) => {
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
        <p className="mnav__foot">
          <button type="button" lang={t.langSwitch.otherShort.toLowerCase()} onClick={onLang}>{t.langSwitch.other}</button>
        </p>
      </div>, document.body)}
    </>
  );
}

export default function App() {
  const [lang, setLang] = useState<Lang>(detectLang);
  const [scrolled, setScrolled] = useState(false);
  const t = copy[lang];
  useRevealAll([lang]);
  usePauseOffscreen();

  useEffect(() => {
    document.documentElement.lang = lang;
    document.title = t.meta.title;
    document.querySelector('meta[name="description"]')?.setAttribute('content', t.meta.description);
    saveLang(lang);
  }, [lang, t]);

  useEffect(() => {
    const on = () => setScrolled(window.scrollY > 24);
    on();
    window.addEventListener('scroll', on, { passive: true });
    return () => window.removeEventListener('scroll', on);
  }, []);

  const other: Lang = lang === 'en' ? 'pl' : 'en';
  let wordIndex = 0;

  return (
    <>
      <a className="skip" href="#main">{t.skip}</a>
      <ScrollBar />
      <header className={`topbar${scrolled ? ' is-scrolled' : ''}`}>
        <div className="topbar__inner">
          <a className="brand" href="#top" aria-label="Aftory">
            <Wordmark shadeId="brandShade" />
          </a>
          <nav aria-label={t.nav.label} className="nav">
            <a href="#story">{t.nav.story}</a>
            <a href="#features">{t.nav.features}</a>
            <a href="#planner">{t.nav.planner}</a>
            <a href="#install">{t.nav.install}</a>
            <a href="#pricing">{t.nav.pricing}</a>
            <a href="#faq">{t.nav.faq}</a>
            <a href="#license">{t.nav.license}</a>
          </nav>
          <div className="topbar__end">
            <button type="button" className="lang" onClick={() => setLang(other)} aria-label={`${t.langSwitch.otherShort}, ${t.langSwitch.label}: ${t.langSwitch.other}`} lang={other}>
              {t.langSwitch.otherShort}
            </button>
            <a className="gh" href={REPO_URL} aria-label={t.nav.github} title={t.nav.github}>
              <svg viewBox="0 0 24 24" width="19" height="19" aria-hidden="true"><path d={GH_PATH} fill="currentColor" /></svg>
            </a>
            <a className="btn btn--primary btn--sm" href={INSTALL_URL}>{HAS_RELEASE ? <Download size={15} aria-hidden="true" /> : <Terminal size={15} aria-hidden="true" />} {HAS_RELEASE ? t.nav.download : t.nav.cta}</a>
            <MobileMenu t={t} key={lang} onLang={() => setLang(other)} />
          </div>
        </div>
      </header>

      <main id="main">
        <Hero t={t} title={
          <>
            <h1 id="hero-title" className="hero__title" key={lang} aria-label={t.hero.title.join(' ')}>
              {t.hero.title.map((line, li) => (
                <span className="hero__line" key={li} style={{ '--li': li } as React.CSSProperties}>
                  {line.split(' ').map((w, wi, all) => {
                    const i = wordIndex++;
                    const last = li === t.hero.title.length - 1 && wi === all.length - 1;
                    return (
                      <span className={`word${last ? ' word--mark' : ''}`} key={i}>
                        <span>{w}</span>
                      </span>
                    );
                  })}
                </span>
              ))}
            </h1>
            <p className="hero__lead">{t.journey.lead}</p>
            <div className="cta">
              <a className="btn btn--primary btn--lg" href={INSTALL_URL}>{HAS_RELEASE ? <Download size={18} aria-hidden="true" /> : <Terminal size={18} aria-hidden="true" />} {HAS_RELEASE ? t.nav.download : t.hero.primary}</a>
              <a className="btn btn--line btn--lg" href="#story">{t.hero.secondary} <span aria-hidden="true">↓</span></a>
            </div>
            <p className="hero__status"><Server size={15} aria-hidden="true" /> {t.hero.selfHosted}</p>
          </>
        } />
        <Days t={t} />
        <Statement t={t} />
        <Features t={t} />
        <Planner t={t} />
        <Fleet t={t} />
        <Orbit t={t} />
        <Roles t={t} />
        <Install t={t} />
        <Pricing t={t} lang={lang} />

        <section id="faq" className="section" aria-labelledby="faq-title">
          <div className="wrap faq-grid">
            <div className="section__intro">
              <SplitTitle id="faq-title" text={t.faq.title} />
            </div>
            <div className="faq">
              {t.faq.items.map(([q, a], i) => (
                <details key={q} data-reveal style={{ '--d': `${i * 60}ms` } as React.CSSProperties}>
                  <summary>{q}<span className="faq__icon" aria-hidden="true" /></summary>
                  <div className="faq__a"><p>{a}</p></div>
                </details>
              ))}
            </div>
          </div>
        </section>

        <LicenseDoc t={t} lang={lang} />

        <Finale t={t} />
      </main>

      <Footer t={t} lang={lang} />
      <ContactAfi t={t} />
      <CursorDot />
    </>
  );
}
