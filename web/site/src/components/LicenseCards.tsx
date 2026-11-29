// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// License in three glass tickets over the Afi grid plus a link to the full
// text: what is free, what is paid, where the license text lives.
import { useEffect, useRef } from 'react';
import type { Copy, Lang } from '../i18n';
import AfiFigure from './AfiFigure';
import SplitTitle from './SplitTitle';
import GlassAfis from './GlassAfis';

export default function LicenseCards({ t, lang }: { t: Copy; lang: Lang }) {
  const l = t.lic;
  const box = useRef<HTMLDivElement>(null);
  // Each ticket carries a blurred copy of the grid behind it. Line that copy
  // up with the grid outside; measured on resize only, never per frame.
  useEffect(() => {
    const el = box.current;
    if (!el) return;
    const place = () => {
      const ul = el.querySelector('ul')!;
      el.querySelectorAll<HTMLElement>('.ticket').forEach((li) => {
        const x = ul.offsetLeft + li.offsetLeft, y = ul.offsetTop + li.offsetTop;
        li.style.setProperty('--bx', `${-x}px`);
        li.style.setProperty('--by', `${-y}px`);
        li.style.setProperty('--bw', `${el.offsetWidth}px`);
        li.style.setProperty('--bh', `${el.offsetHeight}px`);
        li.style.setProperty('--bo', `${x + li.offsetWidth / 2}px ${y + li.offsetHeight / 2}px`);
      });
    };
    place();
    const ro = new ResizeObserver(place);
    ro.observe(el);
    return () => ro.disconnect();
  }, []);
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
        <div className="glassbox glassbox--lic" ref={box}>
        <GlassAfis cols={6} rows={6} seed={7} />
        <ul className="lic2__cards">
          {l.cards.map(([kind, title, body], i) => (
            <li key={title} className={`ticket glass glass--baked ticket--${i === 2 ? 'paid' : 'free'}`} data-reveal style={{ '--d': `${i * 90}ms`, '--r': `${[-2.5, 1.5, -1][i]}deg` } as React.CSSProperties}>
              <div className="glass__bg glass__bg--at" aria-hidden="true"><GlassAfis cols={6} rows={6} seed={7} /></div>
              <span className="ticket__kind">{kind}</span>
              <h3>{title}</h3>
              <p>{body}</p>
            </li>
          ))}
        </ul>
        </div>
      </div>
    </section>
  );
}
