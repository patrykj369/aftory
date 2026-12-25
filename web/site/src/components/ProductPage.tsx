// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The Product page: screenshots of the real interface and the way into the demo. On a wide window the pictures stay in
// place while the text goes by, each covering the one before, and scroll inside their frame; all of it is CSS
// (pages.css), so the page is complete without JavaScript.
import type { CSSProperties } from 'react';
import { usePage } from '../page';
import screens from '../screens.json';
import { product, type Screen } from '../texts/product';
import { Shell } from './pages';

function Shot({ id, alt, first = false }: { id: Screen | 'overview'; alt: string; first?: boolean }) {
  const { lang, root } = usePage();
  // the page is built before anybody's theme is known: both pictures are in it, the style sheet shows one and the browser
  // does not fetch the other
  return (
    <span className="shot">
      {['dark', 'light'].map((theme) => {
        const file = (shape: string) => `${root}product/${theme === 'light' ? 'light/' : ''}${id}-${lang}-${shape}.avif`;
        return (
          <picture key={theme} className={`on-${theme}`}>
            <source media="(max-width: 759px)" srcSet={file('tall')} width={780} height={2480} />
            <img src={file('wide')} width={1920} height={2400} alt={alt} loading="lazy" fetchPriority={first ? 'high' : 'auto'} decoding="async" />
          </picture>
        );
      })}
    </span>
  );
}

export default function ProductPage() {
  const { lang, to, demo } = usePage();
  const p = product[lang];
  return (
    <Shell>
      <div className="wrap prod__head">
        <h1 className="page__title">{p.title}</h1>
        <p className="lead">{p.lead}</p>
        <a className="btn btn--primary btn--lg" href={demo('/')}>{p.open}</a>
      </div>
      <div className="wrap prod__hero"><a href={demo(screens.overview)} aria-label={`${p.openHere}: ${p.overview}`}><Shot id="overview" alt={p.overview} first /></a></div>
      <div className="wrap tour" style={{ '--rows': `repeat(${p.screens.length - 1}, 135vh) auto` } as CSSProperties}>
        {p.screens.map((s, i) => (
          <section key={s.id} className="tour__s" aria-labelledby={s.id} style={{ '--i': i + 1, '--t': `--tour-${i}` } as CSSProperties}>
            <div className="tour__t">
              <div>
                <h2 id={s.id}>{s.name}</h2>
                <p>{s.text}</p>
                <a href={demo(screens[s.id])}>{p.openHere} <span aria-hidden="true">→</span></a>
              </div>
            </div>
            <a className="tour__shot" href={demo(screens[s.id])} tabIndex={-1} aria-hidden="true"><Shot id={s.id} alt="" /></a>
          </section>
        ))}
      </div>
      <div className="wrap prod__end">
        <h2>{p.end}</h2>
        <p><a className="btn btn--primary btn--lg" href={demo('/')}>{p.open}</a> <a className="btn btn--line btn--lg" href={to('home', '#install')}>{p.install}</a></p>
      </div>
    </Shell>
  );
}
