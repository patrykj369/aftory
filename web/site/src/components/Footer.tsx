// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Site footer, the same on every page.
import type { Copy } from '../i18n';
import { socials } from '../socials';
import { AFI_BODY, AfiFaces } from './AfiFigure';
import Wordmark from './Wordmark';
import { AGREEMENTS_URL, CHANGES_URL, CONTACT_EMAIL, INSTALL_GUIDE_URL, REPO_URL, SECURITY_URL } from '../links';
import { HAS_SHOP } from '../shop';
import { HAS_STATS } from '../stats';
import { ConsentButton } from './Consent';
import { usePage } from '../page';
import { useInView } from '../hooks/motion';

export default function Footer({ t }: { t: Copy }) {
  const f = t.footer;
  const { to, lang } = usePage();
  const groups: [string, [string, string][]][] = [
    [f.groups.product, [[to('product'), f.product], [to('home', '#story'), t.nav.story], [to('functions'), f.functions], [to('home', '#planner'), t.nav.planner], [to('home', '#pricing'), t.nav.pricing], [to('home', '#install'), t.nav.install]]],
    [f.groups.learn, [[to('blog'), t.nav.blog], [to('home', '#faq'), f.faq], [INSTALL_GUIDE_URL[lang], f.guide], [CHANGES_URL, f.changes], [REPO_URL, f.source]]],
    [f.groups.legal, [[`mailto:${CONTACT_EMAIL}`, f.contact], [SECURITY_URL[lang], f.report], [to('license'), f.licenseLink], [AGREEMENTS_URL, f.agreements], ...(HAS_SHOP ? [[to('terms'), f.terms] as [string, string]] : []), [to('privacy'), f.privacy]]],
  ];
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
        <nav className="footer__nav" aria-label={f.label}>
          {groups.map(([name, links]) => (
            <div key={name}>
              <h2>{name}</h2>
              <ul>{links.map(([href, label]) => <li key={label}><a href={href}>{label}</a></li>)}</ul>
            </div>
          ))}
        </nav>
      </div>
      <div className="wrap footer__facts">
        <p>{f.platforms}</p>
        <p>{f.demo} <a href={to('privacy')}>{HAS_STATS ? f.cookiesStats : f.cookies}</a> <ConsentButton t={t} /></p>
      </div>
      <div className="wrap footer__bar">
        <p>{f.copyright} · {f.license}</p>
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
        <a href="#top">{f.top} ↑</a>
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
            <g transform="translate(0 -2)">
              <AfiFaces only={['sleep', 'happy']} />
            </g>
          </svg>
        </span></span>ry</p>
      </div>
    </footer>
  );
}
