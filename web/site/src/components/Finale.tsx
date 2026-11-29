// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The closing composition and the callback to the hero. The same lime release
// token lands once more with Afi on it; evidence from three installations
// travels in. Two receipts arrive and turn into checks, the third stays an open
// question, because the page promised to show an unknown rather than a fake
// green. Beside it: the message and the way back to the start. The footer's
// giant wordmark follows directly below. One sequence on entry; static without
// motion.
import { useRef } from 'react';
import type { Copy } from '../i18n';
import { useMotion } from '../motion/useMotion';
import { Cube, projector } from './Iso';
import AfiFigure from './AfiFigure';

const p = projector(76, 44, 260, 226);
const TOK = { x: -1.25, y: -0.75, z: 0, w: 2.5, d: 1.5, h: 0.5 };
const [TX, TY] = p.P(TOK.x + TOK.w / 2, TOK.y + TOK.d / 2, TOK.z + TOK.h);
// Where the evidence comes from (the three installations of the story), and where each receipt lands.
const FROM: [number, number][] = [[10, 380], [260, 428], [510, 380]];
const LAND: [number, number][] = [[TX - 92, TY + 44], [TX, TY + 70], [TX + 92, TY + 44]];
const path = (i: number) => {
  const [x0, y0] = FROM[i]!, [x1, y1] = LAND[i]!;
  return `M${x0} ${y0} C${x0} ${(y0 + y1) / 2 + 30} ${x1} ${y1 + 60} ${x1} ${y1}`;
};

export default function Finale({ t }: { t: Copy }) {
  const ref = useRef<HTMLElement | null>(null);
  const F = t.final;
  useMotion((m) => {
    const { gsap, ScrollTrigger, MQ, EASE } = m;
    const el = ref.current;
    if (!el) return;
    const mm = gsap.matchMedia();
    mm.add(MQ.motion, () => {
      const q = (s: string) => Array.from(el.querySelectorAll(s));
      const face = (f: string) => () => q('.fn-afi').forEach((a) => a.setAttribute('data-face', f));
      // Afi greets on landing and then just watches; it never reacts to a receipt or a state.
      const tl = gsap.timeline({ paused: true, defaults: { ease: EASE.out } });
      tl.fromTo(q('.fn-token'), { y: -140, opacity: 0 }, { y: 0, opacity: 1, duration: 0.8, ease: 'power3.in' }, 0)
        .fromTo(q('.fn-shadow'), { scale: 0.3, opacity: 0, transformOrigin: '50% 50%' }, { scale: 1, opacity: 1, duration: 0.8, ease: 'power3.in' }, 0)
        .fromTo(q('.fn-token'), { scaleY: 1 }, { keyframes: { scaleY: [0.9, 1.04, 1] }, transformOrigin: '50% 100%', duration: 0.35 }, 0.8)
        .fromTo(q('.fn-afi'), { scale: 0, transformOrigin: '50% 100%' }, { scale: 1, duration: 0.5, ease: EASE.pop }, 0.95)
        .fromTo(q('.fn-wire:not(.fn-wire--open)'), { drawSVG: '0%' }, { drawSVG: '100%', duration: 0.9, stagger: 0.36, ease: EASE.inOut }, 1.2)
        .fromTo(q('.fn-wire--open'), { opacity: 0 }, { opacity: 1, duration: 0.6 }, 1.4)
        .call(face('happy'), [], 1.0)
        .call(face('idle'), [], 1.9);
      // Two receipts arrive; the evidence from the middle installation stops halfway and fades.
      q('.fn-dot').forEach((d, i) => {
        const wire = q('.fn-wire')[i] as unknown as SVGPathElement;
        const open = i === 1;
        tl.fromTo(d, { opacity: 0 }, { opacity: 1, duration: 0.1 }, 1.9 + i * 0.18)
          .to(d, { motionPath: { path: wire, align: wire, alignOrigin: [0.5, 0.5], end: open ? 0.45 : 1 }, duration: open ? 0.6 : 0.8, ease: open ? 'power2.out' : EASE.inOut }, 1.9 + i * 0.18)
          .to(d, { opacity: 0, duration: open ? 0.5 : 0.15 }, (open ? 2.5 : 2.7) + i * 0.18);
      });
      tl.fromTo(q('.fn-ok'), { scale: 0, transformOrigin: '50% 50%' }, { scale: 1, duration: 0.4, ease: EASE.pop, stagger: 0.36 }, 2.75)
        .fromTo(q('.fn-q'), { opacity: 0, scale: 0.6, transformOrigin: '50% 50%' }, { opacity: 1, scale: 1, duration: 0.4, ease: EASE.pop }, 3.15)
        .fromTo(q('.fn-copy > *'), { opacity: 0, y: 24 }, { opacity: 1, y: 0, duration: 0.6, stagger: 0.1 }, 0.4);
      const st = ScrollTrigger.create({ trigger: el, start: 'top 65%', once: true, onEnter: () => tl.play() });
      return () => st.kill();
    });
    return () => mm.revert();
  }, [], true);

  return (
    <section className="fn" ref={ref} aria-labelledby="final-title">
      <div className="wrap fn__grid">
        <div className="fn__scene" aria-hidden="true">
          <svg viewBox="0 0 520 440" className="fn__svg">
            <ellipse className="fn-shadow" cx={TX} cy={TY + 116} rx="180" ry="46" />
            {[0, 1, 2].map((i) => <path key={i} className={`fn-wire${i === 1 ? ' fn-wire--open' : ''}`} d={path(i)} />)}
            <g className="fn-token">
              <Cube p={p} b={{ id: 'fin', ...TOK, label: '4.2.1', side: 'l', tone: 'lime' }} />
            </g>
            {[0, 2].map((i) => (
              <g key={i} className="fn-ok" transform={`translate(${LAND[i]![0]} ${LAND[i]![1]})`}>
                <circle r="15" className="ok__c" /><path d="m-6 0 4 4 8-8" className="ok__p" />
              </g>
            ))}
            <g className="fn-q" transform={`translate(${LAND[1]![0]} ${LAND[1]![1]})`}>
              <circle r="15" /><text y="5.5" textAnchor="middle">?</text>
            </g>
            {[0, 1, 2].map((i) => <circle key={i} className="fn-dot" r="6" cx="0" cy="0" opacity="0" />)}
            <g className="fn-afi" data-face="idle">
              <AfiFigure shadeId="fnAfiShade" blink at={{ x: TX - 66, y: TY - 122, size: 132 }} />
            </g>
          </svg>
          <ul className="fn__legend mono">
            {F.legend.map(([s, txt]) => <li key={txt} className={`status--${s}`}>{txt}</li>)}
          </ul>
        </div>
        <div className="fn-copy">
          <h2 id="final-title" className="fn__title">
            <span>{F.title[0]}</span>
            <span className="accent">{F.title[1]}</span>
          </h2>
          <p className="fn__body">{F.body}</p>
          <div className="cta">
            <a className="btn btn--primary btn--lg" href="#top">{F.primary} <span aria-hidden="true">↑</span></a>
            <a className="btn btn--line btn--lg" href="#faq">{F.secondary}</a>
          </div>
        </div>
      </div>
    </section>
  );
}
