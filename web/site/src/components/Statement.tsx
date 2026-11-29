// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The culmination of the timeline. The ticket from day 2 ("fixed") and the
// evidence from day 40 meet in the middle as one sentence that first reads
// like an equation. A stroke turns "=" into "≠", the two halves split, and the
// brand colour floods out of the sign: published fix ≠ verified fix.
// Scroll-scrubbed on large screens; a still, readable composition elsewhere.
import { useRef } from 'react';
import type { Copy } from '../i18n';
import { useMotion } from '../motion/useMotion';
import { StatusIcon } from './Status';

export default function Statement({ t }: { t: Copy }) {
  const ref = useRef<HTMLElement | null>(null);
  const v = t.verdict;
  useMotion((m) => {
    const { gsap, ScrollTrigger, MQ } = m;
    const el = ref.current;
    if (!el) return;
    const q = (s: string) => Array.from(el.querySelectorAll(s));
    const mm = gsap.matchMedia();
    mm.add(MQ.full, () => {
      const tl = gsap.timeline({ defaults: { ease: 'none' } });
      tl.fromTo(q('.v-a'), { x: '9%', y: '34%' }, { x: '0%', y: '0%', duration: 4, ease: 'power2.inOut' }, 2)
        .fromTo(q('.v-b'), { x: '-9%', y: '-34%' }, { x: '0%', y: '0%', duration: 4, ease: 'power2.inOut' }, 2)
        .fromTo(q('.v-slash'), { drawSVG: '0%' }, { drawSVG: '100%', duration: 1.6 }, 1.2)
        .fromTo(q('.v-flood'), { clipPath: 'circle(0% at 50% 50%)' }, { clipPath: 'circle(150% at 50% 50%)', duration: 4.5, ease: 'power2.in' }, 3)
        .fromTo(q('.v-claim'), { opacity: 0, x: -40, rotate: -6 }, { opacity: 1, x: 0, rotate: -3, duration: 2.5 }, 0)
        .fromTo(q('.v-proof'), { opacity: 0, x: 40, rotate: 5 }, { opacity: 1, x: 0, rotate: 2, duration: 2.5 }, 0.4)
        .to(q('.v-claim'), { y: -40, opacity: 0, duration: 2 }, 5)
        .to(q('.v-proof'), { y: 40, opacity: 0, duration: 2 }, 5)
        .fromTo(q('.v-sub'), { opacity: 0, y: 30 }, { opacity: 1, y: 0, duration: 2 }, 6.5)
        .to({}, { duration: 2 }, 8.5)
        .to(q('.v-flood'), { clipPath: 'inset(0% 0% 100% 0%)', duration: 2.5, ease: 'power2.in' }, 9.5)
        .to(q('.v-sub, .v-line'), { opacity: 0, y: -30, duration: 2 }, 9.8);
      const st = ScrollTrigger.create({ trigger: el, start: 'top top', end: 'bottom bottom', scrub: 0.6, animation: tl });
      return () => st.kill();
    });
    return () => mm.revert();
  }, [], true);

  const title = (
    <>
      <span className="v-line v-a">{t.statement[0]} {t.statement[1]}</span>
      <span className="v-line v-neq">
        <svg viewBox="0 0 100 100" className="v-sign"><path d="M14 38h72M14 62h72" /><path className="v-slash" d="M68 8 32 92" /></svg>
      </span>
      <span className="v-line v-b">{t.statement[3]} {t.statement[4]}</span>
    </>
  );
  return (
    <section className="verdict" ref={ref} aria-labelledby="verdict-title">
      <div className="v-stage">
        <div className="v-base">
          <article className="v-card v-claim" aria-hidden="true">
            <p className="mono">{v.claim[0]}</p>
            <p className="v-card__big"><StatusIcon state="fixed" size={22} /> {v.claim[1]}</p>
            <p className="v-card__meta mono">{v.claim[2]}</p>
          </article>
          <article className="v-card v-proof" aria-hidden="true">
            <p className="mono">{v.proofTitle}</p>
            <ul>
              {v.proof.map(([s, n, txt]) => (
                <li key={n} className={`status--${s}`}><StatusIcon state={s as never} /> <b className="mono">{n}</b> <span>{txt}</span></li>
              ))}
            </ul>
          </article>
          <h2 id="verdict-title" className="v-title" aria-label={t.statement.join(' ')}><span aria-hidden="true" className="v-title__in">{title}</span></h2>
        </div>
        <div className="v-flood">
          <p className="v-title v-title--ink" aria-hidden="true"><span className="v-title__in">{title}</span></p>
          <p className="v-sub">{t.statementSub}</p>
        </div>
      </div>
    </section>
  );
}
