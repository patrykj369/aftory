// SPDX-License-Identifier: PolyForm-Noncommercial-1.0.0
// The gap planner. On the left the checks that could be made, on the right the
// gaps in the evidence, and between them a cable of light from every check the
// plan chooses to every gap it covers. The real solver from src/demo/planner.ts
// runs on every change of the time budget or of the contact rule. A gap with a
// cable is planned, not confirmed: it gets a light and a word, never a tick.
// On arrival the budget makes one run by itself, as the price list does, and
// stops as soon as the reader takes it.
import { useCallback, useEffect, useId, useMemo, useRef, useState } from 'react';
import type { Copy } from '../i18n';
import { INSTALL_URL } from '../links';
import { demoActions, demoGaps, plan } from '../demo/planner';
import Band from './PriceBand';
import PlanCables, { type Link } from './PlanCables';
import Rolling from './Rolling';
import SplitTitle from './SplitTitle';

const MAX = 120, STEP = 5, START = 60, STOPS = [20, 60, 120];
const RUN_UP = 2100, HOLD = 500, RUN_BACK = 900;
const inOut = (k: number) => (k < 0.5 ? 2 * k * k : 1 - (-2 * k + 2) ** 2 / 2);
const step = (n: number) => Math.round(n / STEP) * STEP;
/** A name in a narrow column: "b-app" is not cut in two and no single letter is left alone in a line. */
const whole = (s: string) => s.replace(/ (\S{1,2})$/, '\u00a0$1').split(/(\S*-\S*)/).map((x, i) => (i % 2 ? <span className="nb" key={i}>{x}</span> : x));

export default function Planner({ t }: { t: Copy }) {
  const L = t.planner;
  const [budget, setBudget] = useState(START);
  const [contact, setContact] = useState(true);
  const [approved, setApproved] = useState(false);
  const [hot, setHot] = useState<number | null>(null);
  const r = useMemo(() => plan({ gaps: demoGaps, actions: demoActions, budget, allowContact: contact }), [budget, contact]);
  const links = useMemo<Link[]>(() => demoActions.flatMap((a, from) => a.covers.map((g) => ({ from, to: demoGaps.findIndex((x) => x.id === g), on: r.selected.includes(a.id), out: a.needsContact && !contact }))), [r, contact]);
  const slider = useId(), board = useRef<HTMLDivElement | null>(null), run = useRef(0);
  useEffect(() => setApproved(false), [r]);

  /** The reader takes over: the run on arrival ends at once and does not come back. */
  const stop = useCallback(() => { cancelAnimationFrame(run.current); run.current = -1; }, []);
  const take = useCallback((n: number) => { stop(); setBudget(Math.min(MAX, Math.max(0, step(n)))); }, [stop]);
  const pick = useCallback((n: number) => take(Math.ceil(n / STEP) * STEP), [take]);

  useEffect(() => {
    const el = board.current;
    if (!el || run.current < 0 || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    if (el.getBoundingClientRect().top > window.innerHeight) setBudget(0);
    const io = new IntersectionObserver(([e]) => {
      if (!e?.isIntersecting) return;
      io.disconnect();
      if (run.current < 0) return;
      let t0 = 0;
      const go = (now: number) => {
        t0 ||= now;
        const at = now - t0;
        setBudget(step(at < RUN_UP ? MAX * inOut(at / RUN_UP) : at < RUN_UP + HOLD ? MAX : MAX + (START - MAX) * inOut(Math.min(1, (at - RUN_UP - HOLD) / RUN_BACK))));
        run.current = at < RUN_UP + HOLD + RUN_BACK ? requestAnimationFrame(go) : -1;
      };
      run.current = requestAnimationFrame(go);
    }, { threshold: 0.4 });
    io.observe(el);
    return () => { io.disconnect(); if (run.current > 0) cancelAnimationFrame(run.current); };
  }, []);

  const by = (g: string) => demoActions.find((a) => r.selected.includes(a.id) && a.covers.includes(g));
  const free = Math.max(0, budget - r.minutes);

  return (
    <section id="planner" className="planner-sec cover cover--down" aria-labelledby="planner-title">
      <div className="wrap">
        <div className="plan__head">
          <div>
            <SplitTitle id="planner-title" text={L.title} />
            <p className="lead" data-reveal>{L.lead}</p>
          </div>
          <div className="pcalc" data-reveal>
            <div className="pcalc__top">
              <label htmlFor={slider}>{L.budget}</label>
              <output htmlFor={slider} className="pcalc__n">{L.minutes(budget)}</output>
            </div>
            <input id={slider} type="range" min={0} max={MAX} step={STEP} value={budget} onChange={(e) => take(Number(e.target.value))}
              aria-valuetext={`${L.minutes(budget)}. ${L.gaps}: ${r.covered.length}/${demoGaps.length}. ${L.cost}: ${L.minutes(r.minutes)}`} style={{ '--fill': `${(budget / MAX) * 100}%` } as React.CSSProperties} />
            <div className="pcalc__stops">
              {STOPS.map((n) => <button type="button" key={n} style={{ '--at': (n / MAX) * 100 } as React.CSSProperties} className={budget === n ? 'is-on' : undefined} aria-label={`${L.budget}: ${L.minutes(n)}`} onClick={() => take(n)}>{n}</button>)}
            </div>
            <div className="plan__contact">
              <p id={`${slider}c`}>{L.contact}</p>
              <div className="pcalc__bill" role="group" aria-labelledby={`${slider}c`}>
                <i aria-hidden="true" style={{ transform: contact ? 'none' : 'translateX(100%)' }} />
                <button type="button" aria-pressed={contact} onClick={() => { stop(); setContact(true); }}>{L.allowed}</button>
                <button type="button" aria-pressed={!contact} onClick={() => { stop(); setContact(false); }}>{L.notAllowed}</button>
              </div>
            </div>
            <dl className="plan__sums">
              <div><dt>{L.gaps}</dt><dd><Rolling text={String(r.covered.length)} /><small>/{demoGaps.length}</small></dd></div>
              <div><dt>{L.cost}</dt><dd><Rolling text={String(r.minutes)} /><small> min</small></dd></div>
              <div><dt>{L.unused}</dt><dd><Rolling text={String(free)} /><small> min</small></dd></div>
            </dl>
          </div>
        </div>

        <div className="plan__board" ref={board} data-reveal>
          <div className="plan__side">
            <p id={`${slider}a`}>{L.actionsTitle}</p>
            <ul aria-labelledby={`${slider}a`}>
              {demoActions.map((a, i) => {
                const on = r.selected.includes(a.id), out = a.needsContact && !contact;
                return (
                  <li key={a.id} className={on ? 'is-on' : out ? 'is-out' : undefined} style={{ '--i': i } as React.CSSProperties} onPointerEnter={() => setHot(i)} onPointerLeave={() => setHot(null)}>
                    <span className="plan__name">{whole(L.actions[a.id]!)}</span>
                    <span className="plan__meta">{L.minutes(a.minutes)}{a.needsContact ? ` · ${L.needsContact}` : ''}</span>
                    <span className="sr-only">{L.covers(a.covers.length)}, {out ? L.excluded : on ? L.chosen : L.notChosen}</span>
                    <i data-plug="check" aria-hidden="true" />
                  </li>
                );
              })}
            </ul>
          </div>
          <PlanCables links={links} hot={hot} />
          <div className="plan__side plan__side--gaps">
            <p id={`${slider}g`}>{L.gapsTitle}</p>
            <ul aria-labelledby={`${slider}g`}>
              {demoGaps.map((g, i) => {
                const a = by(g.id);
                return (
                  <li key={g.id} className={a ? 'is-on' : undefined} style={{ '--i': i } as React.CSSProperties}>
                    <i data-plug="gap" aria-hidden="true" />
                    <span className="plan__name">{whole(L.gapNames[g.id]!)}</span>
                    <span className="plan__meta">{a ? `${L.planned}: ${L.short[a.id]}` : L.outside}</span>
                  </li>
                );
              })}
            </ul>
          </div>
        </div>

        <div className="plan__band" data-reveal><Band n={r.minutes} limit={budget} total={MAX} cols={[30, 40, 60]} onPick={pick} /></div>
        <div className="pricing__cta" data-reveal>
          <button type="button" className="btn btn--primary" onClick={() => { stop(); setApproved(true); }} disabled={!r.selected.length}>{L.app.approve}</button>
          <a href={INSTALL_URL}>{L.cta}</a>
          <p className="plan__ok" role="status">{approved ? L.app.approved(r.selected.length) : ''}</p>
        </div>
        <p className="pricing__net">{L.notProof}</p>
      </div>
    </section>
  );
}
