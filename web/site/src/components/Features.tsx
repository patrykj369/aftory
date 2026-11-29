// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The product in four chapters, each with its own composition because each
// capability has a different shape: two builds that refuse to merge, an
// evidence record read like a document, a topology tree, a campaign that
// cannot close. Every chapter plays one short sequence when it enters the
// view (GSAP, once); with reduced motion everything is simply there.
import { useRef } from 'react';
import type { Copy } from '../i18n';
import { useMotion } from '../motion/useMotion';
import { Cube, projector } from './Iso';
import { StatusIcon } from './Status';
import SplitTitle from './SplitTitle';

const rp = projector(52, 30, 250, 70);

function Builds({ f }: { f: Copy['features'] }) {
  return (
    <div className="fx-builds" aria-hidden="true">
      <svg viewBox="0 0 640 330" className="fx-builds__svg">
        <g className="fx-b fx-b--a"><Cube p={rp} b={{ id: 'a', x: -2.2, y: 0.6, z: 0, w: 2.6, d: 2.2, h: 0.7, tone: 'lime', label: '4.2.1', side: 'l' }} /></g>
        <g className="fx-b fx-b--b"><Cube p={rp} b={{ id: 'b', x: 2.8, y: -0.6, z: 0, w: 2.6, d: 2.2, h: 0.7, tone: 'glass', label: '4.2.1', side: 'l' }} /></g>
        <g className="fx-neq" transform="translate(300 262)"><circle r="26" /><path d="M-11 -5h22M-11 5h22M6 -15-6 15" /></g>
      </svg>
      <div className="fx-builds__ids">
        {f.builds.map(([b, h], i) => (
          <p key={b} className={`fx-id fx-id--${i}`}><span className="mono">{b}</span><code className="fx-hash" data-hash={h}>{h}</code></p>
        ))}
      </div>
    </div>
  );
}

function Record({ f }: { f: Copy['features'] }) {
  return (
    <div className="fx-rec" aria-hidden="true">
      <div className="fx-doc">
        <p className="fx-doc__head mono"><span>{f.record.title}</span><span className="fx-doc__id">EV-2026-00342</span></p>
        <dl>
          {f.record.rows.map(([k, val], i) => (
            <div key={k} className={`fx-row fx-row--${i}`}><dt>{k}</dt><dd className={i === f.record.rows.length - 1 ? 'fx-ok' : ''}>{i === f.record.rows.length - 1 && <StatusIcon state="fixed" />}{val}</dd></div>
          ))}
        </dl>
        <div className="fx-valid"><span className="mono">{f.record.valid}</span><i><b /></i></div>
        {f.record.notes.map((n, i) => (
          <p key={n} className={`fx-note fx-note--${i}`}><svg viewBox="0 0 120 40" preserveAspectRatio="none"><path className="fx-lead" d={i === 1 ? 'M0 20 H120' : 'M120 20 H0'} /></svg><span>{n}</span></p>
        ))}
      </div>
    </div>
  );
}

function Tree({ f }: { f: Copy['features'] }) {
  const X = [110, 330, 550, 770];
  return (
    <div className="fx-tree" aria-hidden="true">
      <svg viewBox="0 0 880 300" className="fx-tree__svg" preserveAspectRatio="xMidYMid meet">
        <path className="fx-edge" d="M440 52 V96" />
        {X.map((x, i) => <path key={i} className={`fx-edge${i === 3 ? ' fx-edge--open' : ''}`} d={`M440 140 C440 190 ${x} 170 ${x} 222`} />)}
      </svg>
      <p className="fx-tn fx-tn--root" style={{ left: '50%', top: '6%' }}><b>{f.tree.customer}</b></p>
      <p className="fx-tn fx-tn--inst" style={{ left: '50%', top: '38%' }}><b>{f.tree.install}</b><span className="mono">{f.tree.scope}</span></p>
      {f.tree.nodes.map(([n, s, why], i) => (
        <p key={n} className={`fx-tn fx-tn--node fx-tn--${s}`} style={{ left: `${(X[i]! / 880) * 100}%`, top: '80%' }}>
          <StatusIcon state={s as never} /> <b className="mono">{n}</b><span>{why}</span>
        </p>
      ))}
    </div>
  );
}

function Campaign({ f }: { f: Copy['features'] }) {
  return (
    <div className="fx-camp" aria-hidden="true">
      <p className="fx-camp__head"><span className="mono">{f.campaign.id}</span><b>{f.campaign.title}</b></p>
      <ul>
        {f.campaign.items.map(([n, s, why], i) => (
          <li key={n} className={`fx-task fx-task--${s}`} style={{ '--i': i } as React.CSSProperties}>
            <span className="fx-box"><StatusIcon state={s as never} /></span><b className="mono">{n}</b><span>{why}</span>
          </li>
        ))}
      </ul>
      <p className="fx-lock">
        <svg viewBox="0 0 24 24" width="22" height="22"><rect x="5" y="10.5" width="14" height="10" rx="2.5" /><path className="fx-shackle" d="M8.5 10.5V8a3.5 3.5 0 0 1 7 0v2.5" /></svg>
        <span><b>{f.campaign.lock[0]}</b> {f.campaign.lock[1]}</span>
      </p>
    </div>
  );
}

export default function Features({ t }: { t: Copy }) {
  const ref = useRef<HTMLElement | null>(null);
  const f = t.features;
  useMotion((m) => {
    const { gsap, ScrollTrigger, MQ, EASE } = m;
    const el = ref.current;
    if (!el) return;
    const mm = gsap.matchMedia();
    mm.add(MQ.motion, () => {
      const at = (sel: string) => el.querySelector(sel)!;
      const q = (sel: string) => Array.from(el.querySelectorAll(sel));
      const once = (trigger: Element, build: (tl: gsap.core.Timeline) => void) => {
        const tl = gsap.timeline({ paused: true, defaults: { ease: EASE.out } });
        build(tl);
        ScrollTrigger.create({ trigger, start: 'top 72%', once: true, onEnter: () => tl.play() });
      };
      // 1. Two builds with the same version slide together and refuse to merge.
      once(at('.ch--0'), (tl) => tl
        .from(q('.fx-b--a'), { x: -120, opacity: 0, duration: 0.8 }, 0)
        .from(q('.fx-b--b'), { x: 120, opacity: 0, duration: 0.8 }, 0)
        .to(q('.fx-b--a'), { x: 70, duration: 0.45, ease: 'power2.in' }, 0.9)
        .to(q('.fx-b--b'), { x: -70, duration: 0.45, ease: 'power2.in' }, 0.9)
        .to(q('.fx-b--a, .fx-b--b'), { x: 0, duration: 0.9, ease: 'elastic.out(1, 0.5)' }, 1.35)
        .from(q('.fx-neq'), { scale: 0, transformOrigin: '50% 50%', duration: 0.5, ease: EASE.pop }, 1.45)
        .from(q('.fx-id'), { opacity: 0, y: 10, duration: 0.4, stagger: 0.15 }, 1.6)
        .from(q('.fx-hash'), { duration: 1.1, stagger: 0.2, text: '' } as gsap.TweenVars, 1.7));
      // 2. The evidence record is written line by line; the notes point at what matters.
      once(at('.ch--1'), (tl) => tl
        .from(q('.fx-doc'), { y: 40, opacity: 0, rotate: -2, duration: 0.7 }, 0)
        .from(q('.fx-row'), { opacity: 0, x: -12, duration: 0.35, stagger: 0.1 }, 0.35)
        .from(q('.fx-valid b'), { scaleX: 0, transformOrigin: '0 50%', duration: 0.9, ease: EASE.inOut }, 1.1)
        .from(q('.fx-lead'), { drawSVG: '0%', duration: 0.5, stagger: 0.15 }, 1.2)
        .from(q('.fx-note span'), { opacity: 0, duration: 0.4, stagger: 0.15 }, 1.45));
      // 3. The topology grows top-down; the node without a source stays open.
      once(at('.ch--2'), (tl) => tl
        .from(q('.fx-tn--root, .fx-tn--inst'), { opacity: 0, y: -14, duration: 0.45, stagger: 0.2 }, 0)
        .from(q('.fx-edge:not(.fx-edge--open)'), { drawSVG: '0%', duration: 0.6, stagger: 0.1, ease: EASE.inOut }, 0.3)
        .from(q('.fx-edge--open'), { opacity: 0, duration: 0.5 }, 0.7)
        .from(q('.fx-tn--node'), { opacity: 0, y: 16, duration: 0.45, stagger: 0.12 }, 0.75));
      // 4. Tasks tick off one by one; closure stays locked by the one unknown.
      once(at('.ch--3'), (tl) => tl
        .from(q('.fx-camp'), { y: 30, opacity: 0, duration: 0.6 }, 0)
        .from(q('.fx-task'), { opacity: 0, x: 18, duration: 0.35, stagger: 0.16 }, 0.3)
        .from(q('.fx-task .fx-box svg'), { scale: 0, transformOrigin: '50% 50%', duration: 0.35, stagger: 0.16, ease: EASE.pop }, 0.5)
        .from(q('.fx-lock'), { opacity: 0, y: 10, duration: 0.4 }, 1.2)
        .to(q('.fx-lock svg'), { keyframes: { rotate: [0, -12, 10, -6, 0] }, transformOrigin: '50% 70%', duration: 0.6 }, 1.55));
    });
    return () => mm.revert();
  }, [], true);

  const chapters = [<Builds f={f} />, <Record f={f} />, <Tree f={f} />, <Campaign f={f} />];
  return (
    <section id="features" className="features" ref={ref} aria-labelledby="features-title">
      <div className="wrap">
        <SplitTitle id="features-title" text={f.title} />
        {[0, 1, 2, 3].map((i) => {
          const c = f.chapters[i]!;
          return (
            <article key={i} className={`ch ch--${i}`}>
              <div className="ch__text">
                <p className="ch__n mono">0{i + 1} · {c.tag}</p>
                <h3>{c.title}</h3>
                <p>{c.body}</p>
              </div>
              <div className="ch__vis">{chapters[i]}</div>
            </article>
          );
        })}
        <div className="fx-scope">
          <p className="fx-scope__never">{t.scope.never}</p>
          <p className="fx-scope__src"><span className="mono">{t.scope.mvp}</span> {t.scope.mvpItems.join(' · ')}</p>
        </div>
      </div>
    </section>
  );
}
