// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// License in three plain cards plus a link to the full text. No big numbers,
// no glass: what is free, what is paid, where the license text lives.
import type { Copy, Lang } from '../i18n';
import AfiFigure from './AfiFigure';
import SplitTitle from './SplitTitle';

export default function LicenseCards({ t, lang }: { t: Copy; lang: Lang }) {
  const l = t.lic;
  return (
    <section id="license" className="section lic2" aria-labelledby="license-title">
      <div className="wrap lic2__grid">
        <div className="lic2__copy">
          <p className="lic2__name mono">{t.zero.license}</p>
          <SplitTitle id="license-title" text={l.title} />
          <p className="lic2__lead" data-reveal>{l.lead}</p>
          <a className="btn btn--line" href={`./license.html?lang=${lang}`} data-reveal>{t.zero.more} <span aria-hidden="true">→</span></a>
          <div className="lic2__afi" data-face="happy" aria-hidden="true">
            <p className="bubble">{l.afi}</p>
            <AfiFigure shadeId="licShade" blink />
          </div>
        </div>
        <ul className="lic2__cards">
          {l.cards.map(([kind, title, body], i) => (
            <li key={title} className={`ticket ticket--${i === 2 ? 'paid' : 'free'}`} data-reveal style={{ '--d': `${i * 90}ms`, '--r': `${[-2.5, 1.5, -1][i]}deg` } as React.CSSProperties}>
              <span className="ticket__kind">{kind}</span>
              <h3>{title}</h3>
              <p>{body}</p>
            </li>
          ))}
        </ul>
      </div>
    </section>
  );
}
