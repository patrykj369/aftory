// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// "Forty days in the life of a fix": five plain rows instead of a pinned,
// scroll-scrubbed story. Each row shows the three nodes of one installation
// as small block stacks; the top block is the app version and its colour is
// the evidence state on that day. Afi comments in every row (narrator).
// Rows animate once when they enter the view. Demo data, labelled.
import { useEffect, useRef, useState } from 'react';
import type { Copy } from '../i18n';
import AfiFigure, { type Face } from './AfiFigure';
import SplitTitle from './SplitTitle';
import { Cube, projector, type Tone } from './Iso';
import { beats } from '../demo/story';
import GlassAfis from './GlassAfis';
import type { NodeState } from '../demo/ledger';

const p = projector(46, 30, 128, 92);
const W = 520, H = 360;
const TONE: Partial<Record<NodeState, Tone>> = { unknown: 'paper', pending: 'review', fixed: 'lime', affected: 'affected', stale: 'stale' };
const FACE: Face[] = ['sus', 'focus', 'happy', 'shock', 'sleep'];
const NX = [0, 2.9, 5.8];

function Row({ t, i }: { t: Copy; i: number }) {
  const d = t.days, step = d.steps[i]!, beat = beats[i]!;
  const ref = useRef<HTMLLIElement | null>(null);
  const [inView, setIn] = useState(false);
  useEffect(() => {
    const el = ref.current; if (!el) return;
    const io = new IntersectionObserver(([e]) => { if (e?.isIntersecting) { setIn(true); io.disconnect(); } }, { threshold: 0.35 });
    io.observe(el);
    return () => io.disconnect();
  }, []);
  const pct = (v: number, of: number) => `${((v / of) * 100).toFixed(2)}%`;
  return (
    <li ref={ref} className={`day${inView ? ' is-in' : ''}${i % 2 ? ' day--flip' : ''}`}>
      <div className="day__copy">
        <p className="day__n"><span>{d.day}</span> {beat.day}</p>
        <h3>{step.title}</h3>
        <p>{step.body}</p>
      </div>
      <div className="glassbox">
      <GlassAfis cols={6} rows={4} seed={i + 2} />
      <figure className="day__panel glass glass--baked">
        <div className="glass__bg" aria-hidden="true"><GlassAfis cols={6} rows={4} seed={i + 2} /></div>
        <svg viewBox={`0 0 ${W} ${H}`} className="day__scene" aria-hidden="true">
          {NX.map((x, n) => (
            <g key={n}>
              <Cube p={p} b={{ id: 'os', x, y: 0, z: 0, w: 2, d: 2, h: 0.55, tone: 'ink' }} />
              <Cube p={p} b={{ id: 'rt', x, y: 0, z: 0.55, w: 2, d: 2, h: 0.75, tone: 'paper' }} />
              <Cube p={p} b={{ id: 'app', x, y: 0, z: 1.3, w: 2, d: 2, h: 0.85, label: beat.versions[n], side: 'l', tone: TONE[beat.nodes[n]!] ?? 'paper' }}
                cls="day__top" style={{ transitionDelay: `${300 + n * 140}ms` }} />
            </g>
          ))}
        </svg>
        {NX.map((x, n) => {
          const [X, Y] = p.P(x + 2, 2, 0);
          return (
            <span key={n} className={`stamp stamp--${beat.nodes[n]}`} style={{ left: pct(X, W), top: pct(Y - 6, H), transitionDelay: `${700 + n * 140}ms` }}>
              <b>{d.nodes[n]}</b>{d.stamp[beat.nodes[n]!]}
            </span>
          );
        })}
        <div className="day__afi" data-face={FACE[i]}>
          <p className="bubble day__bubble">{step.afi}</p>
          <AfiFigure shadeId={`dayShade${i}`} blink={inView} />
        </div>
        <figcaption className="demo-tag">{d.demo}</figcaption>
      </figure>
      </div>
    </li>
  );
}

export default function Days({ t }: { t: Copy }) {
  return (
    <section id="story" className="section days" aria-labelledby="story-title">
      <div className="wrap">
        <div className="days__intro">
          <SplitTitle id="story-title" text={t.days.title} />
          <p className="days__lead" data-reveal>{t.days.lead}</p>
        </div>
        <ol className="days__list">
          {t.days.steps.map((_, i) => <Row key={i} t={t} i={i} />)}
        </ol>
      </div>
    </section>
  );
}
