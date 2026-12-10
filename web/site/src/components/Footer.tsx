// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Site footer, shared by the landing page and the license page.
import type { Copy, Lang } from '../i18n';
import { socials } from '../socials';
import { AFI_BODY } from './AfiFigure';
import Wordmark from './Wordmark';
import { CHANGES_URL, REPO_URL } from '../links';
import { useInView } from '../hooks/motion';

export default function Footer({ t, lang, home = '' }: { t: Copy; lang: Lang; home?: string }) {
  const f = t.footer;
  const link = (hash: string) => `${home}${hash}`;
  const [homeRef, homeIn] = useInView<HTMLDivElement>('-60px');
  return (
    <footer className="footer">
      <div className="wrap footer__inner">
        <div className="footer__brand">
          <div>
            <p className="footer__word"><Wordmark shadeId="ftWordShade" blink={false} /></p>
            <p className="footer__tagline">{f.tagline}</p>
            <ul className="socials" aria-label={f.social}>
              {socials.map((s) => (
                <li key={s.id}>
                  <a className={`social social--${s.id}`} href={s.href} target="_blank" rel="noopener noreferrer" aria-label={s.name} title={s.name}>
                    <svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true"><path d={s.path} fill="currentColor" /></svg>
                  </a>
                </li>
              ))}
            </ul>
          </div>
        </div>
        <nav className="footer__nav" aria-label="Footer">
          <a href={link('#story')}>{t.nav.story}</a>
          <a href={link('#features')}>{t.nav.features}</a>
          <a href={link('#planner')}>{t.nav.planner}</a>
          <a href={link('#install')}>{t.nav.install}</a>
          <a href={link('#faq')}>{t.nav.faq}</a>
          <a href={`./license.html?lang=${lang}`}>{f.licenseLink}</a>
          <a href={REPO_URL}>{f.source}</a>
          <a href={CHANGES_URL}>{f.changes}</a>
        </nav>
        <div className="footer__meta">
          <p>{f.demo}</p>
          <p>{f.license}</p>
        </div>
      </div>
      <div className="wrap footer__bar">
        <p>{f.copyright}</p>
        <p className="footer__platforms">{f.platforms}</p>
        <p className="footer__made">
          {f.made[0]}{' '}
          <svg className="heart" viewBox="0 0 24 24" width="18" height="18" role="img" aria-label={f.made[1]}>
            <defs>
              {/* the Polish flag: white over red */}
              <linearGradient id="plHeart" x1="0" y1="0" x2="0" y2="1"><stop offset="0.5" stopColor="#ffffff" /><stop offset="0.5" stopColor="#dc143c" /></linearGradient>
            </defs>
            <path d="M12 21s-7.5-4.6-9.6-9.3C.9 8.2 3 4.5 6.6 4.5c2.1 0 3.6 1.2 5.4 3.1 1.8-1.9 3.3-3.1 5.4-3.1 3.6 0 5.7 3.7 4.2 7.2C19.5 16.4 12 21 12 21z" fill="url(#plHeart)" />
          </svg>{' '}
          {f.made[2]}
        </p>
        <a href={link('#top')}>{f.top} ↑</a>
      </div>
      <div className={`footer__home${homeIn ? ' is-in' : ''}`} ref={homeRef} aria-hidden="true">
        <p className="footer__giant">aft<span className="footer__o"><span className="footer__glyph">o</span><span className="fafi" data-face={homeIn ? 'happy' : 'sleep'}>
          <svg viewBox="0 0 160 160" className="fafi__svg">
            <defs>
              <linearGradient id="fafiFill" x1="0" y1="0" x2="0" y2="1">
                <stop offset="0.15" stopColor="#80b5ff" />
                <stop offset="0.78" stopColor="#80b5ff" stopOpacity="0.32" />
              </linearGradient>
            </defs>
            <path d={AFI_BODY} fill="url(#fafiFill)" />
            <g className="fafi__face fafi__face--sleep" fill="none" stroke="#0b1220" strokeWidth="4.5" strokeLinecap="round"><path d="M54 80 Q62 88 70 80 M90 80 Q98 88 106 80" /></g>
            <g className="fafi__face fafi__face--happy" fill="none" stroke="#0b1220" strokeLinecap="round"><path d="M54 80 Q62 64 70 80 M90 80 Q98 64 106 80" strokeWidth="6" /><path d="M74 90 Q80 98 86 90" strokeWidth="3.5" /></g>
          </svg>
        </span></span>ry</p>
      </div>
    </footer>
  );
}
