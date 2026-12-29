// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
import { copy } from './i18n';
import { usePage } from './page';
import { Download, Server, Terminal } from 'lucide-react';
import { HAS_RELEASE, INSTALL_URL } from './links';
import { useHashOnOpen, usePauseOffscreen, useRevealAll } from './hooks/motion';
import { useMode } from './stage/mode';
import SplitTitle from './components/SplitTitle';
import Stage from './components/Stage';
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
import ScrollBar from './components/ScrollBar';
import Topbar from './components/Topbar';
import Finale from './components/Finale';
import ContactAfi from './components/ContactAfi';
import Consent from './components/Consent';
import CursorDot from './components/CursorDot';

export default function App() {
  const { lang, demo } = usePage();
  const t = copy[lang];
  const still = useMode() === 'still';
  useRevealAll([lang, still]);
  usePauseOffscreen();
  useHashOnOpen();
  let wordIndex = 0;

  return (
    <>
      <a className="skip" href="#main">{t.skip}</a>
      <Consent t={t} />
      <ScrollBar />
      <Topbar t={t} />
      <Stage t={t} />

      <main id="main">
        <Hero t={t}>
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
            <a className="btn btn--line btn--lg hero__demo" href={demo()}>{t.hero.demo}</a>
          </div>
          <p className="hero__status"><Server size={15} aria-hidden="true" /> {t.hero.selfHosted}</p>
        </Hero>
        <Days t={t} />
        <Statement t={t} />
        <Features t={t} />
        <Planner t={t} />
        <Fleet t={t} />
        <Orbit t={t} />
        <Roles t={t} />
        <Install t={t} lang={lang} />
        <Pricing t={t} lang={lang} />
        <LicenseDoc t={t} />

        <section id="faq" className="section cover cover--up cover--down" aria-labelledby="faq-title">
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

        <Finale t={t} />
      </main>

      <Footer t={t} />
      <ContactAfi t={t} />
      <CursorDot />
    </>
  );
}
