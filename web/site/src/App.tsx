// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { useEffect, useState } from 'react';
import { copy, detectLang, saveLang, type Lang } from './i18n';
import { magneticHandlers, useRevealAll, useScrollProgress } from './hooks/motion';
import Horizon from './components/Horizon';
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
  const [p, setP] = useState(0);
  useEffect(() => {
    let raf = 0;
    const on = () => {
      if (raf) return;
      raf = requestAnimationFrame(() => {
        raf = 0;
        const h = document.documentElement.scrollHeight - window.innerHeight;
        setP(h > 0 ? window.scrollY / h : 0);
      });
    };
    on();
    window.addEventListener('scroll', on, { passive: true });
    return () => window.removeEventListener('scroll', on);
  }, []);
  return <div className="scrollbar" aria-hidden="true"><i style={{ transform: `scaleX(${p})` }} /></div>;
}

export default function App() {
  const [lang, setLang] = useState<Lang>(detectLang);
  const [scrolled, setScrolled] = useState(false);
  const t = copy[lang];
  const [heroRef, heroP] = useScrollProgress<HTMLElement>();
  useRevealAll([lang]);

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
        <section className="hero" id="top" ref={heroRef} aria-labelledby="hero-title" style={{ '--hp': heroP } as React.CSSProperties}>
          <Horizon />
          <div className="hero__fade" aria-hidden="true" />
          <div className="wrap hero__inner">
            <p className="pill"><span className="pill__tag">{t.hero.badge}</span>{t.hero.badgeText}</p>
            <h1 id="hero-title" className="hero__title" key={lang}>
              {t.hero.title.map((line, li) => (
                <span className={`hero__line${li === 1 ? ' hero__line--accent' : ''}`} key={li}>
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
            <ul className="hero__points">
              {t.hero.points.map((p) => <li key={p}>{p}</li>)}
            </ul>
          </div>
          <div className="wrap">
            <ProductWindow t={t} />
          </div>
        </section>

        <Marquee t={t} />
        <Story t={t} />
        <Statement t={t} />
        <Features t={t} />
        <Planner t={t} />
        <Roles t={t} />

        <section className="section scope" aria-label={t.scope.mvp}>
          <div className="wrap scope__grid" data-reveal>
            <div>
              <p className="eyebrow">{t.scope.mvp}</p>
              <ul className="chips">{t.scope.mvpItems.map((x) => <li key={x} className="chip chip--on">{x}</li>)}</ul>
            </div>
            <div>
              <p className="eyebrow eyebrow--muted">{t.scope.later}</p>
              <ul className="chips">{t.scope.laterItems.map((x) => <li key={x} className="chip">{x}</li>)}</ul>
            </div>
            <p className="never">{t.scope.never}</p>
          </div>
        </section>

        <section id="faq" className="section" aria-labelledby="faq-title">
          <div className="wrap faq-grid">
            <div className="section__intro" data-reveal>
              <p className="eyebrow">{t.faq.eyebrow}</p>
              <h2 id="faq-title">{t.faq.title}</h2>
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
                <p className="eyebrow">{t.license.eyebrow}</p>
                <h2 id="license-title">{t.license.title}</h2>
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
