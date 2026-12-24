// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The opening and the story of forty days: one take. The lights of a server hall
// come on, a release runs in along the racks and they light up where evidence
// arrived. Scrolling pulls the camera back to the three installations and
// Aftory's own view on a big screen, and takes it through the forty days. The
// states come from src/demo/story.ts, the picture from src/stage/hall.ts. In the
// still version the story is the list below (Days).
import type { FocusEvent, ReactNode } from 'react';
import type { Copy } from '../i18n';
import { beats } from '../demo/story';
import { useMode } from '../stage/mode';
import Part from './Part';

/** The opening is wiped away as the story starts. A keyboard that goes back to its buttons takes the page back to them. */
const back = (e: FocusEvent<HTMLElement>) => { if (window.scrollY > 10 && e.target.matches(':focus-visible')) window.scrollTo({ top: 0 }); };

export default function Hero({ t, children }: { t: Copy; children: ReactNode }) {
  const d = t.days, live = useMode() !== 'still';
  return (
    <section id="top" className="hero" aria-labelledby="hero-title">
      <Part name="story" still="hero" scene={t.hero.sceneLabel}>
        <div className="hero__copy" onFocus={back}>{children}</div>
        <a className="hero__down" href="#story" aria-label={t.hero.down} onFocus={back}><svg viewBox="0 0 32 12" aria-hidden="true"><path d="M1 1l15 10L31 1" /></svg></a>
        {live && (
          <div className="caps caps--days">
            <h2 className="sr-only">{d.title}</h2>
            <p className="caps__day" aria-hidden="true">{d.day} <b data-now>0</b></p>
            <div className="caps__all">
              {d.steps.map((s, i) => (
                <article key={i} className="cap" data-cap>
                  <h3><span className="sr-only">{d.day} {beats[i]!.day}: </span>{s.title}</h3>
                  <p>{s.body}</p>
                </article>
              ))}
            </div>
          </div>
        )}
      </Part>
      <span id="story" className="hero__story" aria-hidden="true" />
    </section>
  );
}
