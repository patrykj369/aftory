// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// Evidence Gap Lab: the real solver from src/demo/planner.ts drawn as a
// bipartite graph. Actions on the left, open evidence gaps on the right, one
// edge per "action covers gap". Every change of budget, contact rule or
// scenario re-runs plan() and the graph re-colours itself: chosen actions and
// their edges light up, excluded actions are struck through, gaps the plan
// covers get a dashed "planned" outline (a plan is not proof), the rest stay
// outside the plan. Layout never moves; only colours, strokes and numbers do.
import { useEffect, useId, useLayoutEffect, useMemo, useRef, useState } from 'react';
import type { Copy } from '../i18n';
import { demoActions, demoGaps, plan } from '../demo/planner';
import { useMotion } from '../motion/useMotion';
import SplitTitle from './SplitTitle';

const MAX = 120;
type Scenario = { id: string; budget: number; contact: boolean };
const SCENARIOS: Scenario[] = [
  { id: 'tight', budget: 20, contact: true },
  { id: 'noContact', budget: 120, contact: false },
  { id: 'max', budget: 120, contact: true },
];

/** Animates a number in place (no React render per frame). */
function useCount(value: number) {
  const ref = useRef<HTMLSpanElement | null>(null);
  const last = useRef(value);
  useEffect(() => {
    const el = ref.current;
    if (!el) return;
    if (!el.textContent) el.textContent = String(last.current);
    const from = last.current;
    last.current = value;
    if (from === value || window.matchMedia('(prefers-reduced-motion: reduce)').matches) { el.textContent = String(value); return; }
    // 0.5 s, cubic ease-out; one rAF loop per change, cancelled on the next.
    const t0 = performance.now();
    let raf = requestAnimationFrame(function step(now) {
      const k = Math.min(1, (now - t0) / 500);
      el.textContent = String(Math.round(from + (value - from) * (1 - (1 - k) ** 3)));
      if (k < 1) raf = requestAnimationFrame(step);
    });
    return () => { cancelAnimationFrame(raf); el.textContent = String(value); };
  }, [value]);
  return ref;
}

export default function Planner({ t }: { t: Copy }) {
  const L = t.planner;
  const [budget, setBudget] = useState(60);
  const [contact, setContact] = useState(true);
  const r = useMemo(() => plan({ gaps: demoGaps, actions: demoActions, budget, allowContact: contact }), [budget, contact]);
  const budgetId = useId();
  const root = useRef<HTMLElement | null>(null);
  const board = useRef<HTMLDivElement | null>(null);
  const [geo, setGeo] = useState<{ w: number; h: number; a: number[]; g: number[] }>({ w: 100, h: 100, a: [], g: [] });

  // Edge geometry from the real row positions; recomputed on resize only.
  useLayoutEffect(() => {
    const el = board.current;
    if (!el) return;
    const measure = () => {
      const mid = el.querySelector<HTMLElement>('.lab__edges')!;
      const box = mid.getBoundingClientRect();
      const ys = (sel: string) => Array.from(el.querySelectorAll<HTMLElement>(sel)).map((n) => { const b = n.getBoundingClientRect(); return b.top + b.height / 2 - box.top; });
      setGeo({ w: box.width, h: box.height, a: ys('.lab-act'), g: ys('.lab-gap') });
    };
    measure();
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    return () => ro.disconnect();
  }, [t]);

  // One entry sequence: gaps first (they come from the story), then the edges, then the actions.
  useMotion((m) => {
    const { gsap, ScrollTrigger, MQ, EASE } = m;
    const el = root.current;
    if (!el) return;
    const mm = gsap.matchMedia();
    mm.add(MQ.motion, () => {
      const q = (s: string) => Array.from(el.querySelectorAll(s));
      const tl = gsap.timeline({ paused: true, defaults: { ease: EASE.out } });
      tl.fromTo(q('.lab-gap'), { opacity: 0, x: 30 }, { opacity: 1, x: 0, duration: 0.45, stagger: 0.07 }, 0)
        .fromTo(q('.lab-act'), { opacity: 0, x: -30 }, { opacity: 1, x: 0, duration: 0.45, stagger: 0.07 }, 0.25)
        .fromTo(q('.lab__edges'), { opacity: 0 }, { opacity: 1, duration: 0.6 }, 0.55)
        .fromTo(q('.lab__meter, .lab__kpis'), { opacity: 0, y: 16 }, { opacity: 1, y: 0, duration: 0.5 }, 0.8);
      const st = ScrollTrigger.create({ trigger: el.querySelector('.lab')!, start: 'top 70%', once: true, onEnter: () => tl.play() });
      return () => st.kill();
    });
    return () => mm.revert();
  }, [], true);

  const selected = new Set(r.selected);
  const covered = new Set(r.covered);
  const coverBy = (g: string) => demoActions.filter((a) => selected.has(a.id) && a.covers.includes(g)).map((a) => L.short[a.id]).join(', ');
  const used = r.minutes, free = Math.max(0, budget - used);
  const nCov = useCount(r.covered.length), nMin = useCount(used), nFree = useCount(free);
  const active = SCENARIOS.find((s) => s.budget === budget && s.contact === contact)?.id;
  const ai = (id: string) => demoActions.findIndex((a) => a.id === id);
  const gi = (id: string) => demoGaps.findIndex((g) => g.id === id);
  const edge = (a: number, g: number) => {
    const ya = geo.a[a] ?? 0, yg = geo.g[g] ?? 0, w = geo.w;
    return `M0 ${ya.toFixed(1)} C${(w * 0.5).toFixed(1)} ${ya.toFixed(1)} ${(w * 0.5).toFixed(1)} ${yg.toFixed(1)} ${w.toFixed(1)} ${yg.toFixed(1)}`;
  };

  return (
    <section id="planner" className="planner-sec" ref={root} aria-labelledby="planner-title">
      <div className="wrap">
        <div className="lab-head">
          <div>
            <p className="ch__n mono">{L.eyebrow}</p>
            <SplitTitle id="planner-title" text={L.title} />
          </div>
          <p className="lead">{L.lead}</p>
        </div>

        <div className="lab">
          <div className="lab__controls">
            <div className="lab__scen" role="group" aria-label={L.scenarios}>
              {SCENARIOS.map((s) => (
                <button key={s.id} type="button" className={`scen${active === s.id ? ' is-on' : ''}`} aria-pressed={active === s.id} onClick={() => { setBudget(s.budget); setContact(s.contact); }}>
                  {L.scenario[s.id]}
                </button>
              ))}
            </div>
            <div className="lab__field">
              <label htmlFor={budgetId}>{L.budget} <strong className="mono">{L.minutes(budget)}</strong></label>
              <input id={budgetId} type="range" min={0} max={MAX} step={5} value={budget} onChange={(e) => setBudget(Number(e.target.value))} style={{ '--fill': `${(budget / MAX) * 100}%` } as React.CSSProperties} />
            </div>
            <label className="toggle">
              <input type="checkbox" checked={contact} onChange={(e) => setContact(e.target.checked)} />
              <span className="toggle__track" aria-hidden="true" />
              {L.contact}
            </label>
          </div>

          <div className="lab__board" ref={board}>
            <p className="lab__colh mono">{L.actionsTitle}</p>
            <p className="lab__colh lab__colh--r mono">{L.gapsTitle}</p>
            <ul className="lab__acts" aria-label={L.actionsTitle}>
              {demoActions.map((a) => {
                const on = selected.has(a.id), off = a.needsContact && !contact;
                return (
                  <li key={a.id} className={`lab-act${on ? ' is-on' : ''}${off ? ' is-off' : ''}`}>
                    <span className="lab-act__mark" aria-hidden="true"><svg viewBox="0 0 16 16" width="12" height="12"><path d="m3.5 8.4 3 3 6-6.6" /></svg></span>
                    <span className="lab-act__name">{L.actions[a.id]}</span>
                    <span className="lab-act__meta mono">{L.minutes(a.minutes)}{a.needsContact ? ` · ${L.needsContact}` : ''}</span>
                    <span className="sr-only">{off ? L.excluded : on ? L.chosen : L.notChosen}</span>
                  </li>
                );
              })}
            </ul>
            <div className="lab__edges" aria-hidden="true">
              <svg width={geo.w} height={geo.h} viewBox={`0 0 ${geo.w} ${geo.h}`}>
                {demoActions.flatMap((a) => a.covers.map((g) => {
                  const on = selected.has(a.id), off = a.needsContact && !contact;
                  return <path key={a.id + g} className={`lab-edge${on ? ' is-on' : ''}${off ? ' is-off' : ''}`} d={edge(ai(a.id), gi(g))} />;
                }))}
              </svg>
            </div>
            <ul className="lab__gaps" aria-label={L.gapsTitle}>
              {demoGaps.map((g) => {
                const c = covered.has(g.id);
                return (
                  <li key={g.id} className={`lab-gap${c ? ' is-planned' : ' is-open'}`}>
                    <span className="lab-gap__name">{L.gapNames[g.id]}</span>
                    <span className="lab-gap__meta mono">{c ? `${L.planned}: ${coverBy(g.id)}` : L.outside}</span>
                  </li>
                );
              })}
            </ul>
          </div>

          <div className="lab__meter" aria-hidden="true">
            <div className="lab__bar">
              {demoActions.filter((a) => selected.has(a.id)).map((a) => (
                <i key={a.id} style={{ width: `${(a.minutes / MAX) * 100}%` }}><span className="mono">{L.short[a.id]} {a.minutes}</span></i>
              ))}
              <b style={{ width: `${(free / MAX) * 100}%` }} />
            </div>
            <span className="lab__cap" style={{ left: `${(budget / MAX) * 100}%` }} />
          </div>

          <dl className="lab__kpis" aria-live="polite">
            <div><dt>{L.gaps}</dt><dd className="mono"><span ref={nCov} /><small>/{demoGaps.length}</small></dd></div>
            <div><dt>{L.cost}</dt><dd className="mono"><span ref={nMin} /><small> min</small></dd></div>
            <div><dt>{L.unused}</dt><dd className="mono"><span ref={nFree} /><small> min</small></dd></div>
            <div><dt>{L.mode}</dt><dd className="mono lab__opt">{L.optimal}</dd></div>
          </dl>
          <p className="lab__note">{L.notProof}</p>
          <p className="fineprint">{L.disclaimer}</p>
        </div>
      </div>
    </section>
  );
}
