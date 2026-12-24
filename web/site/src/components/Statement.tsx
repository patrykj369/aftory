// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The climax of the story. The story ends on two counts: the fix is published
// on 3 of 3 installations, proven on 1 of 3. The statement grows out of that:
// the two counts become the two lines of one sentence, each with its three
// installations as marks (filled where the fact holds, an outline where it
// does not), and the gap between them is the subject. The "≠" has its own row
// in the grid, so it can never sit on a word; it is "≠" at every scroll
// position (it fades and scales, it is never drawn stroke by stroke). Light
// gathers behind the sign as the proof count stops at 1, then the sentence
// that explains it. No full-screen colour board: the page stays dark.
// Scroll-scrubbed on large screens; the final, readable composition elsewhere.
import { useRef } from 'react';
import type { Copy } from '../i18n';
import { useMotion } from '../motion/useMotion';
import { StatusIcon } from './Status';

export default function Statement({ t }: { t: Copy }) {
  const ref = useRef<HTMLElement | null>(null);
  const v = t.verdict;
  const [pubWord = '', pubN = ''] = t.journey.pub;
  const [confWord = '', confN = ''] = t.journey.conf;
  const proven = Number(confN.split('/')[0]) || 0;
  useMotion((m) => {
    const { gsap, ScrollTrigger, MQ } = m;
    const el = ref.current;
    if (!el) return;
    const q = (s: string) => Array.from(el.querySelectorAll(s));
    const mm = gsap.matchMedia();
    mm.add(MQ.full, () => {
      const count = el.querySelector<HTMLElement>('.v-count');
      const marks = q('.v-b .v-mark');
      const state = { n: 0 };
      if (count) count.textContent = '0';
      marks.forEach((mk) => mk.classList.remove('is-on'));
      const tl = gsap.timeline({ defaults: { ease: 'none' } });
      tl.fromTo(q('.v-a'), { opacity: 0, x: '-4%' }, { opacity: 1, x: '0%', duration: 2, ease: 'power2.out' }, 0)
        .fromTo(q('.v-a .v-mark'), { scale: 0.4, opacity: 0 }, { scale: 1, opacity: 1, duration: 0.6, stagger: 0.3 }, 1)
        .fromTo(q('.v-b'), { opacity: 0, x: '4%' }, { opacity: 1, x: '0%', duration: 2, ease: 'power2.out' }, 1.6)
        .fromTo(q('.v-neq'), { opacity: 0, scale: 0.6 }, { opacity: 1, scale: 1, duration: 1.6, ease: 'power2.out' }, 2.4)
        // the proof count runs up and stops at what the evidence supports
        .to(state, { n: proven, duration: 1.6, ease: 'steps(' + Math.max(1, proven) + ')', onUpdate: () => {
          const n = Math.round(state.n);
          if (count && count.textContent !== String(n)) count.textContent = String(n);
          marks.forEach((mk, i) => mk.classList.toggle('is-on', i < n));
        } }, 3.4)
        .fromTo(q('.v-glow'), { opacity: 0, scale: 0.7 }, { opacity: 1, scale: 1, duration: 3, ease: 'power1.inOut' }, 4)
        .fromTo(q('.v-claim'), { opacity: 0, y: 24 }, { opacity: 1, y: 0, duration: 1.4 }, 4.2)
        .fromTo(q('.v-proof'), { opacity: 0, y: 24 }, { opacity: 1, y: 0, duration: 1.4 }, 4.6)
        .fromTo(q('.v-sub'), { opacity: 0, y: 20 }, { opacity: 1, y: 0, duration: 1.6 }, 6)
        .to({}, { duration: 1.6 }, 7.6);
      const st = ScrollTrigger.create({ trigger: el, start: 'top 60%', end: 'bottom bottom', scrub: 0.5, animation: tl });
      return () => {
        st.kill();
        if (count) count.textContent = String(proven);
        marks.forEach((mk, i) => mk.classList.toggle('is-on', i < proven));
      };
    });
    return () => mm.revert();
  }, [], true);

  const marks = (n: number, cls: string) => (
    <span className={`v-marks ${cls}`} aria-hidden="true">
      {[0, 1, 2].map((i) => <i key={i} className={`v-mark${i < n ? ' is-on' : ''}`} />)}
    </span>
  );
  return (
    <section className="verdict cover" ref={ref} aria-labelledby="verdict-title">
      <div className="v-stage">
        <div className="v-glow" aria-hidden="true" />
        <div className="v-grid">
          <h2 id="verdict-title" className="v-title" aria-label={`${pubWord} ${pubN} ≠ ${confWord} ${confN}`}>
            <span className="v-row v-a" aria-hidden="true">
              <span className="v-words">{pubWord}</span>
              <span className="v-n"><span className="v-n__num mono">{pubN}</span>{marks(3, 'v-marks--pub')}</span>
            </span>
            <span className="v-row v-neq" aria-hidden="true">
              <svg viewBox="0 0 100 100" className="v-sign"><path d="M14 38h72M14 62h72M68 8 32 92" /></svg>
            </span>
            <span className="v-row v-b" aria-hidden="true">
              <span className="v-words">{confWord}</span>
              <span className="v-n"><span className="v-n__num mono"><span className="v-count">{proven}</span>/{confN.split('/')[1]}</span>{marks(proven, 'v-marks--conf')}</span>
            </span>
          </h2>
          <article className="v-card v-claim" aria-hidden="true">
            <p className="mono">{v.claim[0]}</p>
            <p className="v-card__big"><StatusIcon state="fixed" size={20} /> {v.claim[1]}</p>
            <p className="v-card__meta mono">{v.claim[2]}</p>
          </article>
          <article className="v-card v-proof" aria-hidden="true">
            <p className="mono">{v.proofTitle}</p>
            <ul>
              {v.proof.map(([s, n, txt]) => (
                <li key={n} className={`status--${s}`}><StatusIcon state={s as never} /> <b>{n}</b> <span>{txt}</span></li>
              ))}
            </ul>
          </article>
          <p className="v-sub">{t.statementSub}</p>
        </div>
      </div>
    </section>
  );
}
