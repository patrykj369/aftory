// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The license as a document, not a promo. A paper sheet with the SPDX header
// and three clauses quoted verbatim from LICENSE.md (PolyForm Noncommercial
// 1.0.0, English text, which is binding). When the sheet enters the view the
// key phrase of each clause is marked with a highlighter one after another and a margin note
// explains each one in the reader's language. Commercial use gets its own note
// at the foot of the sheet. The full text is one link away.
import { useRef } from 'react';
import type { Copy, Lang } from '../i18n';
import { useMotion } from '../motion/useMotion';

/** Verbatim from LICENSE.md. Do not paraphrase: these are the binding words. */
/** Third item: the phrase the highlighter marks (a substring of the clause). */
const CLAUSES: [string, string, string][] = [
  ['Noncommercial Purposes', 'Any noncommercial purpose is a permitted purpose.', 'Any noncommercial purpose'],
  ['Personal Uses', 'Personal use for research, experiment, and testing for the benefit of public knowledge, personal study, private entertainment, hobby projects, amateur pursuits, or religious observance, without any anticipated commercial application, is use for a permitted purpose.', 'without any anticipated commercial application'],
  ['Noncommercial Organizations', 'Use by any charitable organization, educational institution, public research organization, public safety or health organization, environmental protection organization, or government institution is use for a permitted purpose regardless of the source of funding or obligations resulting from the funding.', 'regardless of the source of funding'],
];

export default function LicenseDoc({ t, lang }: { t: Copy; lang: Lang }) {
  const ref = useRef<HTMLElement | null>(null);
  const L = t.licDoc;
  useMotion((m) => {
    const { gsap, ScrollTrigger, MQ, EASE } = m;
    const el = ref.current;
    if (!el) return;
    const mm = gsap.matchMedia();
    mm.add(MQ.motion, () => {
      const q = (s: string) => Array.from(el.querySelectorAll(s));
      const tl = gsap.timeline({ paused: true, defaults: { ease: EASE.out } });
      tl.fromTo(q('.ld-sheet'), { y: 60, rotate: 1.5, opacity: 0 }, { y: 0, rotate: 0, opacity: 1, duration: 0.8 }, 0)
        .fromTo(q('.ld-line'), { opacity: 0, y: 8 }, { opacity: 1, y: 0, duration: 0.35, stagger: 0.06 }, 0.3)
        .fromTo(q('.ld-mark'), { backgroundSize: '0% 100%' }, { backgroundSize: '100% 100%', duration: 0.7, ease: EASE.inOut, stagger: 0.45 }, 0.9)
        .fromTo(q('.ld-note'), { opacity: 0, x: 16 }, { opacity: 1, x: 0, duration: 0.45, stagger: 0.45 }, 1.2)
        .fromTo(q('.ld-paid'), { opacity: 0, y: 14 }, { opacity: 1, y: 0, duration: 0.5 }, 2.4);
      const st = ScrollTrigger.create({ trigger: el.querySelector('.ld-sheet')!, start: 'top 75%', once: true, onEnter: () => tl.play() });
      return () => st.kill();
    });
    return () => mm.revert();
  }, [], true);

  return (
    <section id="license" className="ld" ref={ref} aria-labelledby="license-title">
      <div className="wrap ld__grid">
        <div className="ld__copy">
          <p className="ld__name mono">{t.zero.license}</p>
          <h2 id="license-title" className="ld__title">{L.title}</h2>
          <p className="ld__lead">{L.lead}</p>
          <ul className="ld__facts">
            {L.facts.map((f) => <li key={f}>{f}</li>)}
          </ul>
          <a className="btn btn--ink" href={`./license.html?lang=${lang}`}>{t.zero.more} <span aria-hidden="true">→</span></a>
        </div>
        <article className="ld-sheet" aria-label={L.sheet}>
          <header className="ld-sheet__head mono ld-line">
            <span>LICENSE.md</span>
            <span>SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0</span>
          </header>
          <p className="ld-sheet__title ld-line"># PolyForm Noncommercial License 1.0.0</p>
          {CLAUSES.map(([h, body, key], i) => {
            const [pre, post] = body.split(key) as [string, string];
            return (
            <div key={h} className="ld-clause">
              <div className="ld-clause__text" lang="en">
                <p className="ld-h mono ld-line">## {h}</p>
                <p className="ld-line">{pre}<mark className="ld-mark">{key}</mark>{post}</p>
              </div>
              <p className="ld-note"><span className="ld-note__n mono">{i + 1}</span>{L.notes[i]}</p>
            </div>
            );
          })}
          <p className="ld-dots ld-line mono" aria-hidden="true">## Fair Use · ## No Other Rights · ## Patent Defense · …</p>
          <div className="ld-paid">
            <p className="ld-paid__t">{L.paid[0]}</p>
            <p>{L.paid[1]}</p>
          </div>
          <p className="ld-sheet__foot mono">{L.binding}</p>
        </article>
      </div>
    </section>
  );
}
