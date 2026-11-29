// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState } from 'react';
import { copy, detectLang, saveLang, type Lang } from './i18n';
import { Download, Server } from 'lucide-react';
import { DOWNLOAD_URL } from './links';
import { usePauseOffscreen, useRevealAll } from './hooks/motion';
import SplitTitle from './components/SplitTitle';
import Journey from './components/Journey';
import Days from './components/Days';
import Statement from './components/Statement';
import Features from './components/Features';
import Fleet from './components/Fleet';
import Planner from './components/Planner';
import Roles from './components/Roles';
import LicenseDoc from './components/LicenseDoc';
import Footer from './components/Footer';
import AfiFigure from './components/AfiFigure';
import Finale from './components/Finale';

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
            <span className="brand__afi" data-face="idle"><AfiFigure shadeId="brandShade" blink /></span>
            <span>aftory</span>
          </a>
          <nav aria-label={t.nav.label} className="nav">
            <a href="#story">{t.nav.story}</a>
            <a href="#features">{t.nav.features}</a>
            <a href="#planner">{t.nav.planner}</a>
            <a href="#faq">{t.nav.faq}</a>
            <a href="#license">{t.nav.license}</a>
          </nav>
          <div className="topbar__end">
            <button type="button" className="lang" onClick={() => setLang(other)} aria-label={`${t.langSwitch.otherShort}, ${t.langSwitch.label}: ${t.langSwitch.other}`} lang={other}>
              {t.langSwitch.otherShort}
            </button>
            <a className="btn btn--primary btn--sm" href={DOWNLOAD_URL}><Download size={15} aria-hidden="true" /> {t.nav.cta}</a>
          </div>
        </div>
      </header>

      <main id="main">
        <Journey t={t} title={
          <>
            <h1 id="hero-title" className="hero__title" key={lang} aria-label={t.hero.title.join(' ')}>
              {t.hero.title.map((line, li) => (
                <span className="hero__line" key={li}>
                  {line.split(' ').map((w, wi, all) => {
                    const i = wordIndex++;
                    const last = li === t.hero.title.length - 1 && wi === all.length - 1;
                    return (
                      <span className={`word${last ? ' word--mark' : ''}`} key={i}>
                        <span style={{ animationDelay: `${60 + i * 60}ms` }}>{w}</span>
                      </span>
                    );
                  })}
                </span>
              ))}
            </h1>
            <p className="hero__lead">{t.journey.lead}</p>
            <div className="cta">
              <a className="btn btn--primary btn--lg" href={DOWNLOAD_URL}><Download size={18} aria-hidden="true" /> {t.hero.primary}</a>
              <a className="btn btn--line btn--lg" href="#story">{t.hero.secondary} <span aria-hidden="true">↓</span></a>
            </div>
            <p className="hero__status"><Server size={15} aria-hidden="true" /> {t.hero.selfHosted}</p>
          </>
        } />
        <Days t={t} />
        <Statement t={t} />
        <Fleet t={t} />
        <Features t={t} />
        <Planner t={t} />
        <Roles t={t} />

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
    </>
  );
}
