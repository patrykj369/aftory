// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Site footer, shared by the landing page and the license page.
import type { Copy, Lang } from '../i18n';
import { socials } from '../socials';
import afiIdle from '../../../../assets/afi.svg';
import AfiFigure from './AfiFigure';
import { useInView } from '../hooks/motion';

export default function Footer({ t, lang, home = '' }: { t: Copy; lang: Lang; home?: string }) {
  const f = t.footer;
  const link = (hash: string) => `${home}${hash}`;
  const [homeRef, homeIn] = useInView<HTMLDivElement>('-60px');
  return (
    <footer className="footer">
      <div className="wrap footer__inner">
        <div className="footer__brand">
          <img src={afiIdle} alt="" width={64} height={64} />
          <div>
            <p className="footer__word">aftory</p>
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
          <a href={link('#faq')}>{t.nav.faq}</a>
          <a href={`./license.html?lang=${lang}`}>{f.licenseLink}</a>
        </nav>
        <div className="footer__meta">
          <p>{f.status}</p>
          <p>{f.demo}</p>
          <p>{f.license}</p>
        </div>
      </div>
      <div className="wrap footer__bar">
        <p>{f.copyright}</p>
        <p className="footer__platforms">{f.platforms}</p>
        <p className="footer__made">
          {f.made[0]}{' '}
          <svg className="heart" viewBox="0 0 24 24" width="16" height="16" role="img" aria-label={f.made[1]}>
            <path d="M12 21s-7.5-4.6-9.6-9.3C.9 8.2 3 4.5 6.6 4.5c2.1 0 3.6 1.2 5.4 3.1 1.8-1.9 3.3-3.1 5.4-3.1 3.6 0 5.7 3.7 4.2 7.2C19.5 16.4 12 21 12 21z" fill="currentColor" />
          </svg>{' '}
          {f.made[2]}
        </p>
        <a href={link('#top')}>{f.top} ↑</a>
      </div>
      <div className={`footer__home${homeIn ? ' is-in' : ''}`} ref={homeRef} aria-hidden="true">
        <p className="footer__giant">aft<span className="footer__o">o<span className="fafi" data-face={homeIn ? 'happy' : 'sleep'}>
          <span className="fafi__body"><AfiFigure shadeId="fafiShade" blink={homeIn} /></span>
        </span></span>ry</p>
      </div>
    </footer>
  );
}
