// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useRef, useState } from 'react';
import { copy, detectLang, saveLang, type Lang } from './i18n';
import { magneticHandlers, usePauseOffscreen, useRevealAll, useScrollDriver } from './hooks/motion';
import { HeroHorizon } from './components/HeroBackdrop';
import HeroAfi from './components/HeroAfi';
import SplitTitle from './components/SplitTitle';
import ProductWindow from './components/ProductWindow';
import Marquee from './components/Marquee';
import Story from './components/Story';
import Statement from './components/Statement';
import Features from './components/Features';
import Planner from './components/Planner';
import Roles from './components/Roles';
import AfiField from './components/AfiField';
import aftermark from '../../../assets/aftermark.svg';
import afiIdle from '../../../assets/afi.svg';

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
  // Headline drifts up a little as the hero scrolls away (direct style write).
  const heroRef = useScrollDriver<HTMLElement>((p, el) => {
    const inner = el.querySelector<HTMLElement>('.hero__inner');
    if (inner && !window.matchMedia('(prefers-reduced-motion: reduce)').matches) inner.style.transform = `translate3d(0, ${(-p * 80).toFixed(1)}px, 0)`;
  });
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
            <img src={aftermark} alt="" width={26} height={26} />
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
          <div className="wrap hero__inner">
            <p className="hero__tag"><span className="hero__tagname mono">{t.hero.badge}</span><span>{t.hero.badgeText}</span></p>
            <h1 id="hero-title" className="hero__title" key={lang}>
              {t.hero.title.map((line, li) => (
                <span className={`hero__line${li === t.hero.title.length - 1 ? ' hero__line--accent' : ''}`} key={li}>
                  {line.split(' ').map((w) => {
                    const i = wordIndex++;
                    return (
                      <span className="word" key={i}>
                        <span style={{ animationDelay: `${120 + i * 80}ms` }}>{w}</span>
                      </span>
                    );
                  })}
                </span>
              ))}
            </h1>
            <p className="hero__lead">{t.hero.lead}</p>
            <div className="cta">
              <a className="btn btn--primary btn--lg" href="#story" {...magneticHandlers()}>{t.hero.primary} <span aria-hidden="true">→</span></a>
              <a className="btn btn--glass btn--lg" href="#planner" {...magneticHandlers()}>{t.hero.secondary}</a>
            </div>
          </div>
          <div className="wrap hero__stage">
            <HeroHorizon />
            <ProductWindow t={t}><HeroAfi /></ProductWindow>
          </div>
        </section>

        <Marquee t={t} />
        <Story t={t} />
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

        <section id="license" className="section license-sec" aria-labelledby="license-title">
          <div className="wrap">
            <div className="license-card" data-reveal>
              <div className="license-card__head">
                <SplitTitle id="license-title" text={t.license.title} />
                <p className="lead">{t.license.body}</p>
              </div>
              <div className="license-card__cols">
                <div>
                  <h3>{t.license.free}</h3>
                  <ul className="ticks">{t.license.freeItems.map((x) => <li key={x}>{x}</li>)}</ul>
                </div>
                <div>
                  <h3>{t.license.paid}</h3>
                  <ul className="ticks ticks--muted">{t.license.paidItems.map((x) => <li key={x}>{x}</li>)}</ul>
                </div>
              </div>
              <p className="fineprint">{t.license.note}</p>
            </div>
          </div>
        </section>

        <section className="final" aria-labelledby="final-title">
          <AfiField />
          <div className="final__overlay">
           <div className="final__glass">
            <h2 id="final-title">
              <span>{t.final.title[0]}</span>
              <span className="accent">{t.final.title[1]}</span>
            </h2>
            <p>{t.final.body}</p>
            <div className="cta cta--center">
              <a className="btn btn--primary btn--lg" href="#story" {...magneticHandlers()}>{t.final.primary}</a>
              <a className="btn btn--glass btn--lg" href="#faq" {...magneticHandlers()}>{t.final.secondary}</a>
            </div>
            <p className="final__hint mono">{t.final.hint}</p>
           </div>
          </div>
        </section>
      </main>

      <footer className="footer">
        <div className="wrap footer__inner">
          <div className="footer__brand">
            <img src={afiIdle} alt="" width={64} height={64} />
            <div>
              <p className="footer__word">aftory</p>
              <p className="footer__tagline">{t.footer.tagline}</p>
            </div>
          </div>
          <nav className="footer__nav" aria-label="Footer">
            <a href="#story">{t.nav.story}</a>
            <a href="#features">{t.nav.features}</a>
            <a href="#planner">{t.nav.planner}</a>
            <a href="#faq">{t.nav.faq}</a>
            <a href="#license">{t.nav.license}</a>
          </nav>
          <div className="footer__meta">
            <p>{t.footer.status}</p>
            <p>{t.footer.demo}</p>
            <p>{t.footer.license}</p>
            <a href="#top">{t.footer.top} ↑</a>
          </div>
        </div>
        <p className="footer__giant" aria-hidden="true">aftory</p>
      </footer>
    </>
  );
}
