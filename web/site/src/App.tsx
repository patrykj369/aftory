// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState } from 'react';
import { copy, detectLang, saveLang, type Lang } from './i18n';
import { magneticHandlers, usePauseOffscreen, useRevealAll } from './hooks/motion';
import SplitTitle from './components/SplitTitle';
import StackHero from './components/StackHero';
import Days from './components/Days';
import Statement from './components/Statement';
import Features from './components/Features';
import Planner from './components/Planner';
import Roles from './components/Roles';
import LicenseCards from './components/LicenseCards';
import Footer from './components/Footer';
import Narrator from './components/Narrator';
import AfiFigure from './components/AfiFigure';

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
  const heroRef = useRef<HTMLElement | null>(null);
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
            <button type="button" className="lang" onClick={() => setLang(other)} aria-label={`${t.langSwitch.label}: ${t.langSwitch.other}`} lang={other}>
              {t.langSwitch.otherShort}
            </button>
            <a className="btn btn--primary btn--sm" href="#story">{t.nav.cta}</a>
          </div>
        </div>
      </header>

      <main id="main">
        <section className="hero" id="top" ref={heroRef} aria-labelledby="hero-title">
          <div className="hero__grid">
            <div className="hero__copy">
              <h1 id="hero-title" className="hero__title" key={lang} aria-label={t.hero.title.join(' ')}>
                {t.hero.title.map((line, li) => (
                  <span className="hero__line" key={li}>
                    {line.split(' ').map((w, wi, all) => {
                      const i = wordIndex++;
                      const last = li === t.hero.title.length - 1 && wi === all.length - 1;
                      return (
                        <span className={`word${last ? ' word--mark' : ''}`} key={i}>
                          <span style={{ animationDelay: `${120 + i * 70}ms` }}>{w}</span>
                        </span>
                      );
                    })}
                  </span>
                ))}
              </h1>
              <p className="hero__lead">{t.stack.lead}</p>
              <div className="cta">
                <a className="btn btn--primary btn--lg" href="#story" {...magneticHandlers()}>{t.hero.primary} <span aria-hidden="true">→</span></a>
                <a className="btn btn--line btn--lg" href="#planner" {...magneticHandlers()}>{t.hero.secondary}</a>
              </div>
              <p className="hero__status mono"><i aria-hidden="true" />{t.hero.badge} · {t.hero.badgeText}</p>
            </div>
            <StackHero t={t} />
          </div>
        </section>

        <Days t={t} />
        <Statement t={t} />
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

        <LicenseCards t={t} lang={lang} />

        <section className="final" aria-labelledby="final-title">
          <div className="wrap final__poster">
            <div className="final__copy">
              <h2 id="final-title">
                <span>{t.final.title[0]}</span>
                <span>{t.final.title[1]}</span>
              </h2>
              <p>{t.final.body}</p>
              <div className="cta">
                <a className="btn btn--ink btn--lg" href="#story" {...magneticHandlers()}>{t.final.primary}</a>
                <a className="btn btn--inkline btn--lg" href="#faq" {...magneticHandlers()}>{t.final.secondary}</a>
              </div>
            </div>
            <div className="final__afi" aria-hidden="true">
              <div className="final__disc" />
              <div className="final__body" data-face="wink"><AfiFigure shadeId="finalShade" blink /></div>
            </div>
          </div>
        </section>
      </main>

      <Footer t={t} lang={lang} />
      <Narrator t={t} />
    </>
  );
}
